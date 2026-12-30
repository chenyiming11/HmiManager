using System;
using System.Collections.Generic;
using System.IO;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Services;

namespace HmiManager.Tests
{
    internal static class SyncTests
    {
        public static void MasterStoreCrud()
        {
            string dir = Path.Combine(Path.GetTempPath(), "hmi-master-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "master.json");
            try
            {
                AppOptions options = ConfigStore.CreatePlaceholderOptions();
                RegisterMap map = options.RegisterMap;

                var store = new MasterPersonnelStore(file);
                store.Load();
                Program.AssertEqual(0, store.Records.Count, "初始主库应为空");

                PersonnelRecord a = store.Add(map, new Dictionary<string, string>
                {
                    { "employeeNo", "M001" }, { "name", "主库甲" }, { "authority", "1" }
                });
                store.Add(map, new Dictionary<string, string>
                {
                    { "employeeNo", "M002" }, { "name", "主库乙" }, { "authority", "2" }
                });
                Program.AssertEqual(2, store.Records.Count, "新增后数量");

                bool dupThrown = false;
                try
                {
                    store.Add(map, new Dictionary<string, string>
                    {
                        { "employeeNo", "M001" }, { "name", "重复" }, { "authority", "1" }
                    });
                }
                catch (InvalidOperationException)
                {
                    dupThrown = true;
                }
                Program.AssertTrue(dupThrown, "唯一键重复应抛出异常");

                store.Update(a, map, new Dictionary<string, string>
                {
                    { "employeeNo", "M001" }, { "name", "主库甲改" }, { "authority", "3" }
                });

                var reloaded = new MasterPersonnelStore(file);
                reloaded.Load();
                Program.AssertEqual(2, reloaded.Records.Count, "重载后数量");
                Program.AssertEqual("主库甲改", reloaded.FindByKey("employeeNo", "M001").GetField("name"), "重载后内容");
                Program.AssertEqual("M002", reloaded.Records[1].GetField("employeeNo"), "记录顺序保持");
                Program.AssertEqual("2", reloaded.Records[1].GetField("authority"), "权限保持");

                reloaded.Remove(reloaded.FindByKey("employeeNo", "M002"));
                var reloaded2 = new MasterPersonnelStore(file);
                reloaded2.Load();
                Program.AssertEqual(1, reloaded2.Records.Count, "删除重载后数量");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        public static void PushMasterToDevice()
        {
            // 设备初始：E001 张三 1、E002 李四 2、E003 王五 3
            using (TestRig rig = TestRig.Create(3))
            {
                var master = new List<PersonnelRecord>
                {
                    new PersonnelRecord { Fields = new Dictionary<string, string> { { "employeeNo", "E001" }, { "name", "张三" }, { "password", "pw0001" }, { "pin", "1001" }, { "authority", "1" } } },
                    new PersonnelRecord { Fields = new Dictionary<string, string> { { "employeeNo", "E002" }, { "name", "李四v2" }, { "password", "pw0002" }, { "pin", "1002" }, { "authority", "9" } } },
                    new PersonnelRecord { Fields = new Dictionary<string, string> { { "employeeNo", "E004" }, { "name", "新员工丁" }, { "password", "pw0004" }, { "pin", "1004" }, { "authority", "2" } } }
                };

                PushPlan plan = PersonnelSyncService.BuildPlan(rig.Map, master, rig.Device.Cache, true);
                Program.AssertEqual(1, plan.AddCount, "预览新增数");
                Program.AssertEqual(1, plan.UpdateCount, "预览修改数");
                Program.AssertEqual(1, plan.DeleteCount, "预览删除数");
                Program.AssertEqual(1, plan.SameCount, "预览一致数");

                PushOutcome outcome = Program.Wait(PersonnelSyncService.PushAsync(rig.Device, rig.Map, master, true));
                Program.AssertTrue(outcome.Success, "下发应成功：" + outcome.Message + " " + string.Join("；", outcome.Errors));
                Program.AssertEqual(1, outcome.Added, "实际新增");
                Program.AssertEqual(1, outcome.Updated, "实际修改");
                Program.AssertEqual(1, outcome.Deleted, "实际删除");
                Program.AssertEqual(1, outcome.Skipped, "实际跳过");

                IReadOnlyList<PersonnelRecord> cache = rig.Device.Cache;
                Program.AssertEqual(3, cache.Count, "下发后设备人数");
                Program.AssertEqual("E001", cache[0].GetField("employeeNo"), "第一条应为 E001");
                Program.AssertEqual("李四v2", cache[1].GetField("name"), "第二条应被修改");
                Program.AssertEqual("9", cache[1].GetField("authority"), "第二条权限应被修改");
                Program.AssertEqual("E004", cache[2].GetField("employeeNo"), "新员工应追加在末尾");
                Program.AssertEqual("新员工丁", cache[2].GetField("name"), "新员工姓名");

                PushPlan plan2 = PersonnelSyncService.BuildPlan(rig.Map, master, rig.Device.Cache, true);
                Program.AssertEqual(0, plan2.AddCount + plan2.UpdateCount + plan2.DeleteCount, "再次预览应无变更");
                Program.AssertEqual(3, plan2.SameCount, "再次预览应全部一致");
            }
        }
    }
}
