using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using HmiManager.Core.Models;

namespace HmiManager.Core.Configuration
{
    /// <summary>
    /// appsettings.json 的读写。配置 DTO 全部使用原始类型（枚举用字符串），便于人工编辑。
    /// </summary>
    public static class ConfigStore
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        /// <summary>占位寄存器地图：真实地址表确定后只需修改配置文件，代码无需改动。</summary>
        public static AppOptions CreatePlaceholderOptions()
        {
            return new AppOptions
            {
                MasterStorePath = "data/master.json",
                Devices = new List<DeviceConfig>
                {
                    new DeviceConfig { Id = "hmi-01", Name = "1号线-上料机", Host = "192.168.1.10", Port = 502, UnitId = 1, Enabled = true, PollIntervalMs = 3000 },
                    new DeviceConfig { Id = "hmi-02", Name = "1号线-包装机", Host = "192.168.1.11", Port = 502, UnitId = 1, Enabled = true, PollIntervalMs = 3000 }
                },
                RegisterMap = new RegisterMap
                {
                    // 真实点位（HMI 配方数据库系统寄存器映射）：
                    // 待实测项：4x-40010 按保持寄存器地址直接使用；字符串编码暂按 Utf16 占位
                    SelectAddress = 40010,
                    CountAddress = 40011,
                    CommandAddress = 40012,
                    ResultAddress = 40013,
                    SelectBaseIndex = 0,
                    AddCommand = 1,
                    ModifyCommand = 2,
                    DeleteCommand = 3,
                    ResultOk = 1,
                    ClearResultBeforeCommand = true,
                    SettleDelayMs = 80,
                    ResultPollIntervalMs = 100,
                    ResultTimeoutMs = 3000,
                    RequestTimeoutMs = 2000,
                    UniqueKeyField = "employeeNo",
                    ResultErrorMessages = new Dictionary<string, string>
                    {
                        { "2", "选择的记录不存在" },
                        { "4", "未知的命令" },
                        { "8", "记录达到上限（10000 笔），无法再加入新记录" },
                        { "16", "其他命令正在执行" },
                        { "32", "传送命令失败" },
                        { "64", "数值超出数据范围限制" }
                    },
                    Fields = new List<FieldDefinition>
                    {
                        new FieldDefinition { Key = "employeeNo", DisplayName = "用户工号", Address = 40058, RegisterCount = 8, DataType = FieldDataType.String, Encoding = StringEncodingKind.Utf16, MaxLength = 8, DefaultValue = "" },
                        new FieldDefinition { Key = "name", DisplayName = "用户名称", Address = 40050, RegisterCount = 8, DataType = FieldDataType.String, Encoding = StringEncodingKind.Utf16, MaxLength = 8, DefaultValue = "" },
                        new FieldDefinition { Key = "password", DisplayName = "用户密码", Address = 40066, RegisterCount = 8, DataType = FieldDataType.String, Encoding = StringEncodingKind.Utf16, MaxLength = 8, DefaultValue = "" },
                        new FieldDefinition { Key = "pin", DisplayName = "PIN码", Address = 40020, RegisterCount = 1, DataType = FieldDataType.UInt16, MaxLength = 0, DefaultValue = "0" },
                        new FieldDefinition { Key = "authority", DisplayName = "权限等级", Address = 40021, RegisterCount = 1, DataType = FieldDataType.UInt16, MaxLength = 0, DefaultValue = "1" }
                    }
                }
            };
        }

        public static AppOptions LoadOptions(string path)
        {
            if (!File.Exists(path))
            {
                AppOptions defaults = CreatePlaceholderOptions();
                SaveOptions(path, defaults);
                return defaults;
            }

            string json = File.ReadAllText(path, new UTF8Encoding(false));
            AppOptionsDto dto = Serializer.Deserialize<AppOptionsDto>(json);
            if (dto == null)
                throw new InvalidOperationException("配置文件内容为空：" + path);

            AppOptions options = ToDomain(dto);
            options.RegisterMap.Validate();
            return options;
        }

