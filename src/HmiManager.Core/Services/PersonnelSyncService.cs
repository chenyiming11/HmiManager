using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HmiManager.Core.Models;
using HmiManager.Core.Session;

namespace HmiManager.Core.Services
{
    /// <summary>主库下发到某台 HMI 前的差异预览。</summary>
    public sealed class PushPlan
    {
        public int AddCount { get; set; }
        public int UpdateCount { get; set; }
        public int DeleteCount { get; set; }
        public int SameCount { get; set; }

        public string Summary
        {
            get
            {
                return "新增 " + AddCount + "，修改 " + UpdateCount + "，删除 " + DeleteCount + "，一致 " + SameCount;
            }
        }
    }

    /// <summary>一台设备的下发结果。</summary>
    public sealed class PushOutcome
    {
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public int Added { get; set; }
        public int Updated { get; set; }
        public int Deleted { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    /// <summary>主人员库与设备人员的差异比对、批量下发。</summary>
    public static class PersonnelSyncService
    {
        /// <summary>
        /// 计算下发预览。以唯一键匹配：设备缺失 → 新增；字段不同 → 修改；相同 → 一致；
        /// deleteExtras=true 时设备上多出来的人员计入删除。
        /// </summary>
        public static PushPlan BuildPlan(RegisterMap map, IReadOnlyList<PersonnelRecord> masterRecords,
            IReadOnlyList<PersonnelRecord> deviceRecords, bool deleteExtras)
        {
            var plan = new PushPlan();
            string keyField = map.UniqueKeyField;
            var deviceByKey = new Dictionary<string, PersonnelRecord>(StringComparer.Ordinal);
            if (deviceRecords != null)
            {
                foreach (PersonnelRecord d in deviceRecords)
                {
                    string k = d.GetField(keyField);
                    if (!deviceByKey.ContainsKey(k)) deviceByKey[k] = d;
                }
            }

            var masterKeys = new HashSet<string>(StringComparer.Ordinal);
            if (masterRecords != null)
            {
                foreach (PersonnelRecord m in masterRecords)
                {
                    string k = m.GetField(keyField);
                    masterKeys.Add(k);
                    PersonnelRecord d;
                    if (!deviceByKey.TryGetValue(k, out d))
                        plan.AddCount++;
                    else if (FieldsEqual(map, m.Fields, d.Fields))
                        plan.SameCount++;
                    else
                        plan.UpdateCount++;
                }
            }

            if (deleteExtras && deviceRecords != null)
            {
                foreach (PersonnelRecord d in deviceRecords)
                {
                    if (!masterKeys.Contains(d.GetField(keyField)))
                        plan.DeleteCount++;
                }
            }
            return plan;
        }

        /// <summary>
        /// 把主库人员下发到一台设备：先全量读取设备现状，再逐个 新增/修改，最后可选删除多余人员。
        /// 单条失败不中断后续，失败明细记录在 Errors 中。
        /// </summary>
        public static async Task<PushOutcome> PushAsync(HmiDevice device, RegisterMap map,
            IReadOnlyList<PersonnelRecord> masterRecords, bool deleteExtras,
            CancellationToken ct = default(CancellationToken))
        {
            var outcome = new PushOutcome
            {
                DeviceId = device.Config.Id,
                DeviceName = device.Config.Name
            };
            masterRecords = masterRecords ?? new List<PersonnelRecord>();
            string keyField = map.UniqueKeyField;

            HmiOperationResult refresh = await device.RefreshAsync(ct).ConfigureAwait(false);
            if (!refresh.Success)
            {
                outcome.Success = false;
                outcome.Message = "无法读取设备人员：" + refresh.Message;
                outcome.Failed = masterRecords.Count;
                outcome.Errors.Add(outcome.Message);
                return outcome;
            }

            // 1. 新增 / 修改
            foreach (PersonnelRecord master in masterRecords)
            {
                ct.ThrowIfCancellationRequested();
                string key = master.GetField(keyField);
                PersonnelRecord current = FindByKey(device.Cache, keyField, key);
                string label = Describe(map, master);

                if (current == null)
                {
                    HmiOperationResult r = await device.AddAsync(master.Fields, ct).ConfigureAwait(false);
                    if (r.Success) outcome.Added++;
                    else
                    {
                        outcome.Failed++;
                        outcome.Errors.Add(label + " 新增失败：" + r.Message);
                    }
                }
                else if (!FieldsEqual(map, master.Fields, current.Fields))
                {
                    HmiOperationResult r = await device.UpdateAsync(current, master.Fields, ct).ConfigureAwait(false);
                    if (r.Success) outcome.Updated++;
                    else
                    {
                        outcome.Failed++;
                        outcome.Errors.Add(label + " 修改失败：" + r.Message);
                    }
                }
                else
                {
                    outcome.Skipped++;
                }
            }

            // 2. 删除设备上存在但主库没有的人员（删除后设备缓存已全量刷新，每轮重新查找）
            if (deleteExtras)
            {
                var masterKeys = new HashSet<string>(masterRecords.Select(m => m.GetField(keyField)), StringComparer.Ordinal);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    PersonnelRecord extra = device.Cache.FirstOrDefault(rec => !masterKeys.Contains(rec.GetField(keyField)));
                    if (extra == null) break;
                    HmiOperationResult delResult = await device.DeleteAsync(extra, ct).ConfigureAwait(false);
                    if (delResult.Success)
                    {
                        outcome.Deleted++;
                    }
                    else
                    {
                        outcome.Failed++;
                        outcome.Errors.Add(Describe(map, extra) + " 删除失败：" + delResult.Message);
                        break;
                    }
                }
            }

            outcome.Success = outcome.Failed == 0;
            outcome.Message = string.Format("新增 {0}，修改 {1}，删除 {2}，一致 {3}，失败 {4}",
                outcome.Added, outcome.Updated, outcome.Deleted, outcome.Skipped, outcome.Failed);
            return outcome;
        }

        private static PersonnelRecord FindByKey(IReadOnlyList<PersonnelRecord> records, string keyField, string keyValue)
        {
            if (records == null) return null;
            for (int i = 0; i < records.Count; i++)
            {
                if (string.Equals(records[i].GetField(keyField), keyValue, StringComparison.Ordinal))
                    return records[i];
            }
            return null;
        }

        private static bool FieldsEqual(RegisterMap map, IDictionary<string, string> a, IDictionary<string, string> b)
        {
            foreach (FieldDefinition f in map.Fields)
            {
                string va = Get(a, f.Key);
                string vb = Get(b, f.Key);
                if (!string.Equals(va, vb, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static string Get(IDictionary<string, string> fields, string key)
        {
            string v;
            return fields != null && fields.TryGetValue(key, out v) && v != null ? v : string.Empty;
        }

        private static string Describe(RegisterMap map, PersonnelRecord record)
        {
            string text = record.Describe(map);
            return string.IsNullOrEmpty(text) ? "该记录" : text;
        }
    }
}
