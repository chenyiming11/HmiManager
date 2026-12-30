namespace HmiManager.Core.Models
{
    /// <summary>一台 HMI 触摸屏的连接配置。</summary>
    public sealed class DeviceConfig
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public string Host { get; set; }

        public int Port { get; set; } = 502;

        /// <summary>Modbus 从站号。</summary>
        public byte UnitId { get; set; } = 1;

        public bool Enabled { get; set; } = true;

        /// <summary>后台轮询 count 的间隔(ms)。</summary>
        public int PollIntervalMs { get; set; } = 3000;

        public DeviceConfig Clone()
        {
            return new DeviceConfig
            {
                Id = Id,
                Name = Name,
                Host = Host,
                Port = Port,
                UnitId = UnitId,
                Enabled = Enabled,
                PollIntervalMs = PollIntervalMs
            };
        }
    }
}
