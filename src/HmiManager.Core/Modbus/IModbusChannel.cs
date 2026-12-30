using System;
using System.Threading;
using System.Threading.Tasks;

namespace HmiManager.Core.Modbus
{
    /// <summary>Modbus TCP 通道抽象（仅包含本系统用到的保持寄存器读写）。</summary>
    public interface IModbusChannel : IDisposable
    {
        bool IsConnected { get; }

        Task ConnectAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken);

        Task<ushort[]> ReadHoldingRegistersAsync(byte unitId, ushort startAddress, ushort count, int timeoutMs, CancellationToken cancellationToken);

        Task WriteSingleRegisterAsync(byte unitId, ushort address, ushort value, int timeoutMs, CancellationToken cancellationToken);

        Task WriteMultipleRegistersAsync(byte unitId, ushort startAddress, ushort[] values, int timeoutMs, CancellationToken cancellationToken);

        void Disconnect();
    }
}
