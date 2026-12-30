using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using HmiManager.App.Infrastructure;
using HmiManager.App.ViewModels;
using HmiManager.App.Views;
using HmiManager.Core.Configuration;
using HmiManager.Core.Models;

namespace HmiManager.App
{
    public partial class App : Application
    {
        private MainViewModel _viewModel;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
            AppOptions options;
            try
            {
                options = ConfigStore.LoadOptions(configPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("加载配置失败：" + ex.Message + "\n将使用内置默认配置（不会覆盖现有配置文件）。",
                    "HMI 人员管理", MessageBoxButton.OK, MessageBoxImage.Warning);
                options = ConfigStore.CreatePlaceholderOptions();
                options.RegisterMap.Validate();
            }

            _viewModel = new MainViewModel(options, configPath, new DialogService());
            var window = new MainWindow { DataContext = _viewModel };
            MainWindow = window;
            window.Show();
            _viewModel.Initialize();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_viewModel != null) _viewModel.Shutdown();
            base.OnExit(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("发生未处理异常：" + e.Exception.Message, "HMI 人员管理", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
