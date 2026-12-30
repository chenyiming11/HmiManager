using System;

namespace HmiManager.Core.Modbus
{
    /// <summary>从站返回 Modbus 异常响应（功能码最高位置 1）。</summary>
    public sealed class ModbusException : Exception
    {
        public byte FunctionCode { get; private set; }

        public byte ExceptionCode { get; private set; }

        public ModbusException(byte functionCode, byte exceptionCode)
            : base(BuildMessage(functionCode, exceptionCode))
        {
            FunctionCode = functionCode;
            ExceptionCode = exceptionCode;
        }

        private static string BuildMessage(byte functionCode, byte exceptionCode)
        {
            string reason;
            switch (exceptionCode)
            {
                case 0x01: reason = "非法功能码"; break;
                case 0x02: reason = "非法数据地址"; break;
                case 0x03: reason = "非法数据值"; break;
                case 0x04: reason = "从站设备故障"; break;
                case 0x05: reason = "确认（处理中）"; break;
                case 0x06: reason = "从站设备忙"; break;
                default: reason = "未知异常"; break;
            }
            return "Modbus 异常：功能码 0x" + functionCode.ToString("X2") + "，异常码 " + exceptionCode + "（" + reason + "）";
        }
    }
}
