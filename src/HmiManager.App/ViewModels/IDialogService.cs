using System.Collections.Generic;
using HmiManager.Core.Models;

namespace HmiManager.App.ViewModels
{
    /// <summary>弹窗抽象，MainViewModel 通过它和具体窗口解耦。</summary>
    public interface IDialogService
    {
        /// <summary>人员编辑弹窗（新增/修改）。返回 true 时 result 为校验并规范化后的字段。</summary>
        bool ShowPersonEditor(RegisterMap map, string title, IDictionary<string, string> initial, out Dictionary<string, string> result);

        /// <summary>设备配置弹窗。返回 null 表示取消。</summary>
        DeviceConfig ShowDeviceEditor(DeviceConfig existing, bool isNew);

        /// <summary>批量下发确认弹窗（勾选设备 + 是否删除多余人员）。</summary>
        bool ShowPushDialog(PushDialogOptions options);

        bool Confirm(string title, string message);

        void ShowMessage(string title, string message);
    }
}
