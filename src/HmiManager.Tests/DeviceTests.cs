using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Modbus;
using HmiManager.Core.Protocol;
using HmiManager.Core.Session;
using HmiManager.Simulator;

namespace HmiManager.Tests
{
    internal static class DeviceTests
    {
        public static void ReadAll()
        {
            using (TestRig rig = TestRig.Create(3))
            {
                IReadOnlyList<PersonnelRecord> cache = rig.Device.Cache;
                Program.AssertEqual(3, cache.Count, "初始人员数");
                Program.AssertEqual(0, cache[0].Index, "首条索引");
                Program.AssertEqual("E001", cache[0].GetField("employeeNo"), "首条工号");
                Program.AssertEqual("张三", cache[0].GetField("name"), "首条姓名");
                Program.AssertEqual("pw0001", cache[0].GetField("password"), "首条密码");
                Program.AssertEqual("1001", cache[0].GetField("pin"), "首条 PIN 码");
                Program.AssertEqual("1", cache[0].GetField("authority"), "首条权限等级");
                Program.AssertEqual("2", cache[1].GetField("authority"), "第二条权限");
                Program.AssertEqual("王五", cache[2].GetField("name"), "第三条姓名");
                Program.AssertEqual(2, cache[2].Index, "第三条索引");
                Program.AssertEqual(3, rig.Device.PersonnelCount ?? -1, "count 对应人数");

                HmiOperationResult r = Program.Wait(rig.Device.RefreshAsync());
                Program.AssertTrue(r.Success, "手动刷新失败：" + r.Message);
            }
        }

        public static void Add()
        {
            using (TestRig rig = TestRig.Create(2))
            {
                var fields = new Dictionary<string, string>
                {
                    { "employeeNo", "E100" },
                    { "name", "新员工甲" },
                    { "authority", "3" }
                };
                HmiOperationResult r = Program.Wait(rig.Device.AddAsync(fields));
                Program.AssertTrue(r.Success, "新增失败：" + r.Message);
                Program.AssertEqual(3, rig.Device.Cache.Count, "新增后人数");
                Program.AssertEqual(3, rig.Device.PersonnelCount ?? -1, "count 寄存器对应人数");

                PersonnelRecord added = rig.Device.Cache[2];
                Program.AssertEqual(2, added.Index, "新增记录索引");
                Program.AssertEqual("E100", added.GetField("employeeNo"), "新增工号");
                Program.AssertEqual("新员工甲", added.GetField("name"), "新增姓名");
                Program.AssertEqual("3", added.GetField("authority"), "新增权限");

                // 字段校验失败不发往设备
                var invalid = new Dictionary<string, string> { { "employeeNo", "E101" }, { "name", "超长姓名超过上限十二个字啊" }, { "authority", "1" } };
                HmiOperationResult bad = Program.Wait(rig.Device.AddAsync(invalid));
                Program.AssertTrue(!bad.Success && bad.Status == HmiOperationStatus.ValidationFailed, "超长姓名应校验失败，实际 " + bad.Status);
                Program.AssertEqual(3, rig.Device.Cache.Count, "校验失败不应改变人数");
            }
        }

        public static void Update()
        {
            using (TestRig rig = TestRig.Create(3))
            {
                PersonnelRecord original = rig.Device.Cache[1];
                var updated = new Dictionary<string, string>
                {
                    { "employeeNo", "E002" },
                    { "name", "李四改" },
                    { "authority", "9" }
                };
                HmiOperationResult r = Program.Wait(rig.Device.UpdateAsync(original, updated));
                Program.AssertTrue(r.Success, "修改失败：" + r.Message);
                Program.AssertEqual("李四改", rig.Device.Cache[1].GetField("name"), "缓存应立即更新");

                Program.AssertTrue(Program.Wait(rig.Device.RefreshAsync()).Success, "刷新失败");
                Program.AssertEqual("李四改", rig.Device.Cache[1].GetField("name"), "设备端姓名应更新");
                Program.AssertEqual("9", rig.Device.Cache[1].GetField("authority"), "设备端权限应更新");
                Program.AssertEqual("王五", rig.Device.Cache[2].GetField("name"), "相邻记录不应受影响");
            }
        }

        public static void UpdateConflict()
        {
            using (TestRig rig = TestRig.Create(3))
            {
                PersonnelRecord original = rig.Device.Cache[1].Clone(); // E002

                // 模拟触摸屏本地把索引 1 的记录改成了 E999：数量不变，因此上位机缓存仍是旧快照
                var panelRecords = new List<Dictionary<string, string>>(SampleData.Create(3));
                panelRecords[1] = new Dictionary<string, string>
                {
                    { "employeeNo", "E999" }, { "name", "别人改的" }, { "authority", "2" }
                };
                rig.Hmi.ReplacePersonnelFromPanel(panelRecords);

                var updated = new Dictionary<string, string>
                {
                    { "employeeNo", "E002" },
                    { "name", "不应写入" },
                    { "authority", "1" }
                };
                HmiOperationResult r = Program.Wait(rig.Device.UpdateAsync(original, updated));
                Program.AssertTrue(!r.Success && r.Status == HmiOperationStatus.Conflict, "应判定冲突，实际 " + r.Status + " " + r.Message);
                Program.AssertTrue(r.Message.Contains("已被触摸屏改动"), "冲突提示不明确：" + r.Message);
                Program.AssertEqual("李四", rig.Device.Cache[1].GetField("name"), "冲突时不应改动缓存");

                // 刷新后可看到触摸屏改后的真实内容，且能继续修改
                Program.AssertTrue(Program.Wait(rig.Device.RefreshAsync()).Success, "刷新失败");
                Program.AssertEqual("E999", rig.Device.Cache[1].GetField("employeeNo"), "刷新后应看到 E999");
            }
        }

