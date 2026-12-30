using System.Linq;
using System.Windows;
using HmiManager.App.ViewModels;

namespace HmiManager.App.Views
{
    public partial class PushWindow : Window
    {
        private readonly PushDialogOptions _options;

        public PushWindow(PushDialogOptions options)
        {
            InitializeComponent();
            _options = options;
            DataContext = options;
        }

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            if (!_options.Devices.Any(d => d.IsSelected))
            {
                MessageBox.Show(this, "请至少勾选一台触摸屏。", "批量下发", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
