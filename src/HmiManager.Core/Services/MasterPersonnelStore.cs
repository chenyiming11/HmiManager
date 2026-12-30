using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Protocol;

namespace HmiManager.Core.Services
{
    /// <summary>上位机本地主人员库（JSON 文件持久化），每次增删改后自动保存。</summary>
    public sealed class MasterPersonnelStore
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private readonly string _filePath;
        private readonly object _sync = new object();
        private readonly List<PersonnelRecord> _records = new List<PersonnelRecord>();

        public MasterPersonnelStore(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) throw new ArgumentNullException("filePath");
            _filePath = filePath;
        }

        public string FilePath { get { return _filePath; } }

        public event EventHandler Changed;

        public IReadOnlyList<PersonnelRecord> Records
        {
            get
            {
                lock (_sync) return _records.ToList();
            }
        }

        public void Load()
        {
            lock (_sync)
            {
                _records.Clear();
                if (File.Exists(_filePath))
                {
                    string json = File.ReadAllText(_filePath, new UTF8Encoding(false));
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        MasterFileDto dto = Serializer.Deserialize<MasterFileDto>(json);
                        if (dto != null && dto.Records != null)
                        {
                            foreach (MasterRecordDto r in dto.Records)
                            {
                                if (r == null || r.Fields == null) continue;
                                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                                foreach (var kv in r.Fields)
                                    fields[kv.Key] = kv.Value ?? string.Empty;
                                _records.Add(new PersonnelRecord { Index = -1, Fields = fields });
                            }
                        }
                    }
                }
            }
            RaiseChanged();
        }

        /// <summary>新增主库记录；字段校验失败或唯一键重复时抛出 InvalidOperationException。</summary>
        public PersonnelRecord Add(RegisterMap map, IDictionary<string, string> fields)
        {
            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(map, fields, out normalized, out error))
                throw new InvalidOperationException(error);

            string key = normalized[map.UniqueKeyField];
            PersonnelRecord record = new PersonnelRecord { Index = -1, Fields = normalized };
            lock (_sync)
            {
                if (FindIndexByKeyLocked(map.UniqueKeyField, key) >= 0)
                    throw new InvalidOperationException("主库中已存在" + KeyDisplayName(map) + "为“" + key + "”的人员");
                _records.Add(record);
                SaveLocked();
            }
            RaiseChanged();
            return record;
        }

        /// <summary>修改主库记录；唯一键重复（与其他记录冲突）时抛出 InvalidOperationException。</summary>
        public void Update(PersonnelRecord original, RegisterMap map, IDictionary<string, string> fields)
        {
            if (original == null) throw new ArgumentNullException("original");
            Dictionary<string, string> normalized;
            string error;
            if (!RegisterCodec.TryValidateRecord(map, fields, out normalized, out error))
                throw new InvalidOperationException(error);

            string key = normalized[map.UniqueKeyField];
            lock (_sync)
            {
                int idx = _records.IndexOf(original);
                if (idx < 0)
                    throw new InvalidOperationException("主库中找不到该记录，可能已被删除，请刷新");
                int dup = FindIndexByKeyLocked(map.UniqueKeyField, key);
                if (dup >= 0 && dup != idx)
                    throw new InvalidOperationException("主库中已存在" + KeyDisplayName(map) + "为“" + key + "”的人员");

                _records[idx] = new PersonnelRecord { Index = -1, Fields = normalized };
                SaveLocked();
            }
            RaiseChanged();
        }

        public void Remove(PersonnelRecord record)
        {
            if (record == null) return;
            lock (_sync)
            {
                int idx = _records.IndexOf(record);
                if (idx < 0) return;
                _records.RemoveAt(idx);
                SaveLocked();
            }
            RaiseChanged();
        }

        public PersonnelRecord FindByKey(string keyField, string keyValue)
        {
            lock (_sync)
            {
                int idx = FindIndexByKeyLocked(keyField, keyValue ?? string.Empty);
                return idx >= 0 ? _records[idx] : null;
            }
        }

        private int FindIndexByKeyLocked(string keyField, string keyValue)
        {
            for (int i = 0; i < _records.Count; i++)
            {
                if (string.Equals(_records[i].GetField(keyField), keyValue, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private static string KeyDisplayName(RegisterMap map)
        {
            FieldDefinition f = map.FindField(map.UniqueKeyField);
            return f == null ? map.UniqueKeyField : f.DisplayName;
        }

        private void SaveLocked()
        {
            string dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var dto = new MasterFileDto
            {
                Records = _records.Select(r => new MasterRecordDto
                {
                    Fields = new Dictionary<string, string>(r.Fields)
                }).ToList()
            };
            string compact = Serializer.Serialize(dto);
            File.WriteAllText(_filePath, JsonPrettyFormatter.Format(compact), new UTF8Encoding(false));
        }

        private void RaiseChanged()
        {
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        internal sealed class MasterFileDto
        {
            public List<MasterRecordDto> Records { get; set; }
        }

        internal sealed class MasterRecordDto
        {
            public Dictionary<string, string> Fields { get; set; }
        }
    }
}
