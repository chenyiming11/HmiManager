using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace HmiManager.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            Run("编码：ASCII/GBK/数值/浮点/Bool/Utf16 编解码", ProtocolTests.StringAndNumericCodec);
            Run("编码：字段校验与规范化", ProtocolTests.Validation);
            Run("配置：占位地图保存与加载往返", ProtocolTests.ConfigRoundTrip);
            Run("设备：读取全量人员", DeviceTests.ReadAll);
            Run("设备：新增人员并校验", DeviceTests.Add);
            Run("设备：修改人员并校验", DeviceTests.Update);
            Run("设备：修改冲突保护", DeviceTests.UpdateConflict);
            Run("设备：删除人员且索引前移", DeviceTests.DeleteAndShift);
            Run("设备：命令被 HMI 拒绝", DeviceTests.RejectedCommand);
            Run("设备：等待结果超时后自动同步", DeviceTests.ResultTimeout);
            Run("设备：离线时操作返回离线", DeviceTests.OfflineOperation);
            Run("轮询：触摸屏侧变更被自动同步", DeviceTests.PollDetectsChange);
            Run("主库：增删改与持久化", SyncTests.MasterStoreCrud);
            Run("下发：主库批量下发到设备", SyncTests.PushMasterToDevice);

            Console.WriteLine();
            Console.WriteLine("通过 " + _passed + "，失败 " + Failures.Count);
            foreach (string f in Failures)
                Console.WriteLine("  [失败] " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[通过] " + name);
            }
            catch (Exception ex)
            {
                Failures.Add(name + " -> " + ex.Message);
                Console.WriteLine("[失败] " + name + "：" + ex.Message);
            }
        }

        public static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        public static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(message + "（期望 " + expected + "，实际 " + actual + "）");
        }

        public static T Wait<T>(Task<T> task)
        {
            return task.GetAwaiter().GetResult();
        }

        public static void Wait(Task task)
        {
            task.GetAwaiter().GetResult();
        }
    }
}