        public static void SaveOptions(string path, AppOptions options)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string compact = Serializer.Serialize(ToDto(options));
            File.WriteAllText(path, JsonPrettyFormatter.Format(compact), new UTF8Encoding(false));
        }

        // ---------------- DTO 映射 ----------------

        private static AppOptions ToDomain(AppOptionsDto dto)
        {
            var options = new AppOptions
            {
                MasterStorePath = string.IsNullOrEmpty(dto.MasterStorePath) ? "data/master.json" : dto.MasterStorePath,
                Devices = new List<DeviceConfig>(),
                RegisterMap = new RegisterMap()
            };

            if (dto.Devices != null)
            {
                foreach (var d in dto.Devices)
                {
                    options.Devices.Add(new DeviceConfig
                    {
                        Id = string.IsNullOrEmpty(d.Id) ? "hmi-" + Guid.NewGuid().ToString("N").Substring(0, 6) : d.Id,
                        Name = d.Name ?? string.Empty,
                        Host = d.Host ?? string.Empty,
                        Port = d.Port ?? 502,
                        UnitId = (byte)(d.UnitId ?? 1),
                        Enabled = d.Enabled ?? true,
                        PollIntervalMs = d.PollIntervalMs ?? 3000
                    });
                }
            }

            RegisterMapDto rd = dto.RegisterMap ?? new RegisterMapDto();
            RegisterMap map = options.RegisterMap;
            map.SelectAddress = rd.SelectAddress ?? 0;
            map.CountAddress = rd.CountAddress ?? 1;
            map.CommandAddress = rd.CommandAddress ?? 2;
            map.ResultAddress = rd.ResultAddress ?? 3;
            map.SelectBaseIndex = rd.SelectBaseIndex ?? 0;
            map.AddCommand = (ushort)(rd.AddCommand ?? 1);
            map.ModifyCommand = (ushort)(rd.ModifyCommand ?? 2);
            map.DeleteCommand = (ushort)(rd.DeleteCommand ?? 3);
            map.ResultOk = (ushort)(rd.ResultOk ?? 1);
            map.ClearResultBeforeCommand = rd.ClearResultBeforeCommand ?? true;
            map.SettleDelayMs = rd.SettleDelayMs ?? 80;
            map.ResultPollIntervalMs = rd.ResultPollIntervalMs ?? 100;
            map.ResultTimeoutMs = rd.ResultTimeoutMs ?? 3000;
            map.RequestTimeoutMs = rd.RequestTimeoutMs ?? 2000;
            map.UniqueKeyField = string.IsNullOrEmpty(rd.UniqueKeyField) ? "employeeNo" : rd.UniqueKeyField;
            map.ResultErrorMessages = rd.ResultErrorMessages ?? new Dictionary<string, string>();

            map.Fields = new List<FieldDefinition>();
            if (rd.Fields != null)
            {
                foreach (var f in rd.Fields)
                {
                    FieldDataType dataType;
                    if (!Enum.TryParse(f.DataType ?? "UInt16", true, out dataType))
                        throw new InvalidOperationException("字段 " + f.Key + " 的 dataType 非法：" + f.DataType);
                    StringEncodingKind encoding;
                    if (!Enum.TryParse(f.Encoding ?? "Ascii", true, out encoding))
                        throw new InvalidOperationException("字段 " + f.Key + " 的 encoding 非法：" + f.Encoding);

                    map.Fields.Add(new FieldDefinition
                    {
                        Key = f.Key,
                        DisplayName = string.IsNullOrEmpty(f.DisplayName) ? f.Key : f.DisplayName,
                        Address = f.Address ?? 0,
                        RegisterCount = f.RegisterCount ?? 1,
                        DataType = dataType,
                        Encoding = encoding,
                        MaxLength = f.MaxLength ?? 0,
                        ReadOnly = f.ReadOnly ?? false,
                        DefaultValue = f.DefaultValue ?? string.Empty
                    });
                }
            }

            return options;
        }

        private static AppOptionsDto ToDto(AppOptions options)
        {
            var dto = new AppOptionsDto
            {
                MasterStorePath = options.MasterStorePath,
                Devices = new List<DeviceDto>(),
                RegisterMap = new RegisterMapDto()
            };

            foreach (var d in options.Devices)
            {
                dto.Devices.Add(new DeviceDto
                {
                    Id = d.Id,
                    Name = d.Name,
                    Host = d.Host,
                    Port = d.Port,
                    UnitId = d.UnitId,
                    Enabled = d.Enabled,
                    PollIntervalMs = d.PollIntervalMs
                });
            }

            RegisterMap m = options.RegisterMap;
            dto.RegisterMap = new RegisterMapDto
            {
                SelectAddress = m.SelectAddress,
                CountAddress = m.CountAddress,
                CommandAddress = m.CommandAddress,
                ResultAddress = m.ResultAddress,
                SelectBaseIndex = m.SelectBaseIndex,
                AddCommand = m.AddCommand,
                ModifyCommand = m.ModifyCommand,
                DeleteCommand = m.DeleteCommand,
                ResultOk = m.ResultOk,
                ClearResultBeforeCommand = m.ClearResultBeforeCommand,
                SettleDelayMs = m.SettleDelayMs,
                ResultPollIntervalMs = m.ResultPollIntervalMs,
                ResultTimeoutMs = m.ResultTimeoutMs,
                RequestTimeoutMs = m.RequestTimeoutMs,
                UniqueKeyField = m.UniqueKeyField,
                ResultErrorMessages = m.ResultErrorMessages ?? new Dictionary<string, string>(),
                Fields = new List<FieldDto>()
            };
            foreach (var f in m.Fields)
            {
                dto.RegisterMap.Fields.Add(new FieldDto
                {
                    Key = f.Key,
                    DisplayName = f.DisplayName,
                    Address = f.Address,
                    RegisterCount = f.RegisterCount,
                    DataType = f.DataType.ToString(),
                    Encoding = f.Encoding.ToString(),
                    MaxLength = f.MaxLength,
                    ReadOnly = f.ReadOnly,
                    DefaultValue = f.DefaultValue
                });
            }
            return dto;
        }

        internal sealed class AppOptionsDto
        {
            public string MasterStorePath { get; set; }
            public List<DeviceDto> Devices { get; set; }
            public RegisterMapDto RegisterMap { get; set; }
        }

        internal sealed class DeviceDto
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Host { get; set; }
            public int? Port { get; set; }
            public int? UnitId { get; set; }
            public bool? Enabled { get; set; }
            public int? PollIntervalMs { get; set; }
        }

        internal sealed class RegisterMapDto
        {
            public int? SelectAddress { get; set; }
            public int? CountAddress { get; set; }
            public int? CommandAddress { get; set; }
            public int? ResultAddress { get; set; }
            public int? SelectBaseIndex { get; set; }
            public int? AddCommand { get; set; }
            public int? ModifyCommand { get; set; }
            public int? DeleteCommand { get; set; }
            public int? ResultOk { get; set; }
            public bool? ClearResultBeforeCommand { get; set; }
            public int? SettleDelayMs { get; set; }
            public int? ResultPollIntervalMs { get; set; }
            public int? ResultTimeoutMs { get; set; }
            public int? RequestTimeoutMs { get; set; }
            public string UniqueKeyField { get; set; }
            public Dictionary<string, string> ResultErrorMessages { get; set; }
            public List<FieldDto> Fields { get; set; }
        }

        internal sealed class FieldDto
        {
            public string Key { get; set; }
            public string DisplayName { get; set; }
            public int? Address { get; set; }
            public int? RegisterCount { get; set; }
            public string DataType { get; set; }
            public string Encoding { get; set; }
            public int? MaxLength { get; set; }
            public bool? ReadOnly { get; set; }
            public string DefaultValue { get; set; }
        }
    }
}