        public static void DeleteAndShift()
        {
            using (TestRig rig = TestRig.Create(3))
            {
                PersonnelRecord target = rig.Device.Cache[1]; // E002 李四
                HmiOperationResult r = Program.Wait(rig.Device.DeleteAsync(target));
                Program.AssertTrue(r.Success, "删除失败：" + r.Message);

                IReadOnlyList<PersonnelRecord> cache = rig.Device.Cache;
                Program.AssertEqual(2, cache.Count, "删除后人数");
                Program.AssertEqual("E001", cache[0].GetField("employeeNo"), "第一条保留");
                Program.AssertEqual("E003", cache[1].GetField("employeeNo"), "第三条应前移到索引 1");
                Program.AssertEqual(1, cache[1].Index, "前移后索引");

                Program.AssertTrue(Program.Wait(rig.Device.RefreshAsync()).Success, "刷新失败");
                Program.AssertEqual(2, rig.Device.Cache.Count, "刷新后仍为 2 条");
                Program.AssertEqual("王五", rig.Device.Cache[1].GetField("name"), "刷新后索引 1 应为王五");
            }
        }

        public static void RejectedCommand()
        {
            // 记录上限设为 2，与初始 2 条相同：模拟 HMI 返回 result=8（记录达到上限）
            using (TestRig rig = TestRig.Create(2, null, hmi => hmi.MaxRecords = 2))
            {
                var fields = new Dictionary<string, string>
                {
                    { "employeeNo", "E100" },
                    { "name", "超限新增" },
                    { "password", "pw0100" },
                    { "pin", "1100" },
                    { "authority", "1" }
                };
                HmiOperationResult r = Program.Wait(rig.Device.AddAsync(fields));
                Program.AssertTrue(!r.Success && r.Status == HmiOperationStatus.Rejected, "应为 HMI 拒绝，实际 " + r.Status + " " + r.Message);
                Program.AssertEqual((ushort)8, r.ResultCode, "错误码应为 8");
                Program.AssertTrue(r.Message.Contains("上限"), "错误码应翻译成中文：" + r.Message);
                Program.AssertEqual(2, rig.Device.Cache.Count, "失败后缓存不应变化");
            }
        }

        public static void ResultTimeout()
        {
            using (TestRig rig = TestRig.Create(2,
                map => { map.ResultTimeoutMs = 150; map.ResultPollIntervalMs = 20; },
                hmi => hmi.CommandProcessingDelayMs = 700))
            {
                var fields = new Dictionary<string, string>
                {
                    { "employeeNo", "E200" },
                    { "name", "超时新增" },
                    { "authority", "1" }
                };
                HmiOperationResult r = Program.Wait(rig.Device.AddAsync(fields));
                Program.AssertTrue(!r.Success && r.Status == HmiOperationStatus.Timeout, "应等待超时，实际 " + r.Status + " " + r.Message);

                // HMI 稍后才真正执行完命令；后台轮询应发现 count 变化并自动同步
                rig.WaitUntil(() => rig.Device.Cache.Count == 3
                                    && rig.Device.State == HmiConnectState.Online
                                    && rig.Device.Cache[2].GetField("employeeNo") == "E200",
                    4000, "超时后轮询自动同步");
            }
        }

        public static void OfflineOperation()
        {
            int freePort;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            AppOptions options = ConfigStore.CreatePlaceholderOptions();
            RegisterMap map = options.RegisterMap;
            map.SettleDelayMs = 10;
            map.RequestTimeoutMs = 500;
            map.ResultPollIntervalMs = 20;

            var config = new DeviceConfig
            {
                Id = "offline",
                Name = "离线设备",
                Host = "127.0.0.1",
                Port = freePort,
                UnitId = 1,
                PollIntervalMs = 150
            };
            var device = new HmiDevice(config, map);
            try
            {
                device.Start();
                var sw = Stopwatch.StartNew();
                while (!(device.State == HmiConnectState.Offline && !string.IsNullOrEmpty(device.LastError)) && sw.ElapsedMilliseconds < 4000)
                    Thread.Sleep(25);
                Program.AssertEqual(HmiConnectState.Offline, device.State, "应处于离线状态");
                Program.AssertTrue(!string.IsNullOrEmpty(device.LastError), "应记录离线原因");

                HmiOperationResult r = Program.Wait(device.AddAsync(new Dictionary<string, string>
                {
                    { "employeeNo", "E1" }, { "name", "离线" }, { "authority", "1" }
                }));
                Program.AssertTrue(!r.Success && r.Status == HmiOperationStatus.Offline, "离线操作应返回 Offline，实际 " + r.Status);
            }
            finally
            {
                device.Dispose();
            }
        }

        public static void PollDetectsChange()
        {
            using (TestRig rig = TestRig.Create(2))
            {
                var records = new List<Dictionary<string, string>>(SampleData.Create(2));
                records.Add(new Dictionary<string, string> { { "employeeNo", "E050" }, { "name", "触摸屏新增" }, { "authority", "2" } });
                rig.Hmi.ReplacePersonnelFromPanel(records);

                rig.WaitUntil(() => rig.Device.Cache.Count == 3 && rig.Device.Cache[2].GetField("employeeNo") == "E050",
                    3000, "轮询发现 count 增加并刷新");
                Program.AssertEqual("触摸屏新增", rig.Device.Cache[2].GetField("name"), "新增人员姓名");

                rig.Hmi.ReplacePersonnelFromPanel(SampleData.Create(1));
                rig.WaitUntil(() => rig.Device.Cache.Count == 1 && rig.Device.Cache[0].GetField("employeeNo") == "E001",
                    3000, "轮询发现数量减少并刷新");
            }
        }
    }
}
