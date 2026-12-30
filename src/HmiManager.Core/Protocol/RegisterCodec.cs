using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HmiManager.Core.Models;

namespace HmiManager.Core.Protocol
{
    /// <summary>
    /// 人员字段与保持寄存器之间的编解码。
    /// 多寄存器数值统一为高字在前（大端），字符串：
    /// Ascii/Gbk 每寄存器 2 字节（高字节在前），Utf16 每寄存器 1 个字符，空余补 0。
    /// </summary>
    public static class RegisterCodec
    {
        private static readonly Encoding GbkEncoding = Encoding.GetEncoding(936);
        private static readonly Encoding AsciiEncoding = Encoding.ASCII;

        /// <summary>校验并规范化一条人员记录的全部字段；唯一键不能为空。</summary>
        public static bool TryValidateRecord(RegisterMap map, IDictionary<string, string> fields,
            out Dictionary<string, string> normalized, out string error)
        {
            normalized = new Dictionary<string, string>(StringComparer.Ordinal);
            if (map == null || fields == null)
            {
                error = "字段不能为空";
                return false;
            }

            foreach (var f in map.Fields)
            {
                string raw;
                if (!fields.TryGetValue(f.Key, out raw))
                    raw = f.DefaultValue ?? string.Empty;

                string norm;
                string err;
                if (!TryNormalize(f, raw, out norm, out err))
                {
                    error = (f.DisplayName ?? f.Key) + "：" + err;
                    return false;
                }
                normalized[f.Key] = norm;
            }

            FieldDefinition uniqueField = map.FindField(map.UniqueKeyField);
            string keyValue;
            normalized.TryGetValue(map.UniqueKeyField, out keyValue);
            if (string.IsNullOrEmpty(keyValue))
            {
                error = (uniqueField == null ? map.UniqueKeyField : uniqueField.DisplayName) + "不能为空";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>校验并规范化单个字段值。</summary>
        public static bool TryNormalize(FieldDefinition field, string rawValue, out string normalized, out string error)
        {
            normalized = null;
            error = null;
            string value = rawValue == null ? string.Empty : rawValue;

            switch (field.DataType)
            {
                case FieldDataType.UInt16:
                    {
                        ushort v;
                        if (!ushort.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            error = "应为 0~65535 的整数";
                            return false;
                        }
                        normalized = v.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                case FieldDataType.Int16:
                    {
                        short v;
                        if (!short.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            error = "应为 -32768~32767 的整数";
                            return false;
                        }
                        normalized = v.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                case FieldDataType.UInt32:
                    {
                        uint v;
                        if (!uint.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            error = "应为 0~4294967295 的整数";
                            return false;
                        }
                        normalized = v.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                case FieldDataType.Int32:
                    {
                        int v;
                        if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            error = "应为 -2147483648~2147483647 的整数";
                            return false;
                        }
                        normalized = v.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                case FieldDataType.Float:
                    {
                        float v;
                        if (!float.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                            || float.IsNaN(v) || float.IsInfinity(v))
                        {
                            error = "应为有效的浮点数";
                            return false;
                        }
                        normalized = v.ToString("R", CultureInfo.InvariantCulture);
                        return true;
                    }
                case FieldDataType.Bool:
                    {
                        switch (value.Trim().ToLowerInvariant())
                        {
                            case "1":
                            case "true":
                            case "是":
                                normalized = "1";
                                return true;
                            case "0":
                            case "false":
                            case "否":
                                normalized = "0";
                                return true;
                            default:
                                error = "应为 1/0 或 true/false";
                                return false;
                        }
                    }
                case FieldDataType.String:
                    return TryNormalizeString(field, value, out normalized, out error);
                default:
                    error = "不支持的字段类型";
                    return false;
            }
        }

        private static bool TryNormalizeString(FieldDefinition field, string value, out string normalized, out string error)
        {
            normalized = null;
            error = null;
            if (string.IsNullOrEmpty(value))
            {
                normalized = string.Empty;
                return true;
            }
            if (value.IndexOf('\0') >= 0)
            {
                error = "不能包含空字符";
                return false;
            }

            int regCapacity = field.RegisterCount;
            switch (field.Encoding)
            {
                case StringEncodingKind.Ascii:
                    {
                        int capChars = regCapacity * 2;
                        int limit = field.MaxLength > 0 ? Math.Min(field.MaxLength, capChars) : capChars;
                        foreach (char c in value)
                        {
                            if (c > 0x7F)
                            {
                                error = "包含非 ASCII 字符（中文等请将字段编码配置为 Gbk）";
                                return false;
                            }
                        }
                        if (value.Length > limit)
                        {
                            error = "长度超过上限（最多 " + limit + " 个字符）";
                            return false;
                        }
                        normalized = value;
                        return true;
                    }
                case StringEncodingKind.Gbk:
                    {
                        if (field.MaxLength > 0 && value.Length > field.MaxLength)
                        {
                            error = "长度超过上限（最多 " + field.MaxLength + " 个字符）";
                            return false;
                        }
                        int bytes = GbkEncoding.GetByteCount(value);
                        int capBytes = regCapacity * 2;
                        if (bytes > capBytes)
                        {
                            error = "编码后字节数超过寄存器容量（最多 " + capBytes + " 字节，当前 " + bytes + " 字节）";
                            return false;
                        }
                        normalized = value;
                        return true;
                    }
                case StringEncodingKind.Utf16:
                    {
                        int limit = field.MaxLength > 0 ? Math.Min(field.MaxLength, regCapacity) : regCapacity;
                        if (value.Length > limit)
                        {
                            error = "长度超过上限（最多 " + limit + " 个字符）";
                            return false;
                        }
                        normalized = value;
                        return true;
                    }
                default:
                    error = "不支持的字符串编码";
                    return false;
            }
        }

        /// <summary>把整条记录编码成参数区寄存器块（长度 = ParameterRegisterCount）。</summary>
        public static ushort[] EncodeRecord(RegisterMap map, IDictionary<string, string> fields)
        {
            var block = new ushort[map.ParameterRegisterCount];
            foreach (var f in map.Fields)
            {
                string raw;
                if (fields == null || !fields.TryGetValue(f.Key, out raw))
                    raw = f.DefaultValue ?? string.Empty;
                string normalized;
                string error;
                if (!TryNormalize(f, raw, out normalized, out error))
                    throw new FormatException((f.DisplayName ?? f.Key) + "：" + error);
                EncodeField(f, normalized, block, map.ParameterStartAddress);
            }
            return block;
        }

        /// <summary>把参数区寄存器块解码成字段字典（包含全部字段）。</summary>
        public static Dictionary<string, string> DecodeRecord(RegisterMap map, ushort[] block)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in map.Fields)
                fields[f.Key] = DecodeField(f, block, map.ParameterStartAddress);
            return fields;
        }

        /// <summary>编码单个字段到 block（blockStartAddress 为 block[0] 对应的保持寄存器地址）。</summary>
        public static void EncodeField(FieldDefinition field, string normalizedValue, ushort[] block, int blockStartAddress)
        {
            string value = normalizedValue ?? string.Empty;
            int offset = field.Address - blockStartAddress;
            for (int i = 0; i < field.RegisterCount; i++)
                block[offset + i] = 0;

            switch (field.DataType)
            {
                case FieldDataType.UInt16:
                    block[offset] = ushort.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case FieldDataType.Int16:
                    block[offset] = unchecked((ushort)short.Parse(value, CultureInfo.InvariantCulture));
                    break;
                case FieldDataType.UInt32:
                    {
                        uint v = uint.Parse(value, CultureInfo.InvariantCulture);
                        block[offset] = (ushort)(v >> 16);
                        block[offset + 1] = (ushort)(v & 0xFFFF);
                        break;
                    }
                case FieldDataType.Int32:
                    {
                        uint v = unchecked((uint)int.Parse(value, CultureInfo.InvariantCulture));
                        block[offset] = (ushort)(v >> 16);
                        block[offset + 1] = (ushort)(v & 0xFFFF);
                        break;
                    }
                case FieldDataType.Float:
                    {
                        float f = float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                        uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);
                        block[offset] = (ushort)(bits >> 16);
                        block[offset + 1] = (ushort)(bits & 0xFFFF);
                        break;
                    }
                case FieldDataType.Bool:
                    block[offset] = value == "1" ? (ushort)1 : (ushort)0;
                    break;
                case FieldDataType.String:
                    EncodeString(field, value, block, offset);
                    break;
            }
        }

        private static void EncodeString(FieldDefinition field, string value, ushort[] block, int offset)
        {
            if (field.Encoding == StringEncodingKind.Utf16)
            {
                for (int i = 0; i < value.Length && i < field.RegisterCount; i++)
                    block[offset + i] = value[i];
                return;
            }

            byte[] bytes = field.Encoding == StringEncodingKind.Gbk
                ? GbkEncoding.GetBytes(value)
                : AsciiEncoding.GetBytes(value);
            int capBytes = field.RegisterCount * 2;
            for (int i = 0; i < field.RegisterCount; i++)
            {
                int b0Index = i * 2;
                int b1Index = i * 2 + 1;
                byte hi = b0Index < bytes.Length && b0Index < capBytes ? bytes[b0Index] : (byte)0;
                byte lo = b1Index < bytes.Length && b1Index < capBytes ? bytes[b1Index] : (byte)0;
                block[offset + i] = (ushort)((hi << 8) | lo);
            }
        }

        /// <summary>从 block 中解码单个字段。</summary>
        public static string DecodeField(FieldDefinition field, ushort[] block, int blockStartAddress)
        {
            int offset = field.Address - blockStartAddress;
            switch (field.DataType)
            {
                case FieldDataType.UInt16:
                    return block[offset].ToString(CultureInfo.InvariantCulture);
                case FieldDataType.Int16:
                    return unchecked((short)block[offset]).ToString(CultureInfo.InvariantCulture);
                case FieldDataType.UInt32:
                    {
                        uint v = ((uint)block[offset] << 16) | block[offset + 1];
                        return v.ToString(CultureInfo.InvariantCulture);
                    }
                case FieldDataType.Int32:
                    {
                        uint uv = ((uint)block[offset] << 16) | block[offset + 1];
                        return unchecked((int)uv).ToString(CultureInfo.InvariantCulture);
                    }
                case FieldDataType.Float:
                    {
                        uint bits = ((uint)block[offset] << 16) | block[offset + 1];
                        float f = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
                        return f.ToString("R", CultureInfo.InvariantCulture);
                    }
                case FieldDataType.Bool:
                    return block[offset] != 0 ? "1" : "0";
                case FieldDataType.String:
                    return DecodeString(field, block, offset);
                default:
                    return string.Empty;
            }
        }

        private static string DecodeString(FieldDefinition field, ushort[] block, int offset)
        {
            if (field.Encoding == StringEncodingKind.Utf16)
            {
                var chars = new StringBuilder(field.RegisterCount);
                for (int i = 0; i < field.RegisterCount; i++)
                {
                    ushort reg = block[offset + i];
                    if (reg == 0) break;
                    chars.Append((char)reg);
                }
                return chars.ToString();
            }

            var bytes = new List<byte>(field.RegisterCount * 2);
            for (int i = 0; i < field.RegisterCount; i++)
            {
                ushort reg = block[offset + i];
                byte hi = (byte)(reg >> 8);
                byte lo = (byte)(reg & 0xFF);
                if (hi == 0) break;
                bytes.Add(hi);
                if (lo == 0) break;
                bytes.Add(lo);
            }
            byte[] arr = bytes.ToArray();
            return field.Encoding == StringEncodingKind.Gbk
                ? GbkEncoding.GetString(arr)
                : AsciiEncoding.GetString(arr);
        }
    }
}
