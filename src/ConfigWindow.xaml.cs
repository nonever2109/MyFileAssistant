using MyFileAssistant.Models;
using MyFileAssistant.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace MyFileAssistant
{
    public partial class ConfigWindow : Window
    {
        private readonly ConfigService _configService;
        private readonly AppConfig _config;
        private readonly ObservableCollection<string> _allowedIPs;

        public ConfigWindow(ConfigService configService)
        {
            InitializeComponent();

            _configService = configService;
            AppConfig currentConfig = _configService.GetConfig();
            _config = new AppConfig
            {
                ListenPort = currentConfig.ListenPort,
                SavePath = currentConfig.SavePath,
                LastTargetIP = currentConfig.LastTargetIP,
                AuthEnabled = currentConfig.AuthEnabled,
                AuthPasswordHash = currentConfig.AuthPasswordHash,
                AllowedIPs = new System.Collections.Generic.List<string>(currentConfig.AllowedIPs ?? new System.Collections.Generic.List<string>())
            };

            _allowedIPs = new ObservableCollection<string>(_config.AllowedIPs);
            _allowedIPs.Remove(ConfigService.PrivateIPv4Token);
            AllowedIPsListBox.ItemsSource = _allowedIPs;
            ListenPortTextBox.Text = _config.ListenPort.ToString();
            SavePathTextBox.Text = _config.SavePath;
            AuthEnabledCheckBox.IsChecked = _config.AuthEnabled;
            AllowPrivateIPv4CheckBox.IsChecked = _config.AllowedIPs.Contains(ConfigService.PrivateIPv4Token);
            UpdateAllowedIPsEditorState();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
                DragMove();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void BrowseSavePath_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new WinForms.FolderBrowserDialog())
            {
                dialog.Description = "选择接收文件保存目录";
                dialog.ShowNewFolderButton = true;

                if (!string.IsNullOrWhiteSpace(SavePathTextBox.Text) && Directory.Exists(SavePathTextBox.Text))
                    dialog.SelectedPath = SavePathTextBox.Text;

                if (dialog.ShowDialog() == WinForms.DialogResult.OK)
                    SavePathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void AddIP_Click(object sender, RoutedEventArgs e)
        {
            string ip = NewIPTextBox.Text.Trim();
            IPAddress parsedIP;

            if (!IPAddress.TryParse(ip, out parsedIP))
            {
                MessageBox.Show("请输入有效的 IP 地址", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string normalizedIP = parsedIP.ToString();
            if (_allowedIPs.Contains(normalizedIP))
            {
                NewIPTextBox.Clear();
                return;
            }

            _allowedIPs.Add(normalizedIP);
            NewIPTextBox.Clear();
        }

        private void RemoveIP_Click(object sender, RoutedEventArgs e)
        {
            string selectedIP = AllowedIPsListBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(selectedIP))
                _allowedIPs.Remove(selectedIP);
        }

        private void AllowPrivateIPv4CheckBox_Changed(object sender, RoutedEventArgs e)
        {
            UpdateAllowedIPsEditorState();
        }

        private void UpdateAllowedIPsEditorState()
        {
            bool allowPrivateIPv4 = AllowPrivateIPv4CheckBox.IsChecked == true;
            AllowedIPsListBox.IsEnabled = !allowPrivateIPv4;
            NewIPTextBox.IsEnabled = !allowPrivateIPv4;
            AddIPButton.IsEnabled = !allowPrivateIPv4;
            RemoveIPButton.IsEnabled = !allowPrivateIPv4;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            int listenPort;
            if (!int.TryParse(ListenPortTextBox.Text.Trim(), out listenPort) || listenPort < 1 || listenPort > 65535)
            {
                MessageBox.Show("监听端口必须是 1 到 65535 之间的数字", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string savePath = SavePathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(savePath))
            {
                MessageBox.Show("请选择接收目录", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                if (!Directory.Exists(savePath))
                    Directory.CreateDirectory(savePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("接收目录不可用: {0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _config.ListenPort = listenPort;
            _config.SavePath = savePath;
            _config.AllowedIPs = new System.Collections.Generic.List<string>(_allowedIPs);
            if (AllowPrivateIPv4CheckBox.IsChecked == true && !_config.AllowedIPs.Contains(ConfigService.PrivateIPv4Token))
                _config.AllowedIPs.Add(ConfigService.PrivateIPv4Token);
            _config.AuthEnabled = AuthEnabledCheckBox.IsChecked == true;

            string password = AuthPasswordBox.Password;
            string confirmPassword = ConfirmAuthPasswordBox.Password;
            if (!string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(confirmPassword))
            {
                if (password != confirmPassword)
                {
                    MessageBox.Show("两次输入的通信密码不一致", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (password.Length < 4)
                {
                    MessageBox.Show("通信密码至少需要 4 个字符", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _config.AuthPasswordHash = ComputePasswordHash(password);
            }

            if (_config.AuthEnabled && string.IsNullOrWhiteSpace(_config.AuthPasswordHash))
            {
                MessageBox.Show("启用通信密码前，请先设置密码", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _configService.SaveConfig(_config);
            DialogResult = true;
            Close();
        }

        private string ComputePasswordHash(string password)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes("MyFileAssistant.Auth.v1|" + password);
                return Convert.ToBase64String(sha256.ComputeHash(bytes));
            }
        }
    }
}
