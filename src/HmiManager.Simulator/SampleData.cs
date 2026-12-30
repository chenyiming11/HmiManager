using System.Collections.Generic;

namespace HmiManager.Simulator
{
    /// <summary>生成模拟用的人员样例数据（与真实点位字段一致：employeeNo/name/password/pin/authority）。</summary>
    public static class SampleData
    {
        private static readonly string[] Names = { "张三", "李四", "王五", "赵六", "钱七", "孙八", "周九", "吴十" };

        public static List<Dictionary<string, string>> Create(int count)
        {
            var list = new List<Dictionary<string, string>>();
            for (int i = 0; i < count; i++)
            {
                list.Add(new Dictionary<string, string>
                {
                    { "employeeNo", "E" + (i + 1).ToString("000") },
                    { "name", i < Names.Length ? Names[i] : "人员" + (i + 1) },
                    { "password", "pw" + (i + 1).ToString("0000") },
                    { "pin", (1000 + i + 1).ToString() },
                    { "authority", ((i % 3) + 1).ToString() }
                });
            }
            return list;
        }
    }
}
