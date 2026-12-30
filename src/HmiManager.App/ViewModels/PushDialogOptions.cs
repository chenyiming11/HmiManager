using System.Collections.Generic;
using HmiManager.App.Infrastructure;

namespace HmiManager.App.ViewModels
{
    public sealed class PushDialogOption : ObservableObject
    {
        private bool _isSelected;

        public DeviceItemViewModel Device { get; set; }

        public string DeviceName
        {
            get { return Device == null ? string.Empty : Device.Name; }
        }

        public string Summary { get; set; }

        public bool IsSelected
        {
            get { return _isSelected; }
            set { SetProperty(ref _isSelected, value); }
        }
    }

    public sealed class PushDialogOptions : ObservableObject
    {
        private bool _deleteExtras;

        public List<PushDialogOption> Devices { get; set; } = new List<PushDialogOption>();

        public bool DeleteExtras
        {
            get { return _deleteExtras; }
            set { SetProperty(ref _deleteExtras, value); }
        }
    }
}
