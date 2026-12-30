using System;

namespace HmiManager.Core.Models
{
    /// <summary>一条操作日志（界面日志面板显示用）。</summary>
    public sealed class OperationLogEntry
    {
        public DateTime Time { get; set; }

        public string DeviceId { get; set; }

        public string DeviceName { get; set; }

        /// <summary>动作，如 新增人员 / 修改人员 / 删除人员 / 手动刷新 / 轮询刷新 / 连接。</summary>
        public string Action { get; set; }

        public string Detail { get; set; }

        public bool Success { get; set; }

        public long ElapsedMs { get; set; }
    }
}
