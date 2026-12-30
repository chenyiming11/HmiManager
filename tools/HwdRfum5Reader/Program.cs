using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HwdRfum5Reader
{
    /// <summary>
    /// HWD-RFUM5 mini IC 读卡器（非 C 款，VID_7788 / PID_1226）C# 读取测试工具。
    /// 用法：HwdRfum5Reader.exe [--seconds N] [--verbose]
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            int seconds = 0;
            bool verbose = false;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--verbose" || arg == "-v") verbose = true;
                else if ((arg == "--seconds" || arg == "-s") && i + 1 < args.Length)
                {
                    int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds);
                    i++;
                }
                else if (int.TryParse(arg, out seconds))
                {
                    // 兼容位置参数：HwdRfum5Reader.exe 10
                }
            }

            using (var reader = new Rfum5Reader())
            {
                reader.Log += OnLog(verbose);
                reader.CardRead += (sender, e) =>
                {
                    Console.WriteLine();
                    Console.WriteLine("========== 读卡成功 ==========");
                    Console.WriteLine("卡号(原文) : " + e.RawText);
                    Console.WriteLine("长度       : " + e.RawText.Length);
                    Console.WriteLine("结束方式   : " + (e.TerminatedByKey ? "读卡器回车/制表符" : "超时自动结束"));
                    Console.WriteLine("按键耗时   : " + e.DurationMs + " ms");
                    Console.WriteLine("==============================");
                    Console.WriteLine();
                };

                IList<string> matched = reader.GetMatchingDeviceNames();
                if (matched.Count == 0)
                {
                    Console.WriteLine("未检测到 VID_7788/PID_1226 键盘设备，请确认读卡器已插入。");
                }
                else
                {
                    Console.WriteLine("已发现读卡器设备：");
                    foreach (string name in matched) Console.WriteLine("  " + name);
                }

                reader.Start();
                Console.WriteLine();
                Console.WriteLine("请将 IC 卡靠近读卡器刷卡（无需在此窗口有焦点）...");
                if (seconds > 0)
                {
                    Console.WriteLine("监听 " + seconds + " 秒后自动退出。");
                    System.Threading.Thread.Sleep(seconds * 1000);
                }
                else
                {
                    Console.WriteLine("按回车键退出。");
                    Console.ReadLine();
                }
                reader.Stop();
            }
            return 0;
        }

        private static Action<string> OnLog(bool verbose)
        {
            return message =>
            {
                if (verbose || message.StartsWith("注册", StringComparison.Ordinal) || message.StartsWith("创建"))
                    Console.WriteLine("[日志] " + message);
            };
        }
    }
}
