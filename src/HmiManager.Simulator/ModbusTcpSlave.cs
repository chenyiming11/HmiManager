using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace HmiManager.Simulator
{
    /// <summary>最小 Modbus TCP 从站：解析 MBAP，支持 FC03 / FC06 / FC16，转发给 SimulatedHmi。</summary>
    public sealed class ModbusTcpSlave : IDisposable
    {
        private readonly SimulatedHmi _hmi;
        private readonly byte _unitId;
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        public ModbusTcpSlave(SimulatedHmi hmi, byte unitId = 1)
        {
            if (hmi == null) throw new ArgumentNullException("hmi");
            _hmi = hmi;
            _unitId = unitId;
        }

        public int Port { get; private set; }

        /// <summary>在本机启动从站；port=0 时由系统分配可用端口。</summary>
        public void Start(int port)
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public void Dispose()
        {
            try
            {
                if (_cts != null) _cts.Cancel();
            }
            catch { }
            try
            {
                if (_listener != null) _listener.Stop();
            }
            catch { }
            _listener = null;
            try
            {
                if (_cts != null) _cts.Dispose();
            }
            catch { }
            _cts = null;
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested) break;
                    continue;
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                client.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(client, ct));
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            try
            {
                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    while (!ct.IsCancellationRequested)
                    {
                        byte[] header = await ReadExactAsync(stream, 7, ct).ConfigureAwait(false);
                        if (header == null) break;
                        ushort tid = (ushort)((header[0] << 8) | header[1]);
                        ushort length = (ushort)((header[4] << 8) | header[5]);
                        byte unit = header[6];
                        if (length < 2) break;

                        byte[] pdu = await ReadExactAsync(stream, length - 1, ct).ConfigureAwait(false);
                        if (pdu == null) break;

                        byte[] respPdu = Process(unit, pdu);
                        var resp = new byte[7 + respPdu.Length];
                        resp[0] = (byte)(tid >> 8);
                        resp[1] = (byte)tid;
                        resp[2] = 0;
                        resp[3] = 0;
                        ushort respLen = (ushort)(respPdu.Length + 1);
                        resp[4] = (byte)(respLen >> 8);
                        resp[5] = (byte)respLen;
                        resp[6] = unit;
                        Buffer.BlockCopy(respPdu, 0, resp, 7, respPdu.Length);
                        await stream.WriteAsync(resp, 0, resp.Length, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (OperationCanceledException) { }
        }

        private byte[] Process(byte unit, byte[] pdu)
        {
            byte fc = pdu[0];
            try
            {
                if (unit != _unitId)
                    return ExceptionPdu(fc, 0x0B);

                switch (fc)
                {
                    case 0x03:
                        {
                            if (pdu.Length < 5) return ExceptionPdu(fc, 0x03);
                            ushort start = (ushort)((pdu[1] << 8) | pdu[2]);
                            ushort count = (ushort)((pdu[3] << 8) | pdu[4]);
                            if (count < 1 || count > 125) return ExceptionPdu(fc, 0x03);
                            ushort[] regs = _hmi.ReadRegisters(start, count);
                            var resp = new byte[2 + count * 2];
                            resp[0] = 0x03;
                            resp[1] = (byte)(count * 2);
                            for (int i = 0; i < count; i++)
                            {
                                resp[2 + i * 2] = (byte)(regs[i] >> 8);
                                resp[3 + i * 2] = (byte)regs[i];
                            }
                            return resp;
                        }
                    case 0x06:
                        {
                            if (pdu.Length < 5) return ExceptionPdu(fc, 0x03);
                            ushort addr = (ushort)((pdu[1] << 8) | pdu[2]);
                            ushort value = (ushort)((pdu[3] << 8) | pdu[4]);
                            _hmi.WriteRegisters(addr, new[] { value });
                            var resp = new byte[5];
                            Array.Copy(pdu, 0, resp, 0, 5);
                            return resp;
                        }
                    case 0x10:
                        {
                            if (pdu.Length < 6) return ExceptionPdu(fc, 0x03);
                            ushort start = (ushort)((pdu[1] << 8) | pdu[2]);
                            ushort count = (ushort)((pdu[3] << 8) | pdu[4]);
                            int byteCount = pdu[5];
                            if (count < 1 || count > 123 || byteCount != count * 2 || pdu.Length < 6 + byteCount)
                                return ExceptionPdu(fc, 0x03);
                            var values = new ushort[count];
                            for (int i = 0; i < count; i++)
                                values[i] = (ushort)((pdu[6 + i * 2] << 8) | pdu[7 + i * 2]);
                            _hmi.WriteRegisters(start, values);
                            var resp = new byte[5];
                            Array.Copy(pdu, 0, resp, 0, 5);
                            return resp;
                        }
                    default:
                        return ExceptionPdu(fc, 0x01);
                }
            }
            catch (SimulatedException ex)
            {
                return ExceptionPdu(fc, ex.ExceptionCode);
            }
        }

        private static byte[] ExceptionPdu(byte function, byte exceptionCode)
        {
            return new[] { (byte)(function | 0x80), exceptionCode };
        }

        private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
        {
            var buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buffer, offset, count - offset, ct).ConfigureAwait(false);
                if (n == 0)
                {
                    if (offset == 0) return null;
                    throw new IOException("连接在读取过程中被关闭");
                }
                offset += n;
            }
            return buffer;
        }
    }
}
