using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using HmiManager.App.ViewModels;
using HmiManager.Core.Models;

namespace HmiManager.App.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 小分辨率屏幕（如 1024x768 工控机）下自动最大化，避免窗口超出屏幕
            if (ActualWidth > SystemParameters.WorkArea.Width || ActualHeight > SystemParameters.WorkArea.Height)
                WindowState = WindowState.Maximized;

            var vm = DataContext as MainViewModel;
            if (vm == null) return;
            BuildColumns(DeviceGrid, true, vm);
            BuildColumns(MasterGrid, false, vm);
        }

        /// <summary>按寄存器地图的字段顺序动态生成表格列（序号列 + 每个字段一列）。</summary>
        private static void BuildColumns(DataGrid grid, bool withIndex, MainViewModel vm)
        {
            grid.Columns.Clear();
            if (withIndex)
            {
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = "索引",
                    Binding = new Binding("IndexText"),
                    IsReadOnly = true,
                    Width = 56
                });
            }
            for (int i = 0; i < vm.Map.Fields.Count; i++)
            {
                FieldDefinition f = vm.Map.Fields[i];
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = f.DisplayName ?? f.Key,
                    Binding = new Binding("Cells[" + i + "]"),
                    IsReadOnly = true,
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star)
                });
            }
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            var vm = DataContext as MainViewModel;
            if (vm != null) vm.Shutdown();
        }
    }
}
