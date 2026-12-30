using System.Collections.Generic;
using System.Windows;
using HmiManager.App.ViewModels;
using HmiManager.App.Views;
using HmiManager.Core.Models;

namespace HmiManager.App.Infrastructure
{
    public sealed class DialogService : IDialogService
    {
        public bool ShowPersonEditor(RegisterMap map, string title, IDictionary<string, string> initial, out Dictionary<string, string> result)
        {
            result = null;
            var window = new PersonEditWindow(map, title, initial);
            AttachOwner(window);
            if (window.ShowDialog() == true)
            {
                result = window.ResultFields;
                return true;
            }
            return false;
        }

        public DeviceConfig ShowDeviceEditor(DeviceConfig existing, bool isNew)
        {
            var window = new DeviceEditWindow(existing, isNew);
            AttachOwner(window);
            return window.ShowDialog() == true ? window.Result : null;
        }

        public bool ShowPushDialog(PushDialogOptions options)
        {
            var window = new PushWindow(options);
            AttachOwner(window);
            return window.ShowDialog() == true;
        }

        public bool Confirm(string title, string message)
        {
            Window owner = GetOwner();
            MessageBoxResult r = owner == null
                ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
                : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question);
            return r == MessageBoxResult.Yes;
        }

        public void ShowMessage(string title, string message)
        {
            Window owner = GetOwner();
            if (owner == null)
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static Window GetOwner()
        {
            Window main = Application.Current == null ? null : Application.Current.MainWindow;
            return main != null && main.IsLoaded ? main : null;
        }

        private static void AttachOwner(Window window)
        {
            Window owner = GetOwner();
            if (owner != null) window.Owner = owner;
            else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }
}
