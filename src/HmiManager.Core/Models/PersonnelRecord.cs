using System.Collections.Generic;
using System.Linq;

namespace HmiManager.Core.Models
{
    /// <summary>
    /// 一条人员记录。字段值统一用规范化后的字符串承载：
    /// 数值类型为十进制文本，Bool 为 "1"/"0"，String 为原文。
    /// </summary>
    public sealed class PersonnelRecord
    {
        /// <summary>设备侧 select 索引；主库记录为 -1。</summary>
        public int Index { get; set; } = -1;

        public Dictionary<string, string> Fields { get; set; } = new Dictionary<string, string>();

        public string GetField(string key)
        {
            string value;
            return Fields != null && Fields.TryGetValue(key, out value) && value != null ? value : string.Empty;
        }

        public PersonnelRecord Clone()
        {
            return new PersonnelRecord
            {
                Index = Index,
                Fields = Fields == null
                    ? new Dictionary<string, string>()
                    : Fields.ToDictionary(kv => kv.Key, kv => kv.Value)
            };
        }

        /// <summary>生成日志用的简短描述，如 “工号=E001，姓名=张三”。</summary>
        public string Describe(RegisterMap map)
        {
            if (map == null) return string.Empty;
            return DescribeFields(map, Fields);
        }

        public static string DescribeFields(RegisterMap map, IDictionary<string, string> fields)
        {
            if (map == null || fields == null) return string.Empty;
            var parts = new List<string>();
            foreach (var f in map.Fields)
            {
                string v;
                if (fields.TryGetValue(f.Key, out v) && !string.IsNullOrEmpty(v))
                    parts.Add((f.DisplayName ?? f.Key) + "=" + v);
            }
            return string.Join("，", parts);
        }
    }
}
