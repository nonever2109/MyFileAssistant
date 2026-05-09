using MyFileAssistant.Models;
using MyFileAssistant.Services;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;

namespace MyFileAssistant.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly ConfigService _configService;
        private readonly NetworkService _networkService;
        private const string DefaultTargetAddress = "192.168.1.8:10088";
        private string _statusText = "就绪";
        private string _localIP = "";
        private string _targetIP = "";
        private bool _isServerRunning = false;
        private int _listenPort = 10088;

        public ObservableCollection<FileTransferInfo> TransferHistory { get; private set; }

        public string StatusText
        {
            get { return _statusText; }
            set { _statusText = value; OnPropertyChanged(); }
        }

        public string LocalIP
        {
            get { return _localIP; }
            set { _localIP = value; OnPropertyChanged(); }
        }

        public string TargetIP
        {
            get { return _targetIP; }
            set 
            { 
                _targetIP = value; 
                OnPropertyChanged();

                string targetIP;
                int targetPort;
                string errorMessage;
                if (TryParseTargetAddress(value, out targetIP, out targetPort, out errorMessage))
                {
                    SaveLastTargetIP(string.Format("{0}:{1}", targetIP, targetPort));
                }
                else if (!string.IsNullOrWhiteSpace(value))
                {
                    StatusText = errorMessage;
                }
            }
        }

        public bool IsServerRunning
        {
            get { return _isServerRunning; }
            set { _isServerRunning = value; OnPropertyChanged(); }
        }

        public int ListenPort
        {
            get { return _listenPort; }
            set { _listenPort = value; OnPropertyChanged(); }
        }

        public ConfigService ConfigService
        {
            get { return _configService; }
        }

        public NetworkService NetworkService
        {
            get { return _networkService; }
        }

        public MainViewModel()
        {
            TransferHistory = new ObservableCollection<FileTransferInfo>();
            _configService = new ConfigService();
            _networkService = new NetworkService(_configService);

            _networkService.ServerStarted += (s, e) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    IsServerRunning = true;
                    StatusText = string.Format("服务运行中 (端口: {0})", ListenPort);
                });
            };

            _networkService.ServerStopped += (s, e) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    IsServerRunning = false;
                    StatusText = "服务已停止";
                });
            };

            _networkService.FileReceiving += (s, e) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    StatusText = string.Format("正在接收: {0}", e.FileName);
                });
            };

            _networkService.FileReceived += (s, e) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    TransferHistory.Insert(0, e);
                    StatusText = string.Format("已接收: {0}", e.FileName);
                });
            };

            _networkService.ErrorOccurred += (s, e) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    StatusText = string.Format("错误: {0}", e);
                });
            };

            _networkService.PortInUse += (s, port) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    MessageBox.Show(
                        string.Format("端口 {0} 已被占用，且未找到可用端口，请在设置中修改端口号", port),
                        "端口占用",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                });
            };

            _networkService.TransferProgressChanged += (s, progress) =>
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (progress.IsSending)
                    {
                        StatusText = string.Format("正在发送: {0} {1:F1}%", progress.FileName, progress.Percentage);
                    }
                    else
                    {
                        StatusText = string.Format("正在接收: {0} {1:F1}%", progress.FileName, progress.Percentage);
                    }
                });
            };

            LocalIP = NetworkService.GetLocalIPAddress();
            
            // 获取配置并设置监听端口
            var config = _configService.GetConfig();
            ListenPort = config.ListenPort;
            
            // 加载上次的目标IP
            if (!string.IsNullOrEmpty(config.LastTargetIP))
            {
                TargetIP = config.LastTargetIP;
                Console.WriteLine(string.Format("[ViewModel] 加载上次的目标IP: {0}", TargetIP));
            }
            else
            {
                TargetIP = DefaultTargetAddress;
                Console.WriteLine(string.Format("[ViewModel] 使用默认目标地址: {0}", TargetIP));
            }
            
            // 启动服务
            bool started = _networkService.StartServer();
            ListenPort = _networkService.ListenPort;
            if (!started)
            {
                StatusText = string.Format("服务启动失败 (端口: {0} 被占用)", ListenPort);
            }
        }

        /// <summary>
        /// 保存上次使用的目标IP到配置文件
        /// </summary>
        private void SaveLastTargetIP(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip))
                return;

            try
            {
                var config = _configService.GetConfig();
                if (config.LastTargetIP != ip)
                {
                    config.LastTargetIP = ip;
                    _configService.SaveConfig(config);
                    Console.WriteLine(string.Format("[ViewModel] 保存目标IP到配置: {0}", ip));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[ViewModel] 保存目标IP失败: {0}", ex.Message));
            }
        }

        public async Task<bool> SendFileAsync(string filePath)
        {
            if (string.IsNullOrWhiteSpace(TargetIP))
            {
                MessageBox.Show("请输入目标IP地址", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            string targetIP;
            int targetPort;
            string errorMessage;
            if (!TryParseTargetAddress(TargetIP, out targetIP, out targetPort, out errorMessage))
            {
                MessageBox.Show(errorMessage, "目标地址格式错误", MessageBoxButton.OK, MessageBoxImage.Information);
                StatusText = errorMessage;
                return false;
            }

            Console.WriteLine(string.Format("[ViewModel] 目标地址: {0}:{1}", targetIP, targetPort));

            string fileName = Path.GetFileName(filePath);
            StatusText = string.Format("正在发送: {0} 0%", fileName);

            bool result = await _networkService.SendFileAsync(filePath, targetIP, targetPort);

            if (result)
            {
                StatusText = string.Format("发送完成: {0} 100%", fileName);
                TransferHistory.Insert(0, new FileTransferInfo
                {
                    FileName = fileName,
                    FileSize = new FileInfo(filePath).Length,
                    SourceIP = "本机",
                    TransferTime = DateTime.Now,
                    Status = TransferStatus.Completed,
                    Direction = TransferDirection.Send,
                    FilePath = filePath,
                    IsFolder = false,
                    ItemCount = 1
                });
            }
            else
            {
                StatusText = string.Format("发送失败: {0}", fileName);
                TransferHistory.Insert(0, new FileTransferInfo
                {
                    FileName = fileName,
                    FileSize = new FileInfo(filePath).Length,
                    SourceIP = "本机",
                    TransferTime = DateTime.Now,
                    Status = TransferStatus.Failed,
                    ErrorMessage = "无法连接到目标主机",
                    Direction = TransferDirection.Send,
                    FilePath = filePath,
                    IsFolder = false,
                    ItemCount = 1
                });
            }

            return result;
        }

        public async Task<bool> SendFolderAsync(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(TargetIP))
            {
                MessageBox.Show("请输入目标IP地址", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            string targetIP;
            int targetPort;
            string errorMessage;
            if (!TryParseTargetAddress(TargetIP, out targetIP, out targetPort, out errorMessage))
            {
                MessageBox.Show(errorMessage, "目标地址格式错误", MessageBoxButton.OK, MessageBoxImage.Information);
                StatusText = errorMessage;
                return false;
            }

            Console.WriteLine(string.Format("[ViewModel] 目标地址: {0}:{1}", targetIP, targetPort));

            string folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            int fileCount = Directory.Exists(folderPath) ? Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories).Length : 0;
            long totalSize = 0;
            if (Directory.Exists(folderPath))
            {
                foreach (string file in Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories))
                {
                    totalSize += new FileInfo(file).Length;
                }
            }

            StatusText = string.Format("正在发送文件夹: {0} 0%", folderName);

            bool result = await _networkService.SendFolderAsync(folderPath, targetIP, targetPort);

            if (result)
            {
                StatusText = string.Format("发送完成: {0} 100%", folderName);
                TransferHistory.Insert(0, new FileTransferInfo
                {
                    FileName = folderName,
                    FileSize = totalSize,
                    SourceIP = "本机",
                    TransferTime = DateTime.Now,
                    Status = TransferStatus.Completed,
                    Direction = TransferDirection.Send,
                    FilePath = folderPath,
                    IsFolder = true,
                    ItemCount = fileCount
                });
            }
            else
            {
                StatusText = string.Format("发送失败: {0}", folderName);
                TransferHistory.Insert(0, new FileTransferInfo
                {
                    FileName = folderName,
                    FileSize = totalSize,
                    SourceIP = "本机",
                    TransferTime = DateTime.Now,
                    Status = TransferStatus.Failed,
                    ErrorMessage = "无法连接到目标主机",
                    Direction = TransferDirection.Send,
                    FilePath = folderPath,
                    IsFolder = true,
                    ItemCount = fileCount
                });
            }

            return result;
        }

        public void ToggleServer()
        {
            if (IsServerRunning)
            {
                _networkService.StopServer();
            }
            else
            {
                bool started = _networkService.StartServer();
                if (!started)
                {
                    StatusText = string.Format("服务启动失败 (端口: {0} 被占用)", ListenPort);
                }
            }
        }

        public void RefreshConfigAfterSaved(int oldListenPort)
        {
            var config = _configService.GetConfig();
            ListenPort = config.ListenPort;

            if (_networkService.IsRunning && oldListenPort != ListenPort)
            {
                _networkService.StopServer();
                bool started = _networkService.StartServer();
                StatusText = started
                    ? string.Format("配置已保存，服务运行中 (端口: {0})", ListenPort)
                    : string.Format("配置已保存，服务启动失败 (端口: {0} 被占用)", ListenPort);
            }
            else if (_networkService.IsRunning)
            {
                StatusText = string.Format("配置已保存，服务运行中 (端口: {0})", ListenPort);
            }
            else
            {
                StatusText = "配置已保存";
            }
        }

        private bool TryParseTargetAddress(string input, out string ip, out int port, out string errorMessage)
        {
            ip = "";
            port = 0;
            errorMessage = "";

            if (string.IsNullOrWhiteSpace(input))
            {
                errorMessage = "请输入目标地址，格式如 192.168.1.8:10088";
                return false;
            }

            string value = input.Trim();
            int colonIndex = value.IndexOf(':');
            if (colonIndex <= 0 || colonIndex != value.LastIndexOf(':') || colonIndex == value.Length - 1)
            {
                errorMessage = "目标地址格式错误，请输入 IPv4:端口，例如 192.168.1.8:10088";
                return false;
            }

            string ipPart = value.Substring(0, colonIndex).Trim();
            string portPart = value.Substring(colonIndex + 1).Trim();

            IPAddress parsedIP;
            if (!IPAddress.TryParse(ipPart, out parsedIP) || parsedIP.AddressFamily != AddressFamily.InterNetwork)
            {
                errorMessage = "目标 IP 格式错误，请输入 IPv4 地址，例如 192.168.1.8";
                return false;
            }

            int parsedPort;
            if (!int.TryParse(portPart, out parsedPort) || parsedPort < 1 || parsedPort > 65535)
            {
                errorMessage = "目标端口格式错误，请输入 1-65535 之间的端口号";
                return false;
            }

            ip = parsedIP.ToString();
            port = parsedPort;
            Console.WriteLine(string.Format("[ViewModel] 解析地址: 输入='{0}', IP='{1}', 端口={2}", input, ip, port));
            return true;
        }

        public void OpenConfigFile()
        {
            string configPath = _configService.GetConfigFilePath();
            Console.WriteLine(string.Format("[ViewModel] 打开配置文件: {0}", configPath));
            if (!File.Exists(configPath))
            {
                _configService.SaveConfig(_configService.GetConfig());
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = configPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[ViewModel] 打开配置文件失败: {0}", ex.Message));
                MessageBox.Show(string.Format("打开配置文件失败: {0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public void OpenSaveFolder()
        {
            var config = _configService.GetConfig();
            string savePath = config.SavePath;

            if (!Directory.Exists(savePath))
            {
                Directory.CreateDirectory(savePath);
            }

            Console.WriteLine(string.Format("[ViewModel] 打开保存文件夹: {0}", savePath));

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = savePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[ViewModel] 打开文件夹失败: {0}", ex.Message));
                MessageBox.Show(string.Format("打开文件夹失败: {0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
