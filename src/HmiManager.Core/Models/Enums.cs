namespace HmiManager.Core.Models
{
    /// <summary>字段数据类型，决定占用的寄存器个数与编解码方式。</summary>
    public enum FieldDataType
    {
        UInt16,
        Int16,
        UInt32,
        Int32,
        Float,
        Bool,
        String
    }

    /// <summary>字符串字段的编码方式。</summary>
    public enum StringEncodingKind
    {
        /// <summary>ASCII，2 个字符/寄存器，高字节在前。</summary>
        Ascii,

        /// <summary>GBK(CP936)，2 字节/寄存器，高字节在前，支持中文。</summary>
        Gbk,

        /// <summary>UTF-16，1 个字符(码元)/寄存器。</summary>
        Utf16
    }

    /// <summary>设备连接/同步状态。</summary>
    public enum HmiConnectState
    {
        Offline,
        Connecting,
        Online,
        Syncing
    }

    /// <summary>一次 HMI 操作的结果类别。</summary>
    public enum HmiOperationStatus
    {
        Success,
        Offline,
        Timeout,
        Rejected,
        ValidationFailed,
        Conflict,
        ReadBackMismatch,
        TransportError
    }
}
