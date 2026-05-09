using System;
using System.Threading;
using System.Windows;

namespace MyFileAssistant
{
    public partial class App : Application
    {
        private const string AppMutexName = @"Global\MyFileAssistant.SingleInstance";
        private Mutex _appMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            bool createdNew;
            _appMutex = new Mutex(true, AppMutexName, out createdNew);

            if (!createdNew)
            {
                MessageBox.Show("MyFileAssistant 已在运行中", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            base.OnStartup(e);

            MainWindow window = new MainWindow();
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_appMutex != null)
            {
                try
                {
                    _appMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }

                _appMutex.Dispose();
                _appMutex = null;
            }

            base.OnExit(e);
        }
    }
}
