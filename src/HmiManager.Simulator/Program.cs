using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;

namespace HmiManager.Simulator
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            int port = 502;
            byte unitId = 1;
            int count = 3;
            int delayMs = 0;
            string configPath = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if ((a == "--port" || a == "-p") && i + 1 < args.Length) int.TryParse(args[++i], out port);
                else if ((a == "--unit" || a == "-u") && i + 1 < args.Length) byte.TryParse(args[++i], out unitId);
                else if ((a == "--count" || a == "-c") && i + 1 < args.Length) int.TryParse(args[++i], out count);
                else if ((a == "--delay" || a == "-d") && i + 1 < args.Length) int.TryParse(args[++i], out delayMs);
                else if ((a == "--config" || a == "-f") && i + 1 < args.Length) configPath = args[++i];
                else if (a == "--help" || a == "-h")
                {
                    PrintUsage();
                    return 0;
                }
            }

            AppOptions options;
            try
            {
                if (!string.IsNullOrEmpty(configPath))
                    options = ConfigStore.LoadOptions(configPath);
                else
                {
                    options = ConfigStore.CreatePlaceholderOptions();
                    options.RegisterMap.Validate();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("加载寄存器地图失败：" + ex.Message);
                return 1;
            }

            if (count < 0) count = 0;
            List<Dictionary<string, string>> initial = SampleData.Create(count);
            SimulatedHmi hmi;
            try
            {
                hmi = new SimulatedHmi(options.RegisterMap, initial)
                {
                    CommandProcessingDelayMs = Math.Max(0, delayMs),
                    LogToConsole = true
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine("初始化模拟 HMI 失败：" + ex.Message);
                return 1;
            }

            using (var slave = new ModbusTcpSlave(hmi, unitId))
            {
                try
                {
                    slave.Start(port);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("启动 Modbus 从站失败（端口 " + port + "）：" + ex.Message);
                    return 1;
                }

                Console.WriteLine("HMI 模拟器已启动：0.0.0.0:" + slave.Port + "，站号 " + unitId + "，初始人员 " + count + " 条，命令延迟 " + delayMs + " ms");
                Console.WriteLine("寄存器地图：select=" + options.RegisterMap.SelectAddress +
                                  " count=" + options.RegisterMap.CountAddress +
                                  " command=" + options.RegisterMap.CommandAddress +
                                  " result=" + options.RegisterMap.ResultAddress +
                                  " 参数区起始=" + options.RegisterMap.ParameterStartAddress +
                                  " 长度=" + options.RegisterMap.ParameterRegisterCount);
                Console.WriteLine("按 Ctrl+C 退出");

                var quit = new ManualResetEventSlim(false);
                Console.CancelKeyPress += (s, e) =>
                {
                    e.Cancel = true;
                    quit.Set();
                };
                quit.Wait();
            }
            return 0;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("用法：HmiManager.Simulator [选项]");
            Console.WriteLine("  --port,   -p  监听端口（默认 502；传 0 由系统分配）");
            Console.WriteLine("  --unit,   -u  Modbus 站号（默认 1）");
            Console.WriteLine("  --count,  -c  初始人员数量（默认 3）");
            Console.WriteLine("  --delay,  -d  每条命令的执行耗时 ms，用于模拟 HMI 扫描周期（默认 0）");
            Console.WriteLine("  --config, -f  appsettings.json 路径，用于读取寄存器地图（不传则用内置占位地图）");
        }
    }
}
