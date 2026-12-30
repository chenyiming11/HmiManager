using System;
using System.Collections.Generic;
using System.IO;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Protocol;

namespace HmiManager.Tests
{
    internal static class ProtocolTests
    {
        private static RegisterMap BuildMap()
        {
            var map = new RegisterMap
            {
                SelectAddress = 0,
                CountAddress = 1,
                CommandAddress = 2,
                ResultAddress = 3,
                SelectBaseIndex = 0,
                UniqueKeyField = "employeeNo",
                Fields = new List<FieldDefinition>
                {
                    new FieldDefinition { Key = "employeeNo", DisplayName = "工号", Address = 10, RegisterCount = 2, DataType = FieldDataType.String, Encoding = StringEncodingKind.Ascii, MaxLength = 4 },
                    new FieldDefinition { Key = "name", DisplayName = "姓名", Address = 12, RegisterCount = 4, DataType = FieldDataType.String, Encoding = StringEncodingKind.Gbk, MaxLength = 0 },
                    new FieldDefinition { Key = "authority", DisplayName = "操作权限", Address = 16, RegisterCount = 1, DataType = FieldDataType.UInt16 },
                    new FieldDefinition { Key = "flag", DisplayName = "标志", Address = 17, RegisterCount = 1, DataType = FieldDataType.Bool },
                    new FieldDefinition { Key = "big", DisplayName = "大数", Address = 18, RegisterCount = 2, DataType = FieldDataType.UInt32 },
                    new FieldDefinition { Key = "temp", DisplayName = "温度", Address = 20, RegisterCount = 2, DataType = FieldDataType.Float },
                    new FieldDefinition { Key = "delta", DisplayName = "偏移", Address = 22, RegisterCount = 1, DataType = FieldDataType.Int16 },
                    new FieldDefinition { Key = "wide", DisplayName = "宽字符", Address = 24, RegisterCount = 4, DataType = FieldDataType.String, Encoding = StringEncodingKind.Utf16 }
                }
            };
            map.Validate();
            return map;
        }

        public static void StringAndNumericCodec()
        {
            RegisterMap map = BuildMap();
            var fields = new Dictionary<string, string>
            {
                { "employeeNo", "A1B2" },
                { "name", "张三" },
                { "authority", "5" },
                { "flag", "true" },
                { "big", "70000" },
                { "temp", "12.5" },
                { "delta", "-2" },
                { "wide", "AB测" }
            };

            Dictionary<string, string> normalized;
            string error;
            Program.AssertTrue(RegisterCodec.TryValidateRecord(map, fields, out normalized, out error), "校验应通过：" + error);
            Program.AssertEqual("1", normalized["flag"], "Bool 应规范化为 1");

            ushort[] block = RegisterCodec.EncodeRecord(map, normalized);
            Program.AssertEqual(map.ParameterRegisterCount, block.Length, "参数块长度");
            Program.AssertEqual((ushort)0x4131, block[0], "工号寄存器 0 应为 'A''1'");
            Program.AssertEqual((ushort)0x4232, block[1], "工号寄存器 1 应为 'B''2'");
            Program.AssertEqual((ushort)1, block[8], "UInt32 高字");
            Program.AssertEqual((ushort)4464, block[9], "UInt32 低字");
            Program.AssertEqual((ushort)0xFFFE, block[12], "Int16 -2 的补码");
            Program.AssertTrue(block[2] != 0 && block[3] != 0, "GBK 中文应占用两个寄存器");
            Program.AssertEqual((ushort)'A', block[14], "Utf16 第一字符");
            Program.AssertEqual((ushort)0, block[17], "Utf16 空余寄存器应补 0");

            Dictionary<string, string> decoded = RegisterCodec.DecodeRecord(map, block);
            Program.AssertEqual("A1B2", decoded["employeeNo"], "工号往返");
            Program.AssertEqual("张三", decoded["name"], "GBK 姓名往返");
            Program.AssertEqual("5", decoded["authority"], "权限往返");
            Program.AssertEqual("1", decoded["flag"], "Bool 往返");
            Program.AssertEqual("70000", decoded["big"], "UInt32 往返");
            Program.AssertEqual("12.5", decoded["temp"], "Float 往返");
            Program.AssertEqual("-2", decoded["delta"], "Int16 往返");
            Program.AssertEqual("AB测", decoded["wide"], "Utf16 往返");
        }

