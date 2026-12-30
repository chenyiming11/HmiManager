namespace HmiManager.Core.Models
{
    /// <summary>人员参数区中的一个字段定义（对应一组连续的保持寄存器）。</summary>
    public sealed class FieldDefinition
    {
        /// <summary>字段标识，如 name、authority。</summary>
        public string Key { get; set; }

        /// <summary>界面显示名，如 姓名、操作权限。</summary>
        public string DisplayName { get; set; }

        /// <summary>保持寄存器起始绝对地址。</summary>
        public int Address { get; set; }

        /// <summary>占用的保持寄存器个数。</summary>
        public int RegisterCount { get; set; }

        public FieldDataType DataType { get; set; } = FieldDataType.UInt16;

        /// <summary>仅 String 类型有效。</summary>
        public StringEncodingKind Encoding { get; set; } = StringEncodingKind.Ascii;

        /// <summary>字符串最大字符数；0 表示由 RegisterCount 推导。</summary>
        public int MaxLength { get; set; }

        /// <summary>只读字段（编辑时不可修改，下发时保留设备原值）。</summary>
        public bool ReadOnly { get; set; }

        /// <summary>新增时的默认值。</summary>
        public string DefaultValue { get; set; } = string.Empty;
    }
}
