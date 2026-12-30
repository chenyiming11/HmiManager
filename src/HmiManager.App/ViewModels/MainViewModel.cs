using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using HmiManager.App.Infrastructure;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;
using HmiManager.Core.Services;
using HmiManager.Core.Session;

namespace HmiManager.App.ViewModels
{
    public sealed class MainViewModel : ObservableObject
    {
        private readonly AppOptions _options;
        private readonly string _configPath;
        private readonly IDialogService _dialogs;
        private readonly Dispatcher _dispatcher;
        private readonly MasterPersonnelStore _masterStore;
        private readonly string _masterPath;

        private List<PersonnelRowViewModel> _allDeviceRows = new List<PersonnelRowViewModel>();
        private DeviceItemViewModel _selectedDevice;
        private PersonnelRowViewModel _selectedDeviceRow;
        private PersonnelRowViewModel _selectedMasterRow;
        private string _searchText = string.Empty;
        private string _statusMessage = string.Empty;
        private bool _shutdown;

        public MainViewModel(AppOptions options, string configPath, IDialogService dialogs)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (dialogs == null) throw new ArgumentNullException("dialogs");
            _options = options;
            _configPath = configPath;
            _dialogs = dialogs;
            _dispatcher = Dispatcher.CurrentDispatcher;

            string master = options.MasterStorePath ?? "data/master.json";
            _masterPath = Path.IsPathRooted(master) ? master : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, master);
            _masterStore = new MasterPersonnelStore(_masterPath);
            _masterStore.Changed += OnMasterChanged;

            RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => SelectedDevice != null, ReportError);
            AddPersonCommand = new AsyncRelayCommand(AddPersonAsync, () => SelectedDevice != null, ReportError);
            EditPersonCommand = new AsyncRelayCommand(EditPersonAsync, () => SelectedDevice != null && SelectedDeviceRow != null, ReportError);
            DeletePersonCommand = new AsyncRelayCommand(DeletePersonAsync, () => SelectedDevice != null && SelectedDeviceRow != null, ReportError);
            AddDeviceCommand = new RelayCommand(AddDevice);
            EditDeviceCommand = new RelayCommand(EditDevice, () => SelectedDevice != null);
            RemoveDeviceCommand = new RelayCommand(RemoveDevice, () => SelectedDevice != null);
            MasterAddCommand = new RelayCommand(MasterAdd);
            MasterEditCommand = new RelayCommand(MasterEdit, () => SelectedMasterRow != null);
            MasterDeleteCommand = new RelayCommand(MasterDelete, () => SelectedMasterRow != null);
            PushCommand = new AsyncRelayCommand(PushAsync, () => Devices.Count > 0, ReportError);
        }

        public RegisterMap Map { get { return _options.RegisterMap; } }

        public IList<string> FieldKeys
        {
            get { return _options.RegisterMap.Fields.Select(f => f.Key).ToList(); }
        }

        public string MasterFilePath { get { return _masterPath; } }

        public ObservableCollection<DeviceItemViewModel> Devices { get; } = new ObservableCollection<DeviceItemViewModel>();

        public ObservableCollection<PersonnelRowViewModel> DeviceRows { get; } = new ObservableCollection<PersonnelRowViewModel>();

        public ObservableCollection<PersonnelRowViewModel> MasterRows { get; } = new ObservableCollection<PersonnelRowViewModel>();

        public ObservableCollection<LogRowViewModel> Logs { get; } = new ObservableCollection<LogRowViewModel>();

        public ICommand RefreshCommand { get; private set; }
        public ICommand AddPersonCommand { get; private set; }
        public ICommand EditPersonCommand { get; private set; }
        public ICommand DeletePersonCommand { get; private set; }
        public ICommand AddDeviceCommand { get; private set; }
        public ICommand EditDeviceCommand { get; private set; }
        public ICommand RemoveDeviceCommand { get; private set; }
        public ICommand MasterAddCommand { get; private set; }
        public ICommand MasterEditCommand { get; private set; }
        public ICommand MasterDeleteCommand { get; private set; }
        public ICommand PushCommand { get; private set; }

        public DeviceItemViewModel SelectedDevice
        {
            get { return _selectedDevice; }
            set
            {
                if (!SetProperty(ref _selectedDevice, value)) return;
                RebuildDeviceRows();
                OnPropertyChanged("SelectedDeviceTitle");
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string SelectedDeviceTitle
        {
            get
            {
                if (SelectedDevice == null) return "（未选择设备）";
                return SelectedDevice.Name + " · " + SelectedDevice.StateText + " · " + SelectedDevice.CountText;
            }
        }

        public PersonnelRowViewModel SelectedDeviceRow
        {
            get { return _selectedDeviceRow; }
            set
            {
                if (SetProperty(ref _selectedDeviceRow, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public PersonnelRowViewModel SelectedMasterRow
        {
            get { return _selectedMasterRow; }
            set
            {
                if (SetProperty(ref _selectedMasterRow, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public string SearchText
        {
            get { return _searchText; }
            set
            {
                if (SetProperty(ref _searchText, value ?? string.Empty))
                    ApplyFilter();
            }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            set { SetProperty(ref _statusMessage, value ?? string.Empty); }
        }

        // ------------------------------------------------------------------ 初始化 / 关闭

        public void Initialize()
        {
            _masterStore.Load();
            RebuildMasterRows();
            foreach (DeviceConfig cfg in _options.Devices)
                AddDeviceRuntime(cfg);
            SelectedDevice = Devices.FirstOrDefault();
            StatusMessage = "寄存器地图：select=" + Map.SelectAddress +
                            "，count=" + Map.CountAddress +
                            "，command=" + Map.CommandAddress +
                            "，result=" + Map.ResultAddress +
                            "，参数区 " + Map.ParameterStartAddress + "~" + (Map.ParameterStartAddress + Map.ParameterRegisterCount - 1) +
                            "；主库文件 " + _masterPath;
        }

        public void Shutdown()
        {
            if (_shutdown) return;
            _shutdown = true;
            foreach (DeviceItemViewModel item in Devices.ToList())
            {
                try
                {
                    item.Device.Logged -= OnDeviceLogged;
                    item.Device.DataChanged -= OnDeviceDataChanged;
                    item.Detach();
                    item.Device.Dispose();
                }
                catch
                {
                    // 关闭阶段忽略清理异常
                }
            }
        }

        private DeviceItemViewModel AddDeviceRuntime(DeviceConfig cfg)
        {
            var device = new HmiDevice(cfg, Map);
            var item = new DeviceItemViewModel(device);
            item.PropertyChanged += OnDeviceItemPropertyChanged;
            device.Logged += OnDeviceLogged;
            device.DataChanged += OnDeviceDataChanged;
            Devices.Add(item);
            if (cfg.Enabled) device.Start();
            return item;
        }

        private void DetachAndDispose(DeviceItemViewModel item)
        {
            item.PropertyChanged -= OnDeviceItemPropertyChanged;
            item.Device.Logged -= OnDeviceLogged;
            item.Device.DataChanged -= OnDeviceDataChanged;
            item.Detach();
            Devices.Remove(item);
            try { item.Device.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------ 事件

        private void OnDeviceItemPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (ReferenceEquals(sender, SelectedDevice))
                OnPropertyChanged("SelectedDeviceTitle");
        }

        private void OnDeviceLogged(object sender, OperationLogEntry entry)
        {
            if (_dispatcher.CheckAccess()) AddLog(entry);
            else _dispatcher.BeginInvoke(new Action(() => AddLog(entry)));
        }

        private void OnDeviceDataChanged(object sender, EventArgs e)
        {
            Action action = () =>
            {
                if (SelectedDevice != null && ReferenceEquals(SelectedDevice.Device, sender))
                    RebuildDeviceRows();
            };
            if (_dispatcher.CheckAccess()) action();
            else _dispatcher.BeginInvoke(action);
        }

        private void OnMasterChanged(object sender, EventArgs e)
        {
            Action action = RebuildMasterRows;
            if (_dispatcher.CheckAccess()) action();
            else _dispatcher.BeginInvoke(action);
        }

        private void AddLog(OperationLogEntry entry)
        {
            Logs.Insert(0, LogRowViewModel.From(entry));
            while (Logs.Count > 300)
                Logs.RemoveAt(Logs.Count - 1);
        }

        private void AddLocalLog(string action, string detail, bool success)
        {
            AddLog(new OperationLogEntry
            {
                Time = DateTime.Now,
                DeviceId = string.Empty,
                DeviceName = "上位机",
                Action = action,
                Detail = detail,
                Success = success
            });
        }

        private void ReportError(Exception ex)
        {
            StatusMessage = "发生错误：" + ex.Message;
            AddLocalLog("界面操作", "发生错误：" + ex.Message, false);
        }

        // ------------------------------------------------------------------ 表格数据

        private void RebuildDeviceRows()
        {
            var rows = new List<PersonnelRowViewModel>();
            DeviceItemViewModel selected = SelectedDevice;
            IList<string> keys = FieldKeys;
            if (selected != null)
            {
                foreach (PersonnelRecord record in selected.Device.Cache)
                    rows.Add(new PersonnelRowViewModel(record, keys));
            }
            _allDeviceRows = rows;
            ApplyFilter();
            SelectedDeviceRow = null;
        }

        private void ApplyFilter()
        {
            string keyword = (_searchText ?? string.Empty).Trim();
            DeviceRows.Clear();
            foreach (PersonnelRowViewModel row in _allDeviceRows)
            {
                if (keyword.Length == 0 || row.Matches(keyword))
                    DeviceRows.Add(row);
            }
        }

        private void RebuildMasterRows()
        {
            MasterRows.Clear();
            IList<string> keys = FieldKeys;
            foreach (PersonnelRecord record in _masterStore.Records)
                MasterRows.Add(new PersonnelRowViewModel(record, keys));
            SelectedMasterRow = null;
        }

        // ------------------------------------------------------------------ 设备人员操作（逐台）

        private async Task RefreshAsync()
        {
            DeviceItemViewModel item = SelectedDevice;
            if (item == null) return;
            HmiOperationResult result = await item.Device.RefreshAsync();
            StatusMessage = item.Name + "：" + result.Message;
            if (!result.Success) _dialogs.ShowMessage("刷新失败", result.Message);
        }

        private async Task AddPersonAsync()
        {
            DeviceItemViewModel item = SelectedDevice;
            if (item == null) return;

            var initial = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (FieldDefinition f in Map.Fields)
                initial[f.Key] = f.DefaultValue ?? string.Empty;

            Dictionary<string, string> fields;
            if (!_dialogs.ShowPersonEditor(Map, "新增人员 · " + item.Name, initial, out fields)) return;

            HmiOperationResult result = await item.Device.AddAsync(fields);
            StatusMessage = item.Name + " 新增：" + result.Message;
            if (!result.Success) _dialogs.ShowMessage("新增失败", result.Message);
        }

        private async Task EditPersonAsync()
        {
            DeviceItemViewModel item = SelectedDevice;
            PersonnelRowViewModel row = SelectedDeviceRow;
            if (item == null || row == null) return;

            var initial = new Dictionary<string, string>(row.Record.Fields, StringComparer.Ordinal);
            Dictionary<string, string> fields;
            if (!_dialogs.ShowPersonEditor(Map, "修改人员（索引 " + row.Record.Index + "） · " + item.Name, initial, out fields)) return;

            HmiOperationResult result = await item.Device.UpdateAsync(row.Record, fields);
            StatusMessage = item.Name + " 修改：" + result.Message;
            if (!result.Success) _dialogs.ShowMessage("修改失败", result.Message);
        }

        private async Task DeletePersonAsync()
        {
            DeviceItemViewModel item = SelectedDevice;
            PersonnelRowViewModel row = SelectedDeviceRow;
            if (item == null || row == null) return;

            string message = "确定删除 " + item.Name + " 上索引 " + row.Record.Index + " 的记录吗？\n" + row.Record.Describe(Map) + "\n\n删除后该设备后续记录的索引会前移。";
            if (!_dialogs.Confirm("删除人员", message)) return;

            HmiOperationResult result = await item.Device.DeleteAsync(row.Record);
            StatusMessage = item.Name + " 删除：" + result.Message;
            if (!result.Success) _dialogs.ShowMessage("删除失败", result.Message);
        }

        // ------------------------------------------------------------------ 设备管理

        private void AddDevice()
        {
            DeviceConfig created = _dialogs.ShowDeviceEditor(new DeviceConfig
            {
                Id = NewDeviceId(),
                Name = "新触摸屏",
                Host = "192.168.1.12",
                Port = 502,
                UnitId = 1,
                Enabled = true,
                PollIntervalMs = 3000
            }, true);
            if (created == null) return;

            if (_options.Devices.Any(d => string.Equals(d.Id, created.Id, StringComparison.Ordinal)))
                created.Id = NewDeviceId();
            _options.Devices.Add(created);
            TrySaveConfig();
            DeviceItemViewModel item = AddDeviceRuntime(created);
            SelectedDevice = item;
            AddLocalLog("添加设备", created.Name + "（" + created.Host + ":" + created.Port + "）", true);
        }

        private void EditDevice()
        {
            DeviceItemViewModel old = SelectedDevice;
            if (old == null) return;

            DeviceConfig edited = _dialogs.ShowDeviceEditor(old.Device.Config.Clone(), false);
            if (edited == null) return;

            string oldId = old.Device.Config.Id;
            DetachAndDispose(old);
            int idx = _options.Devices.FindIndex(d => string.Equals(d.Id, oldId, StringComparison.Ordinal));
            if (idx >= 0) _options.Devices[idx] = edited;
            else _options.Devices.Add(edited);
            TrySaveConfig();

            DeviceItemViewModel item = AddDeviceRuntime(edited);
            SelectedDevice = item;
            AddLocalLog("编辑设备", edited.Name + "（" + edited.Host + ":" + edited.Port + "）", true);
        }

        private void RemoveDevice()
        {
            DeviceItemViewModel old = SelectedDevice;
            if (old == null) return;
            if (!_dialogs.Confirm("删除设备", "确定移除触摸屏“" + old.Name + "”吗？\n只删除上位机里的连接配置，不会影响触摸屏内部数据。")) return;

            string oldId = old.Device.Config.Id;
            DetachAndDispose(old);
            _options.Devices.RemoveAll(d => string.Equals(d.Id, oldId, StringComparison.Ordinal));
            TrySaveConfig();
            SelectedDevice = Devices.FirstOrDefault();
            AddLocalLog("删除设备", old.Name, true);
        }

        private void TrySaveConfig()
        {
            try
            {
                ConfigStore.SaveOptions(_configPath, _options);
            }
            catch (Exception ex)
            {
                StatusMessage = "保存配置失败：" + ex.Message;
                _dialogs.ShowMessage("保存配置失败", ex.Message);
            }
        }

        private static string NewDeviceId()
        {
            return "hmi-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        // ------------------------------------------------------------------ 主库操作

        private void MasterAdd()
        {
            var initial = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (FieldDefinition f in Map.Fields)
                initial[f.Key] = f.DefaultValue ?? string.Empty;

            Dictionary<string, string> fields;
            if (!_dialogs.ShowPersonEditor(Map, "主库新增人员", initial, out fields)) return;
            try
            {
                _masterStore.Add(Map, fields);
                StatusMessage = "已加入主库并保存";
            }
            catch (InvalidOperationException ex)
            {
                _dialogs.ShowMessage("主库新增失败", ex.Message);
            }
        }

        private void MasterEdit()
        {
            PersonnelRowViewModel row = SelectedMasterRow;
            if (row == null) return;
            var initial = new Dictionary<string, string>(row.Record.Fields, StringComparer.Ordinal);
            Dictionary<string, string> fields;
            if (!_dialogs.ShowPersonEditor(Map, "主库修改人员", initial, out fields)) return;
            try
            {
                _masterStore.Update(row.Record, Map, fields);
                StatusMessage = "主库已修改并保存";
            }
            catch (InvalidOperationException ex)
            {
                _dialogs.ShowMessage("主库修改失败", ex.Message);
            }
        }

        private void MasterDelete()
        {
            PersonnelRowViewModel row = SelectedMasterRow;
            if (row == null) return;
            if (!_dialogs.Confirm("主库删除", "确定从主库删除这条记录吗？\n" + row.Record.Describe(Map) + "\n\n只影响主库，不会自动改动各触摸屏上的人员。")) return;
            _masterStore.Remove(row.Record);
            StatusMessage = "已从主库删除并保存";
        }

        // ------------------------------------------------------------------ 批量下发

        private async Task PushAsync()
        {
            if (Devices.Count == 0) return;
            IReadOnlyList<PersonnelRecord> master = _masterStore.Records;
            if (master.Count == 0)
            {
                _dialogs.ShowMessage("批量下发", "主人员库为空，请先在“主人员库与批量下发”页添加人员。");
                return;
            }

            var options = new PushDialogOptions { DeleteExtras = false };
            foreach (DeviceItemViewModel item in Devices)
            {
                PushPlan plan = PersonnelSyncService.BuildPlan(Map, master, item.Device.Cache, true);
                options.Devices.Add(new PushDialogOption
                {
                    Device = item,
                    Summary = item.StateText + " · 设备当前 " + item.Device.Cache.Count + " 条 · " + plan.Summary,
                    IsSelected = item.Device.State == HmiConnectState.Online
                });
            }
            if (!_dialogs.ShowPushDialog(options)) return;

            List<DeviceItemViewModel> selected = options.Devices.Where(o => o.IsSelected).Select(o => o.Device).ToList();
            if (selected.Count == 0) return;

            StatusMessage = "正在下发到 " + selected.Count + " 台设备…";
            int ok = 0;
            var details = new List<string>();
            foreach (DeviceItemViewModel item in selected)
            {
                var sw = Stopwatch.StartNew();
                PushOutcome outcome = await PersonnelSyncService.PushAsync(item.Device, Map, master, options.DeleteExtras);
                if (outcome.Success) ok++;
                string line = item.Name + "：" + outcome.Message;
                if (outcome.Errors.Count > 0)
                    line += "（" + string.Join("；", outcome.Errors.Take(2)) + (outcome.Errors.Count > 2 ? "…" : string.Empty) + "）";
                details.Add(line);
                AddLog(new OperationLogEntry
                {
                    Time = DateTime.Now,
                    DeviceId = item.Device.Config.Id,
                    DeviceName = item.Name,
                    Action = "批量下发",
                    Detail = line,
                    Success = outcome.Success,
                    ElapsedMs = sw.ElapsedMilliseconds
                });
            }

            StatusMessage = "批量下发完成：" + ok + "/" + selected.Count + " 台成功";
            if (ok < selected.Count)
                _dialogs.ShowMessage("下发结果", string.Join("\n", details));
        }
    }
}