        public static void Validation()
        {
            RegisterMap map = BuildMap();
            FieldDefinition employeeNo = map.FindField("employeeNo");
            FieldDefinition name = map.FindField("name");
            FieldDefinition authority = map.FindField("authority");

            string norm, err;
            // ASCII 字段拒绝中文
            Program.AssertTrue(!RegisterCodec.TryNormalize(employeeNo, "中文", out norm, out err), "ASCII 字段应拒绝中文");
            Program.AssertTrue(err.Contains("ASCII"), "错误提示应说明 ASCII：" + err);
            // ASCII 容量（2 寄存器 = 4 字符）
            Program.AssertTrue(!RegisterCodec.TryNormalize(employeeNo, "ABCDE", out norm, out err), "超长应被拒绝");
            Program.AssertTrue(err.Contains("长度"), "错误提示应为长度：" + err);
            Program.AssertTrue(RegisterCodec.TryNormalize(employeeNo, "ABCD", out norm, out err), "恰好 4 字符应通过");
            // GBK 按字节容量（4 寄存器 = 8 字节，中文 2 字节/字）
            Program.AssertTrue(RegisterCodec.TryNormalize(name, "四个汉字", out norm, out err), "8 字节中文应通过");
            Program.AssertTrue(!RegisterCodec.TryNormalize(name, "五个汉字呀", out norm, out err), "10 字节应超容量");
            Program.AssertTrue(err.Contains("字节"), "错误提示应为字节容量：" + err);
            // 数值范围
            Program.AssertTrue(!RegisterCodec.TryNormalize(authority, "abc", out norm, out err), "非数字应被拒绝");
            Program.AssertTrue(!RegisterCodec.TryNormalize(authority, "-1", out norm, out err), "负数应被拒绝");
            Program.AssertTrue(!RegisterCodec.TryNormalize(authority, "70000", out norm, out err), "超范围应被拒绝");
            Program.AssertTrue(RegisterCodec.TryNormalize(authority, " 12 ", out norm, out err) && norm == "12", "带空格数字应规范化");
            // 唯一键必填
            var noKey = new Dictionary<string, string>
            {
                { "employeeNo", "" }, { "name", "张三" }, { "authority", "1" }, { "flag", "1" },
                { "big", "1" }, { "temp", "1" }, { "delta", "1" }, { "wide", "A" }
            };
            Dictionary<string, string> normalized;
            Program.AssertTrue(!RegisterCodec.TryValidateRecord(map, noKey, out normalized, out err), "空唯一键应被拒绝");
            Program.AssertTrue(err.Contains("工号不能为空"), "错误提示应指明唯一键：" + err);
        }

        public static void ConfigRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "hmi-tests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "appsettings.json");
            try
            {
                // 文件不存在时自动生成默认配置
                AppOptions options = ConfigStore.LoadOptions(path);
                Program.AssertTrue(File.Exists(path), "未自动生成默认配置文件");
                Program.AssertEqual(2, options.Devices.Count, "默认设备数量");
                Program.AssertEqual(5, options.RegisterMap.Fields.Count, "默认字段数量");

                options.Devices[0].Name = "改过的设备";
                ConfigStore.SaveOptions(path, options);

                AppOptions loaded = ConfigStore.LoadOptions(path);
                Program.AssertEqual("改过的设备", loaded.Devices[0].Name, "设备名往返");
                Program.AssertEqual(40010, loaded.RegisterMap.SelectAddress, "select 地址往返");
                Program.AssertEqual(40011, loaded.RegisterMap.CountAddress, "count 地址往返");
                Program.AssertEqual(40012, loaded.RegisterMap.CommandAddress, "command 地址往返");
                Program.AssertEqual(40013, loaded.RegisterMap.ResultAddress, "result 地址往返");
                Program.AssertEqual(40021, loaded.RegisterMap.FindField("authority").Address, "字段地址往返");
                Program.AssertEqual(8, loaded.RegisterMap.FindField("password").RegisterCount, "密码寄存器长度往返");
                Program.AssertEqual(54, loaded.RegisterMap.ParameterRegisterCount, "参数区总长度（40020~40073）");
                Program.AssertEqual(StringEncodingKind.Utf16, loaded.RegisterMap.FindField("name").Encoding, "编码枚举往返");
                Program.AssertEqual(FieldDataType.UInt16, loaded.RegisterMap.FindField("pin").DataType, "类型枚举往返");
                Program.AssertEqual("其他命令正在执行", loaded.RegisterMap.ResultErrorMessages["16"], "错误码表往返");
                Program.AssertEqual("employeeNo", loaded.RegisterMap.UniqueKeyField, "唯一键字段往返");

                string text = File.ReadAllText(path);
                Program.AssertTrue(text.Contains("\n") && text.Contains("\"RegisterMap\""), "配置文件应为格式化 JSON");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
