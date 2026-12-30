using System;
using System.Text;

namespace HmiManager.Core.Configuration
{
    /// <summary>把紧凑 JSON 格式化成两空格缩进的易读文本（仅用于配置文件输出）。</summary>
    internal static class JsonPrettyFormatter
    {
        public static string Format(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            var sb = new StringBuilder(json.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inString = true;
                        sb.Append(c);
                        break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']'))
                        {
                            sb.Append(json[++i]);
                            break;
                        }
                        indent++;
                        AppendNewLine(sb, indent);
                        break;
                    case '}':
                    case ']':
                        indent = Math.Max(0, indent - 1);
                        AppendNewLine(sb, indent);
                        sb.Append(c);
                        break;
                    case ',':
                        sb.Append(c);
                        AppendNewLine(sb, indent);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(c)) sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static void AppendNewLine(StringBuilder sb, int indent)
        {
            sb.AppendLine();
            sb.Append(' ', indent * 2);
        }
    }
}
