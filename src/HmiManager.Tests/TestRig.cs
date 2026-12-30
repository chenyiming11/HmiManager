using System;
using System.Diagnostics;
using System.Threading;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Session;
using HmiManager.Simulator;

namespace HmiManager.Tests
{
    /// <summary>测试台：启动一个内存模拟 HMI + Modbus 从站，并连接一台 HmiDevice。</summary>
    internal sealed class TestRig : IDisposable
    {
        public RegisterMap Map;
        public SimulatedHmi Hmi;
        public ModbusTcpSlave Slave;
        public HmiDevice Device;

        public int Port { get { return Slave.Port; } }

        public static TestRig Create(int initialCount = 3, Action<RegisterMap> tuneMap = null, Action<SimulatedHmi> tuneHmi = null)
        {
            AppOptions options = ConfigStore.CreatePlaceholderOptions();
            RegisterMap map = options.RegisterMap;
            map.SettleDelayMs = 10;
            map.ResultPollIntervalMs = 20;
            map.ResultTimeoutMs = 600;
            map.RequestTimeoutMs = 1000;
            if (tuneMap != null) tuneMap(map);
            map.Validate();

            var hmi = new SimulatedHmi(map, SampleData.Create(initialCount));
            if (tuneHmi != null) tuneHmi(hmi);

            var slave = new ModbusTcpSlave(hmi, 1);
            slave.Start(0);

            var config = new DeviceConfig
            {
                Id = "test-hmi",
                Name = "测试HMI",
                Host = "127.0.0.1",
                Port = slave.Port,
                UnitId = 1,
                Enabled = true,
                PollIntervalMs = 150
            };
            var device = new HmiDevice(config, map);
            var rig = new TestRig { Map = map, Hmi = hmi, Slave = slave, Device = device };

            device.Start();
            rig.WaitUntil(() => device.State == HmiConnectState.Online && device.LastSyncTime != null, 5000, "设备初始同步");
            return rig;
        }

        public void WaitUntil(Func<bool> condition, int timeoutMs, string what)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (condition()) return;
                Thread.Sleep(25);
            }
            throw new Exception("等待超时：" + what + "（设备状态 " + Device.State + "，错误 " + Device.LastError + "）");
        }

        public void Dispose()
        {
            try { Device.Dispose(); } catch { }
            try { Slave.Dispose(); } catch { }
        }
    }
}
