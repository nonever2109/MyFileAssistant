using MyFileAssistant.ViewModels;
using MyFileAssistant.Models;
using Microsoft.Win32;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace MyFileAssistant
{
    public partial class MainWindow : Window
    {
        private MainViewModel _viewModel;
        private bool _isFileDialogOpen;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new MainViewModel();
            DataContext = _viewModel;
        }

        private async void DropZone_Drop(object sender, DragEventArgs e)
        {
            Border border = sender as Border;
            if (border != null)
            {
                border.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
                border.Background = Brushes.White;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                await SendPathsAsync(paths);
            }
        }

        private async void DropZone_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) != null)
                return;

            if (_isFileDialogOpen)
            {
                e.Handled = true;
                return;
            }

            _isFileDialogOpen = true;
            e.Handled = true;

            try
            {
                OpenFileDialog dialog = new OpenFileDialog
                {
                    Title = "选择要发送的文件",
                    Multiselect = true,
                    CheckFileExists = true,
                    Filter = "所有文件 (*.*)|*.*"
                };

                if (dialog.ShowDialog(this) == true)
                {
                    await SendPathsAsync(dialog.FileNames);
                }
            }
            finally
            {
                _isFileDialogOpen = false;
            }
        }

        private async void SelectFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_isFileDialogOpen)
                return;

            _isFileDialogOpen = true;
            e.Handled = true;

            try
            {
                using (var dialog = new WinForms.FolderBrowserDialog())
                {
                    dialog.Description = "选择要发送的文件夹";
                    dialog.ShowNewFolderButton = false;

                    if (dialog.ShowDialog() == WinForms.DialogResult.OK)
                    {
                        await SendPathsAsync(new[] { dialog.SelectedPath });
                    }
                }
            }
            finally
            {
                _isFileDialogOpen = false;
            }
        }

        private async Task SendPathsAsync(string[] paths)
        {
            foreach (string path in paths)
            {
                if (System.IO.File.Exists(path))
                {
                    await _viewModel.SendFileAsync(path);
                }
                else if (System.IO.Directory.Exists(path))
                {
                    await _viewModel.SendFolderAsync(path);
                }
            }
        }

        private T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null)
            {
                T parent = child as T;
                if (parent != null)
                    return parent;

                child = child is Visual || child is Visual3D
                    ? VisualTreeHelper.GetParent(child)
                    : null;
            }

            return null;
        }

        private void DropZone_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;

                Border border = sender as Border;
                if (border != null)
                {
                    border.BorderBrush = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3));
                    border.Background = new SolidColorBrush(Color.FromRgb(0xE3, 0xF2, 0xFD));
                }
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void DropZone_DragLeave(object sender, DragEventArgs e)
        {
            Border border = sender as Border;
            if (border != null)
            {
                border.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
                border.Background = Brushes.White;
            }
        }

        private void OpenConfig_Click(object sender, RoutedEventArgs e)
        {
            int oldListenPort = _viewModel.ListenPort;
            var configWindow = new ConfigWindow(_viewModel.ConfigService)
            {
                Owner = this
            };

            if (configWindow.ShowDialog() == true)
            {
                _viewModel.RefreshConfigAfterSaved(oldListenPort);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.OpenSaveFolder();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleWindowState();
                return;
            }

            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
        {
            ToggleWindowState();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ToggleWindowState()
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void HistoryItem_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            FileTransferInfo item = element != null ? element.DataContext as FileTransferInfo : null;

            if (item == null ||
                item.Direction != TransferDirection.Receive ||
                item.Status != TransferStatus.Completed ||
                string.IsNullOrWhiteSpace(item.FilePath))
            {
                return;
            }

            if (!System.IO.File.Exists(item.FilePath) && !System.IO.Directory.Exists(item.FilePath))
            {
                MessageBox.Show("文件不存在，可能已被移动或删除", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = string.Format("/select,\"{0}\"", item.FilePath),
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("打开文件夹失败: {0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _viewModel.NetworkService.StopServer();
            base.OnClosing(e);
        }
    }
}
