using System.Collections.Generic;

namespace HmiManager.Core.Models
{
    /// <summary>上位机整体配置（appsettings.json）。</summary>
    public sealed class AppOptions
    {
        /// <summary>主人员库文件路径（相对路径相对于程序目录）。</summary>
        public string MasterStorePath { get; set; } = "data/master.json";

        public List<DeviceConfig> Devices { get; set; } = new List<DeviceConfig>();

        public RegisterMap RegisterMap { get; set; } = new RegisterMap();
    }
}
