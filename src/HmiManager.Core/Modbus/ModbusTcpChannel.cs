using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace HmiManager.Core.Modbus
{
    /// <summary>
    /// 轻量 Modbus TCP 客户端（MBAP + FC03/FC06/FC16），无第三方依赖。
    /// 一次只允许一个请求在途；请求超时时关闭连接以中断阻塞读，由上层 HmiDevice 负责重连。
    /// </summary>
    public sealed class ModbusTcpChannel : IModbusChannel
    {
        private readonly SemaphoreSlim _ioLock = new SemaphoreSlim(1, 1);
        private TcpClient _client;
        private NetworkStream _stream;
        private int _transactionId;

        public bool IsConnected
        {
            get
            {
                TcpClient c = _client;
                return c != null && c.Connected;
            }
        }

        public async Task ConnectAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken)
        {
            Disconnect();
            var client = new TcpClient();
            client.NoDelay = true;

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                cts.CancelAfter(timeoutMs);
                Task connectTask = client.ConnectAsync(host, port);
                Task cancelTask = Task.Delay(Timeout.Infinite, cts.Token);
                Task finished = await Task.WhenAny(connectTask, cancelTask).ConfigureAwait(false);
                if (finished != connectTask)
                {
                    Observe(connectTask);
                    try { client.Close(); } catch { }
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TimeoutException("连接超时（" + timeoutMs + " ms）");
                }
                try
                {
                    await connectTask.ConfigureAwait(false);
                }
                catch
                {
                    try { client.Close(); } catch { }
                    throw;
                }
            }

            _client = client;
            _stream = client.GetStream();
        }

        public async Task<ushort[]> ReadHoldingRegistersAsync(byte unitId, ushort startAddress, ushort count, int timeoutMs, CancellationToken cancellationToken)
        {
            if (count < 1 || count > 125)
                throw new ArgumentOutOfRangeException("count", "单次读取保持寄存器数量必须在 1~125 之间");

            byte[] pdu =
            {
                0x03,
                (byte)(startAddress >> 8), (byte)startAddress,
                (byte)(count >> 8), (byte)count
            };
            byte[] resp = await TransactAsync(unitId, pdu, timeoutMs, cancellationToken).ConfigureAwait(false);
            if (resp.Length < 2)
                throw new IOException("Modbus 响应长度非法");
            int byteCount = resp[1];
            if (byteCount != count * 2 || resp.Length < 2 + byteCount)
                throw new IOException("Modbus 响应数据长度不匹配");

            var registers = new ushort[count];
            for (int i = 0; i < count; i++)
                registers[i] = (ushort)((resp[2 + i * 2] << 8) | resp[3 + i * 2]);
            return registers;
        }

        public async Task WriteSingleRegisterAsync(byte unitId, ushort address, ushort value, int timeoutMs, CancellationToken cancellationToken)
        {
            byte[] pdu =
            {
                0x06,
                (byte)(address >> 8), (byte)address,
                (byte)(value >> 8), (byte)value
            };
            byte[] resp = await TransactAsync(unitId, pdu, timeoutMs, cancellationToken).ConfigureAwait(false);
            if (resp.Length < 5)
                throw new IOException("Modbus 响应长度非法");
        }

        public async Task WriteMultipleRegistersAsync(byte unitId, ushort startAddress, ushort[] values, int timeoutMs, CancellationToken cancellationToken)
        {
            if (values == null || values.Length < 1 || values.Length > 123)
                throw new ArgumentOutOfRangeException("values", "单次写入保持寄存器数量必须在 1~123 之间");

            int count = values.Length;
            var pdu = new byte[6 + count * 2];
            pdu[0] = 0x10;
            pdu[1] = (byte)(startAddress >> 8);
            pdu[2] = (byte)startAddress;
            pdu[3] = (byte)(count >> 8);
            pdu[4] = (byte)count;
            pdu[5] = (byte)(count * 2);
            for (int i = 0; i < count; i++)
            {
                pdu[6 + i * 2] = (byte)(values[i] >> 8);
                pdu[7 + i * 2] = (byte)values[i];
            }
            byte[] resp = await TransactAsync(unitId, pdu, timeoutMs, cancellationToken).ConfigureAwait(false);
            if (resp.Length < 5)
                throw new IOException("Modbus 响应长度非法");
        }

        public void Disconnect()
        {
            TcpClient client = _client;
            _client = null;
            _stream = null;
            if (client != null)
            {
                try { client.Close(); } catch { }
            }
        }

        public void Dispose()
        {
            Disconnect();
            _ioLock.Dispose();
        }

        private async Task<byte[]> TransactAsync(byte unitId, byte[] pdu, int timeoutMs, CancellationToken ct)
        {
            await _ioLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                TcpClient client = _client;
                NetworkStream stream = _stream;
                if (client == null || stream == null || !client.Connected)
                    throw new IOException("Modbus TCP 未连接");

                ushort tid = unchecked((ushort)Interlocked.Increment(ref _transactionId));
                var frame = new byte[7 + pdu.Length];
                frame[0] = (byte)(tid >> 8);
                frame[1] = (byte)tid;
                frame[2] = 0;
                frame[3] = 0;
                ushort length = (ushort)(pdu.Length + 1);
                frame[4] = (byte)(length >> 8);
                frame[5] = (byte)length;
                frame[6] = unitId;
                Buffer.BlockCopy(pdu, 0, frame, 7, pdu.Length);

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(timeoutMs);
                    // .NET Framework 的 NetworkStream 异步读不保证响应取消token，超时/取消时直接关闭连接来中断阻塞
                    using (cts.Token.Register(() =>
                    {
                        try { client.Close(); } catch { }
                    }))
                    {
                        try
                        {
                            await stream.WriteAsync(frame, 0, frame.Length, cts.Token).ConfigureAwait(false);

                            byte[] header = await ReadExactAsync(stream, 7, cts.Token).ConfigureAwait(false);
                            ushort respTid = (ushort)((header[0] << 8) | header[1]);
                            ushort protocolId = (ushort)((header[2] << 8) | header[3]);
                            ushort respLength = (ushort)((header[4] << 8) | header[5]);
                            byte respUnit = header[6];
                            if (protocolId != 0)
                                throw new IOException("Modbus 协议标识非法");
                            if (respLength < 2)
                                throw new IOException("Modbus 响应长度非法");

                            byte[] respPdu = await ReadExactAsync(stream, respLength - 1, cts.Token).ConfigureAwait(false);
                            if (respTid != tid)
                                throw new IOException("Modbus 事务号不匹配");
                            if (respUnit != unitId)
                                throw new IOException("Modbus 从站号不匹配（期望 " + unitId + "，实际 " + respUnit + "）");

                            byte function = respPdu[0];
                            if ((function & 0x80) != 0)
                            {
                                byte ex = respPdu.Length > 1 ? respPdu[1] : (byte)0;
                                throw new ModbusException(pdu[0], ex);
                            }
                            if (function != pdu[0])
                                throw new IOException("Modbus 功能码不匹配");
                            return respPdu;
                        }
                        catch (ModbusException)
                        {
                            throw;
                        }
                        catch (OperationCanceledException)
                        {
                            Disconnect();
                            ct.ThrowIfCancellationRequested();
                            throw new TimeoutException("Modbus 请求超时（" + timeoutMs + " ms）");
                        }
                        catch (Exception ex)
                        {
                            Disconnect();
                            if (ct.IsCancellationRequested)
                                throw new OperationCanceledException(ct);
                            if (cts.IsCancellationRequested)
                                throw new TimeoutException("Modbus 请求超时（" + timeoutMs + " ms）");
                            if (ex is IOException) throw;
                            if (ex is TimeoutException) throw;
                            throw new IOException("Modbus 通讯异常：" + ex.Message, ex);
                        }
                    }
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
        {
            var buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buffer, offset, count - offset, ct).ConfigureAwait(false);
                if (n == 0)
                    throw new IOException("连接已被对端关闭");
                offset += n;
            }
            return buffer;
        }

        private static void Observe(Task task)
        {
            task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
