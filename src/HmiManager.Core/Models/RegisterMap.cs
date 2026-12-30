using System;
using System.Collections.Generic;
using System.Linq;

namespace HmiManager.Core.Models
{
    /// <summary>
    /// HMI 寄存器地图：约定“select 窗口 + 控制寄存器 + 参数寄存器区”的窗口式协议。
    /// 具体地址、字段、时序参数全部来自配置，代码不写死任何地址。
    /// </summary>
    public sealed class RegisterMap
    {
        // ---- 控制寄存器地址 ----
        public int SelectAddress { get; set; }
        public int CountAddress { get; set; }
        public int CommandAddress { get; set; }
        public int ResultAddress { get; set; }

        // ---- 协议约定值 ----
        /// <summary>select 的起始索引：0 表示第 1 条记录 select=0；1 表示 select=1。</summary>
        public int SelectBaseIndex { get; set; }

        public ushort AddCommand { get; set; } = 1;
        public ushort ModifyCommand { get; set; } = 2;
        public ushort DeleteCommand { get; set; } = 3;
        public ushort ResultOk { get; set; } = 1;

        /// <summary>发命令前是否先写 result=0，避免 HMI 保留上一次的 result=1 造成误判。</summary>
        public bool ClearResultBeforeCommand { get; set; } = true;

        /// <summary>结果码 → 中文提示（result 非 0 且非 1 时查表）。</summary>
        public Dictionary<string, string> ResultErrorMessages { get; set; } = new Dictionary<string, string>();

        /// <summary>主库匹配/冲突校验使用的唯一键字段（如 employeeNo）。</summary>
        public string UniqueKeyField { get; set; } = "employeeNo";

        // ---- 时序 ----
        /// <summary>写 select 之后、写参数之后，等待 HMI 扫描周期稳定的时间(ms)。</summary>
        public int SettleDelayMs { get; set; } = 80;

        public int ResultPollIntervalMs { get; set; } = 100;
        public int ResultTimeoutMs { get; set; } = 3000;
        public int RequestTimeoutMs { get; set; } = 2000;

        // ---- 人员参数字段 ----
        public List<FieldDefinition> Fields { get; set; } = new List<FieldDefinition>();

        /// <summary>参数区起始地址（所有字段中最小的 Address）。</summary>
        public int ParameterStartAddress
        {
            get
            {
                return Fields.Count == 0 ? 0 : Fields.Min(f => f.Address);
            }
        }

        /// <summary>参数区总寄存器数（从 ParameterStartAddress 到最高字段末尾）。</summary>
        public int ParameterRegisterCount
        {
            get
            {
                if (Fields.Count == 0) return 0;
                int end = Fields.Max(f => f.Address + f.RegisterCount);
                return end - ParameterStartAddress;
            }
        }

        public FieldDefinition FindField(string key)
        {
            return Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
        }

        /// <summary>校验地图配置的合法性，不合法时抛出 InvalidOperationException。</summary>
        public void Validate()
        {
            if (Fields == null || Fields.Count == 0)
                throw new InvalidOperationException("registerMap.fields 不能为空");

            int[] controlAddresses = { SelectAddress, CountAddress, CommandAddress, ResultAddress };
            if (controlAddresses.Any(a => a < 0 || a > 65535))
                throw new InvalidOperationException("控制寄存器地址必须在 0~65535 范围内");
            if (controlAddresses.Distinct().Count() != controlAddresses.Length)
                throw new InvalidOperationException("select/count/command/result 地址不能重复");

            if (SelectBaseIndex < 0)
                throw new InvalidOperationException("selectBaseIndex 不能为负数");
            if (SettleDelayMs < 0 || ResultPollIntervalMs <= 0 || ResultTimeoutMs <= 0 || RequestTimeoutMs <= 0)
                throw new InvalidOperationException("时序参数必须为正数（settleDelayMs 可为 0）");

            var keys = new HashSet<string>(StringComparer.Ordinal);
            var occupied = new List<Tuple<int, int, string>>();
            foreach (var f in Fields)
            {
                if (string.IsNullOrWhiteSpace(f.Key))
                    throw new InvalidOperationException("字段 key 不能为空");
                if (!keys.Add(f.Key))
                    throw new InvalidOperationException("字段 key 重复：" + f.Key);
                if (f.Address < 0 || f.Address > 65535)
                    throw new InvalidOperationException("字段 " + f.Key + " 的地址超出 0~65535");
                if (f.RegisterCount < 1)
                    throw new InvalidOperationException("字段 " + f.Key + " 的 registerCount 必须 >= 1");

                int required = RequiredRegisterCount(f);
                if (required > 0 && f.RegisterCount != required)
                    throw new InvalidOperationException("字段 " + f.Key + " 为 " + f.DataType + " 类型，registerCount 必须为 " + required);

                int end = f.Address + f.RegisterCount;
                if (end > 65536)
                    throw new InvalidOperationException("字段 " + f.Key + " 超出保持寄存器地址范围");

                foreach (int ca in controlAddresses)
                {
                    if (ca >= f.Address && ca < end)
                        throw new InvalidOperationException("字段 " + f.Key + " 与控件寄存器地址 " + ca + " 重叠");
                }
                foreach (var other in occupied)
                {
                    if (f.Address < other.Item2 && end > other.Item1)
                        throw new InvalidOperationException("字段 " + f.Key + " 与字段 " + other.Item3 + " 地址重叠");
                }
                occupied.Add(Tuple.Create(f.Address, end, f.Key));
            }

            if (string.IsNullOrEmpty(UniqueKeyField) || FindField(UniqueKeyField) == null)
                throw new InvalidOperationException("uniqueKeyField 必须指向 fields 中已定义的字段：" + UniqueKeyField);

            var uniqueField = FindField(UniqueKeyField);
            if (uniqueField.DataType != FieldDataType.String)
                throw new InvalidOperationException("uniqueKeyField 必须为 String 类型字段");
        }

        private static int RequiredRegisterCount(FieldDefinition f)
        {
            switch (f.DataType)
            {
                case FieldDataType.UInt16:
                case FieldDataType.Int16:
                case FieldDataType.Bool:
                    return 1;
                case FieldDataType.UInt32:
                case FieldDataType.Int32:
                case FieldDataType.Float:
                    return 2;
                default:
                    return 0;
            }
        }
    }
}
