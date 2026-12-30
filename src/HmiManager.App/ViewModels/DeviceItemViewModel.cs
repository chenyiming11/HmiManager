using System;
using System.Windows.Threading;
using HmiManager.App.Infrastructure;
using HmiManager.Core.Models;
using HmiManager.Core.Session;

namespace HmiManager.App.ViewModels
{
    /// <summary>设备列表中一台触摸屏的展示状态。</summary>
    public sealed class DeviceItemViewModel : ObservableObject
    {
        private readonly Dispatcher _dispatcher;

        public DeviceItemViewModel(HmiDevice device)
        {
            Device = device;
            _dispatcher = Dispatcher.CurrentDispatcher;
            device.StateChanged += OnDeviceChanged;
            device.DataChanged += OnDeviceChanged;
        }

        public HmiDevice Device { get; private set; }

        public string Name
        {
            get { return Device.Config.Name; }
        }

        public string Endpoint
        {
            get { return Device.Config.Host + ":" + Device.Config.Port + " · 站号 " + Device.Config.UnitId; }
        }

        public HmiConnectState State
        {
            get { return Device.State; }
        }

        public string StateText
        {
            get
            {
                switch (Device.State)
                {
                    case HmiConnectState.Online: return "在线";
                    case HmiConnectState.Syncing: return "同步中";
                    case HmiConnectState.Connecting: return "连接中";
                    default: return "离线";
                }
            }
        }

        public string CountText
        {
            get { return Device.PersonnelCount.HasValue ? Device.PersonnelCount.Value + " 人" : "—"; }
        }

        public string SyncText
        {
            get { return Device.LastSyncTime.HasValue ? "同步于 " + Device.LastSyncTime.Value.ToString("HH:mm:ss") : "尚未同步"; }
        }

        public string ErrorText
        {
            get { return Device.LastError ?? string.Empty; }
        }

        public void Detach()
        {
            Device.StateChanged -= OnDeviceChanged;
            Device.DataChanged -= OnDeviceChanged;
        }

        private void OnDeviceChanged(object sender, EventArgs e)
        {
            if (_dispatcher.CheckAccess()) RaiseAll();
            else _dispatcher.BeginInvoke(new Action(RaiseAll));
        }

        private void RaiseAll()
        {
            OnPropertyChanged("State");
            OnPropertyChanged("StateText");
            OnPropertyChanged("CountText");
            OnPropertyChanged("SyncText");
            OnPropertyChanged("ErrorText");
        }
    }
}
