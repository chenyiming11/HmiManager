using System.Windows;
using HmiManager.Core.Models;

namespace HmiManager.App.Views
{
    public partial class DeviceEditWindow : Window
    {
        private readonly DeviceConfig _source;

        public DeviceEditWindow(DeviceConfig existing, bool isNew)
        {
            InitializeComponent();
            _source = existing;
            Title = isNew ? "添加触摸屏" : "编辑触摸屏";
            NameBox.Text = existing.Name ?? string.Empty;
            HostBox.Text = existing.Host ?? string.Empty;
            PortBox.Text = existing.Port.ToString();
            UnitBox.Text = existing.UnitId.ToString();
            PollBox.Text = existing.PollIntervalMs.ToString();
            EnabledCheck.IsChecked = existing.Enabled;
        }

        public DeviceConfig Result { get; private set; }

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            string name = (NameBox.Text ?? string.Empty).Trim();
            string host = (HostBox.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                Warn("设备名称不能为空", NameBox);
                return;
            }
            if (host.Length == 0)
            {
                Warn("IP 地址/主机名不能为空", HostBox);
                return;
            }

            int port;
            if (!int.TryParse((PortBox.Text ?? string.Empty).Trim(), out port) || port < 1 || port > 65535)
            {
                Warn("端口应为 1~65535 的整数", PortBox);
                return;
            }
            int unit;
            if (!int.TryParse((UnitBox.Text ?? string.Empty).Trim(), out unit) || unit < 0 || unit > 247)
            {
                Warn("站号应为 0~247 的整数", UnitBox);
                return;
            }
            int poll;
            if (!int.TryParse((PollBox.Text ?? string.Empty).Trim(), out poll) || poll < 200)
            {
                Warn("轮询间隔应为不小于 200 ms 的整数", PollBox);
                return;
            }

            Result = new DeviceConfig
            {
                Id = _source.Id,
                Name = name,
                Host = host,
                Port = port,
                UnitId = (byte)unit,
                Enabled = EnabledCheck.IsChecked == true,
                PollIntervalMs = poll
            };
            DialogResult = true;
        }

        private void Warn(string message, System.Windows.Controls.TextBox focus)
        {
            MessageBox.Show(this, message, "输入有误", MessageBoxButton.OK, MessageBoxImage.Warning);
            focus.Focus();
            focus.SelectAll();
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
