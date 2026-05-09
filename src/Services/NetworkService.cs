using MyFileAssistant.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyFileAssistant.Services
{
    public class NetworkService
    {
        private TcpListener _listener;
        private readonly ConfigService _configService;
        private bool _isRunning;
        private CancellationTokenSource _cts;
        private const int ConnectTimeoutMilliseconds = 10000;
        private const int DefaultListenPort = 10088;

        public event EventHandler<FileTransferInfo> FileReceived;
        public event EventHandler<FileTransferInfo> FileReceiving;
        public event EventHandler<string> ErrorOccurred;
        public event EventHandler ServerStarted;
        public event EventHandler ServerStopped;
        public event EventHandler<int> PortInUse;
        public event EventHandler<TransferProgress> TransferProgressChanged;

        public bool IsRunning
        {
            get { return _isRunning; }
        }

        public int ListenPort { get; private set; }

        public NetworkService(ConfigService configService)
        {
            _configService = configService;
        }

        public bool CheckPortAvailable(int port)
        {
            try
            {
                // 检查端口是否被占用
                IPGlobalProperties ipProperties = IPGlobalProperties.GetIPGlobalProperties();
                IPEndPoint[] tcpEndPoints = ipProperties.GetActiveTcpListeners();

                foreach (IPEndPoint endPoint in tcpEndPoints)
                {
                    if (endPoint.Port == port)
                    {
                        Console.WriteLine(string.Format("[Network] 端口 {0} 已被占用", port));
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 检查端口失败: {0}", ex.Message));
                return false;
            }
        }

        public bool StartServer()
        {
            if (_isRunning) return true;

            var config = _configService.GetConfig();
            ListenPort = config.ListenPort;

            // 检查端口是否被占用
            if (!CheckPortAvailable(ListenPort))
            {
                int occupiedPort = ListenPort;
                int availablePort = FindAvailablePort(Math.Max(DefaultListenPort, ListenPort + 1));

                if (availablePort <= 0)
                {
                    PortInUse?.Invoke(this, occupiedPort);
                    string errorMsg = string.Format("端口 {0} 已被占用，且未找到可用端口", occupiedPort);
                    Console.WriteLine(string.Format("[Network] {0}", errorMsg));
                    ErrorOccurred?.Invoke(this, errorMsg);
                    return false;
                }

                config.ListenPort = availablePort;
                _configService.SaveConfig(config);
                ListenPort = availablePort;
                Console.WriteLine(string.Format("[Network] 端口 {0} 已被占用，自动切换到端口 {1}", occupiedPort, availablePort));
            }

            _cts = new CancellationTokenSource();

            try
            {
                _listener = new TcpListener(IPAddress.Any, ListenPort);
                _listener.Start();
                _isRunning = true;
                Console.WriteLine(string.Format("[Network] 服务已启动，监听端口: {0}", ListenPort));
                ServerStarted?.Invoke(this, EventArgs.Empty);

                _ = Task.Run(() => ListenForClients(_cts.Token));
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 启动服务失败: {0}", ex.Message));
                ErrorOccurred?.Invoke(this, string.Format("启动服务失败: {0}", ex.Message));
                return false;
            }
        }

        private int FindAvailablePort(int startPort)
        {
            int port = Math.Max(DefaultListenPort, startPort);
            while (port <= 65535)
            {
                if (CheckPortAvailable(port))
                    return port;

                port++;
            }

            return -1;
        }

        public void StopServer()
        {
            _isRunning = false;
            if (_cts != null)
                _cts.Cancel();
            if (_listener != null)
                _listener.Stop();
            Console.WriteLine("[Network] 服务已停止");
            ServerStopped?.Invoke(this, EventArgs.Empty);
        }

        private async Task ListenForClients(CancellationToken ct)
        {
            Console.WriteLine("[Network] 开始监听客户端连接...");
            while (_isRunning && !ct.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    Console.WriteLine(string.Format("[Network] 收到客户端连接: {0}", client.Client.RemoteEndPoint));
                    _ = Task.Run(() => HandleClient(client, ct), ct);
                }
                catch (OperationCanceledException)
                {
                    Console.WriteLine("[Network] 监听被取消");
                    break;
                }
                catch (Exception ex)
                {
                    if (_isRunning)
                    {
                        Console.WriteLine(string.Format("[Network] 接受连接失败: {0}", ex.Message));
                        ErrorOccurred?.Invoke(this, string.Format("接受连接失败: {0}", ex.Message));
                    }
                }
            }
        }

        private async Task HandleClient(TcpClient client, CancellationToken ct)
        {
            var endpoint = client.Client.RemoteEndPoint as IPEndPoint;
            string clientIP = endpoint != null ? endpoint.Address.ToString() : "Unknown";
            Console.WriteLine(string.Format("[Network] 处理客户端: {0}", clientIP));

            try
            {
                if (!_configService.IsIPAllowed(clientIP))
                {
                    string errorMsg = string.Format("拒绝来自 {0} 的连接（不在白名单中）", clientIP);
                    Console.WriteLine(string.Format("[Network] {0}", errorMsg));
                    ErrorOccurred?.Invoke(this, errorMsg);
                    client.Close();
                    return;
                }

                using (var stream = client.GetStream())
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                {
                    if (!HandleServerAuthentication(reader, writer, clientIP))
                    {
                        return;
                    }

                    // 读取文件元数据长度
                    int metaLength = reader.ReadInt32();
                    byte[] metaBytes = reader.ReadBytes(metaLength);
                    string metaJson = Encoding.UTF8.GetString(metaBytes);
                    var fileInfo = JsonConvert.DeserializeObject<FileMetadata>(metaJson);

                    if (fileInfo == null)
                    {
                        Console.WriteLine("[Network] 无法解析文件元数据");
                        ErrorOccurred?.Invoke(this, "无法解析文件元数据");
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(fileInfo.FileName))
                    {
                        Console.WriteLine("[Network] 文件元数据无效");
                        ErrorOccurred?.Invoke(this, "文件元数据无效，请检查两端通信密码设置是否一致");
                        return;
                    }

                    if (fileInfo.IsFolderTransfer)
                    {
                        await ReceiveFolderAsync(stream, fileInfo, clientIP, ct);
                    }
                    else
                    {
                        await ReceiveFileAsync(stream, fileInfo, clientIP, ct);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 处理连接失败: {0}", ex.Message));
                Console.WriteLine(string.Format("[Network] 异常详情: {0}", ex.ToString()));
                ErrorOccurred?.Invoke(this, string.Format("处理连接失败: {0}", ex.Message));
            }
            finally
            {
                client.Close();
                Console.WriteLine(string.Format("[Network] 客户端连接关闭: {0}", clientIP));
            }
        }

        public async Task<bool> SendFileAsync(string filePath, string targetIP, int port)
        {
            Console.WriteLine(string.Format("[Network] 开始发送文件: {0} 到 {1}:{2}", filePath, targetIP, port));

            if (!File.Exists(filePath))
            {
                Console.WriteLine(string.Format("[Network] 文件不存在: {0}", filePath));
                ErrorOccurred?.Invoke(this, "文件不存在");
                return false;
            }

            try
            {
                using (var client = new TcpClient())
                {
                    // 设置连接超时
                    Console.WriteLine(string.Format("[Network] 正在连接到 {0}:{1}...", targetIP, port));
                    Task connectTask = client.ConnectAsync(targetIP, port);
                    Task timeoutTask = Task.Delay(ConnectTimeoutMilliseconds);

                    if (await Task.WhenAny(connectTask, timeoutTask) != connectTask)
                    {
                        _ = connectTask.ContinueWith(t =>
                        {
                            var ignored = t.Exception;
                        }, TaskContinuationOptions.OnlyOnFaulted);

                        string timeoutMsg = string.Format("连接到 {0}:{1} 超时（{2}秒）", targetIP, port, ConnectTimeoutMilliseconds / 1000);
                        Console.WriteLine(string.Format("[Network] {0}", timeoutMsg));
                        ErrorOccurred?.Invoke(this, timeoutMsg);
                        return false;
                    }

                    await connectTask;

                    // 检查连接是否成功
                    if (!client.Connected)
                    {
                        string errorMsg = string.Format("无法连接到 {0}:{1}", targetIP, port);
                        Console.WriteLine(string.Format("[Network] {0}", errorMsg));
                        ErrorOccurred?.Invoke(this, errorMsg);
                        return false;
                    }

                    Console.WriteLine(string.Format("[Network] 已连接到 {0}:{1}", targetIP, port));

                    var fileInfo = new FileInfo(filePath);
                    var metadata = new FileMetadata
                    {
                        FileName = fileInfo.Name,
                        FileSize = fileInfo.Length
                    };

                    string metaJson = JsonConvert.SerializeObject(metadata);
                    byte[] metaBytes = Encoding.UTF8.GetBytes(metaJson);

                    using (var stream = client.GetStream())
                    using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                    {
                        if (!HandleClientAuthentication(stream, writer))
                            return false;

                        // 发送元数据长度
                        writer.Write(metaBytes.Length);
                        // 发送元数据
                        writer.Write(metaBytes);
                        writer.Flush();

                        Console.WriteLine(string.Format("[Network] 已发送元数据: {0}, {1} 字节", fileInfo.Name, fileInfo.Length));

                        // 发送文件内容 - 使用64KB缓冲区提高大文件传输效率
                        long totalBytesSent = 0;
                        long fileSize = fileInfo.Length;
                        int bufferSize = 65536; // 64KB缓冲区
                        DateTime lastProgressTime = DateTime.Now;
                        string fileName = fileInfo.Name;
                        
                        // 触发初始进度事件
                        TransferProgressChanged?.Invoke(this, new TransferProgress(fileName, fileSize, 0, true));
                        
                        using (var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, true))
                        {
                            byte[] buffer = new byte[bufferSize];
                            int bytesRead;

                            while ((bytesRead = await fileStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                            {
                                await stream.WriteAsync(buffer, 0, bytesRead);
                                await stream.FlushAsync();
                                totalBytesSent += bytesRead;
                                
                                // 每500毫秒触发一次进度事件（更频繁更新UI）
                                if ((DateTime.Now - lastProgressTime).TotalMilliseconds >= 500)
                                {
                                    double progress = fileSize > 0 ? (double)totalBytesSent / fileSize * 100 : 0;
                                    Console.WriteLine(string.Format("[Network] 发送进度: {0:F1}% ({1:N0}/{2:N0} 字节)", progress, totalBytesSent, fileSize));
                                    TransferProgressChanged?.Invoke(this, new TransferProgress(fileName, fileSize, totalBytesSent, true));
                                    lastProgressTime = DateTime.Now;
                                }
                            }
                        }

                        // 触发完成进度事件
                        TransferProgressChanged?.Invoke(this, new TransferProgress(fileName, fileSize, totalBytesSent, true));
                        Console.WriteLine(string.Format("[Network] 文件发送完成: {0:N0} 字节", totalBytesSent));
                    }
                }
                Console.WriteLine("[Network] 文件发送成功");
                return true;
            }
            catch (SocketException ex)
            {
                string errorMsg = string.Format("无法连接到 {0}:{1}，请检查目标IP和端口是否正确", targetIP, port);
                Console.WriteLine(string.Format("[Network] Socket异常: {0}", ex.Message));
                Console.WriteLine(string.Format("[Network] {0}", errorMsg));
                ErrorOccurred?.Invoke(this, errorMsg);
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 发送文件失败: {0}", ex.Message));
                Console.WriteLine(string.Format("[Network] 异常详情: {0}", ex.ToString()));
                ErrorOccurred?.Invoke(this, string.Format("发送文件失败: {0}", ex.Message));
                return false;
            }
        }

        public async Task<bool> SendFolderAsync(string folderPath, string targetIP, int port)
        {
            Console.WriteLine(string.Format("[Network] 开始发送文件夹: {0} 到 {1}:{2}", folderPath, targetIP, port));

            if (!Directory.Exists(folderPath))
            {
                Console.WriteLine(string.Format("[Network] 文件夹不存在: {0}", folderPath));
                ErrorOccurred?.Invoke(this, "文件夹不存在");
                return false;
            }

            try
            {
                string rootPath = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string rootName = Path.GetFileName(rootPath);
                List<FileItemMetadata> files = Directory.GetFiles(rootPath, "*", SearchOption.AllDirectories)
                    .Select(path => new FileInfo(path))
                    .Select(info => new FileItemMetadata
                    {
                        RelativePath = GetRelativePath(rootPath, info.FullName),
                        FileSize = info.Length
                    })
                    .ToList();
                List<string> directories = Directory.GetDirectories(rootPath, "*", SearchOption.AllDirectories)
                    .Select(path => GetRelativePath(rootPath, path))
                    .ToList();
                long totalSize = files.Sum(file => file.FileSize);

                var metadata = new FileMetadata
                {
                    TransferType = "Folder",
                    FileName = rootName,
                    FileSize = totalSize,
                    Files = files,
                    Directories = directories
                };

                using (var client = await ConnectClientAsync(targetIP, port))
                using (var stream = client.GetStream())
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                {
                    if (!HandleClientAuthentication(stream, writer))
                        return false;

                    WriteMetadata(writer, metadata);
                    Console.WriteLine(string.Format("[Network] 已发送文件夹元数据: {0}, 文件数: {1}, 大小: {2} 字节", rootName, files.Count, totalSize));

                    long totalBytesSent = 0;
                    int bufferSize = 65536;
                    DateTime lastProgressTime = DateTime.Now;
                    TransferProgressChanged?.Invoke(this, new TransferProgress(rootName, totalSize, 0, true));

                    foreach (var file in files)
                    {
                        string sourcePath = Path.Combine(rootPath, file.RelativePath);
                        using (var fileStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, true))
                        {
                            byte[] buffer = new byte[bufferSize];
                            int bytesRead;

                            while ((bytesRead = await fileStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                            {
                                await stream.WriteAsync(buffer, 0, bytesRead);
                                await stream.FlushAsync();
                                totalBytesSent += bytesRead;

                                if ((DateTime.Now - lastProgressTime).TotalMilliseconds >= 500 || totalBytesSent == totalSize)
                                {
                                    double progress = totalSize > 0 ? (double)totalBytesSent / totalSize * 100 : 100;
                                    Console.WriteLine(string.Format("[Network] 发送文件夹进度: {0:F1}% ({1:N0}/{2:N0} 字节)", progress, totalBytesSent, totalSize));
                                    TransferProgressChanged?.Invoke(this, new TransferProgress(rootName, totalSize, totalBytesSent, true));
                                    lastProgressTime = DateTime.Now;
                                }
                            }
                        }
                    }

                    TransferProgressChanged?.Invoke(this, new TransferProgress(rootName, totalSize, totalBytesSent, true));
                    Console.WriteLine(string.Format("[Network] 文件夹发送完成: {0:N0} 字节", totalBytesSent));
                }

                Console.WriteLine("[Network] 文件夹发送成功");
                return true;
            }
            catch (SocketException ex)
            {
                string errorMsg = string.Format("无法连接到 {0}:{1}，请检查目标IP和端口是否正确", targetIP, port);
                Console.WriteLine(string.Format("[Network] Socket异常: {0}", ex.Message));
                Console.WriteLine(string.Format("[Network] {0}", errorMsg));
                ErrorOccurred?.Invoke(this, errorMsg);
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 发送文件夹失败: {0}", ex.Message));
                Console.WriteLine(string.Format("[Network] 异常详情: {0}", ex.ToString()));
                ErrorOccurred?.Invoke(this, string.Format("发送文件夹失败: {0}", ex.Message));
                return false;
            }
        }

        private async Task ReceiveFileAsync(NetworkStream stream, FileMetadata fileInfo, string clientIP, CancellationToken ct)
        {
            Console.WriteLine(string.Format("[Network] 接收文件: {0}, 大小: {1} 字节", fileInfo.FileName, fileInfo.FileSize));

            var transferInfo = CreateReceiveTransferInfo(fileInfo.FileName, fileInfo.FileSize, clientIP, false, 1);
            FileReceiving?.Invoke(this, transferInfo);
            TransferProgressChanged?.Invoke(this, new TransferProgress(fileInfo.FileName, fileInfo.FileSize, 0, false));

            string savePath = GetSavePath();
            Directory.CreateDirectory(savePath);
            string filePath = GetAvailableFilePath(savePath, fileInfo.FileName);
            transferInfo.FilePath = filePath;

            long totalBytesRead = await ReceiveBytesToFileAsync(stream, filePath, fileInfo.FileSize, fileInfo.FileName, fileInfo.FileSize, 0, ct);

            if (totalBytesRead == fileInfo.FileSize)
            {
                transferInfo.Status = TransferStatus.Completed;
                TransferProgressChanged?.Invoke(this, new TransferProgress(fileInfo.FileName, fileInfo.FileSize, totalBytesRead, false));
                Console.WriteLine(string.Format("[Network] 文件接收完成: {0} ({1:N0} 字节)", filePath, totalBytesRead));
                FileReceived?.Invoke(this, transferInfo);
            }
            else
            {
                transferInfo.Status = TransferStatus.Failed;
                transferInfo.ErrorMessage = "文件传输不完整";
                Console.WriteLine(string.Format("[Network] 文件传输不完整: {0:N0}/{1:N0} 字节", totalBytesRead, fileInfo.FileSize));
                FileReceived?.Invoke(this, transferInfo);
                TryDeleteFile(filePath);
            }
        }

        private async Task ReceiveFolderAsync(NetworkStream stream, FileMetadata metadata, string clientIP, CancellationToken ct)
        {
            List<FileItemMetadata> files = metadata.Files ?? new List<FileItemMetadata>();
            string folderName = SanitizeFileName(metadata.FileName);
            long totalSize = metadata.FileSize;

            Console.WriteLine(string.Format("[Network] 接收文件夹: {0}, 文件数: {1}, 大小: {2} 字节", folderName, files.Count, totalSize));

            var transferInfo = CreateReceiveTransferInfo(folderName, totalSize, clientIP, true, files.Count);
            FileReceiving?.Invoke(this, transferInfo);
            TransferProgressChanged?.Invoke(this, new TransferProgress(folderName, totalSize, 0, false));

            string savePath = GetSavePath();
            Directory.CreateDirectory(savePath);
            string folderPath = GetAvailableDirectoryPath(savePath, folderName);
            Directory.CreateDirectory(folderPath);
            transferInfo.FilePath = folderPath;

            try
            {
                foreach (string relativeDirectory in metadata.Directories ?? new List<string>())
                {
                    string directoryPath = GetSafeRelativePath(folderPath, relativeDirectory);
                    Directory.CreateDirectory(directoryPath);
                }

                long totalBytesRead = 0;
                foreach (var file in files)
                {
                    string relativePath = file.RelativePath ?? string.Empty;
                    string targetPath = GetSafeRelativePath(folderPath, relativePath);
                    string directory = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    long fileBytesRead = await ReceiveBytesToFileAsync(stream, targetPath, file.FileSize, folderName, totalSize, totalBytesRead, ct);
                    totalBytesRead += fileBytesRead;

                    if (fileBytesRead != file.FileSize)
                    {
                        Console.WriteLine(string.Format("[Network] 文件夹传输中的文件不完整: {0} ({1:N0}/{2:N0} 字节)", relativePath, fileBytesRead, file.FileSize));
                        break;
                    }
                }

                if (totalBytesRead == totalSize)
                {
                    transferInfo.Status = TransferStatus.Completed;
                    TransferProgressChanged?.Invoke(this, new TransferProgress(folderName, totalSize, totalBytesRead, false));
                    Console.WriteLine(string.Format("[Network] 文件夹接收完成: {0} ({1:N0} 字节)", folderPath, totalBytesRead));
                    FileReceived?.Invoke(this, transferInfo);
                }
                else
                {
                    transferInfo.Status = TransferStatus.Failed;
                    transferInfo.ErrorMessage = "文件夹传输不完整";
                    Console.WriteLine(string.Format("[Network] 文件夹传输不完整: {0:N0}/{1:N0} 字节", totalBytesRead, totalSize));
                    FileReceived?.Invoke(this, transferInfo);
                    TryDeleteDirectory(folderPath);
                }
            }
            catch
            {
                TryDeleteDirectory(folderPath);
                throw;
            }
        }

        private FileTransferInfo CreateReceiveTransferInfo(string name, long size, string clientIP, bool isFolder, int itemCount)
        {
            return new FileTransferInfo
            {
                FileName = name,
                FileSize = size,
                SourceIP = clientIP,
                TransferTime = DateTime.Now,
                Status = TransferStatus.Transferring,
                Direction = TransferDirection.Receive,
                IsFolder = isFolder,
                ItemCount = itemCount
            };
        }

        private async Task<long> ReceiveBytesToFileAsync(NetworkStream stream, string filePath, long fileSize, string progressName, long totalSize, long previousBytes, CancellationToken ct)
        {
            long totalBytesRead = 0;
            int bufferSize = 65536;
            byte[] buffer = new byte[bufferSize];
            DateTime lastProgressTime = DateTime.Now;
            DateTime lastProgressEventTime = DateTime.Now;

            using (var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, true))
            {
                while (totalBytesRead < fileSize)
                {
                    int bytesToRead = (int)Math.Min(buffer.Length, fileSize - totalBytesRead);
                    int bytesRead = await stream.ReadAsync(buffer, 0, bytesToRead, ct);

                    if (bytesRead == 0)
                    {
                        Console.WriteLine("[Network] 连接已关闭，数据未接收完整");
                        break;
                    }

                    await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                    totalBytesRead += bytesRead;
                    long totalTransferred = previousBytes + totalBytesRead;

                    if ((DateTime.Now - lastProgressEventTime).TotalMilliseconds >= 500 || totalTransferred == totalSize)
                    {
                        TransferProgressChanged?.Invoke(this, new TransferProgress(progressName, totalSize, totalTransferred, false));
                        lastProgressEventTime = DateTime.Now;
                    }

                    if ((DateTime.Now - lastProgressTime).TotalSeconds >= 2)
                    {
                        double progress = totalSize > 0 ? (double)totalTransferred / totalSize * 100 : 100;
                        Console.WriteLine(string.Format("[Network] 接收进度: {0:F1}% ({1:N0}/{2:N0} 字节)", progress, totalTransferred, totalSize));
                        lastProgressTime = DateTime.Now;
                    }
                }
            }

            return totalBytesRead;
        }

        private async Task<TcpClient> ConnectClientAsync(string targetIP, int port)
        {
            var client = new TcpClient();
            Console.WriteLine(string.Format("[Network] 正在连接到 {0}:{1}...", targetIP, port));
            Task connectTask = client.ConnectAsync(targetIP, port);
            Task timeoutTask = Task.Delay(ConnectTimeoutMilliseconds);

            if (await Task.WhenAny(connectTask, timeoutTask) != connectTask)
            {
                _ = connectTask.ContinueWith(t =>
                {
                    var ignored = t.Exception;
                }, TaskContinuationOptions.OnlyOnFaulted);

                client.Close();
                string timeoutMsg = string.Format("连接到 {0}:{1} 超时（{2}秒）", targetIP, port, ConnectTimeoutMilliseconds / 1000);
                Console.WriteLine(string.Format("[Network] {0}", timeoutMsg));
                ErrorOccurred?.Invoke(this, timeoutMsg);
                throw new TimeoutException(timeoutMsg);
            }

            await connectTask;
            if (!client.Connected)
            {
                client.Close();
                throw new SocketException();
            }

            Console.WriteLine(string.Format("[Network] 已连接到 {0}:{1}", targetIP, port));
            return client;
        }

        private void WriteMetadata(BinaryWriter writer, FileMetadata metadata)
        {
            string metaJson = JsonConvert.SerializeObject(metadata);
            byte[] metaBytes = Encoding.UTF8.GetBytes(metaJson);
            writer.Write(metaBytes.Length);
            writer.Write(metaBytes);
            writer.Flush();
        }

        private bool HandleServerAuthentication(BinaryReader reader, BinaryWriter writer, string clientIP)
        {
            var config = _configService.GetConfig();

            try
            {
                AuthRequest request = ReadJsonFrame<AuthRequest>(reader);
                if (request == null || request.Type != "AuthRequest" || string.IsNullOrWhiteSpace(request.ClientNonce))
                {
                    WriteJsonFrame(writer, new AuthResult { Type = "AuthResult", Success = false, ErrorMessage = "认证请求无效" });
                    ErrorOccurred?.Invoke(this, string.Format("来自 {0} 的认证请求无效", clientIP));
                    return false;
                }

                if (!config.AuthEnabled)
                {
                    WriteJsonFrame(writer, new AuthResult
                    {
                        Type = "AuthResult",
                        Success = true
                    });
                    return true;
                }

                if (string.IsNullOrWhiteSpace(config.AuthPasswordHash))
                {
                    WriteJsonFrame(writer, new AuthResult
                    {
                        Type = "AuthResult",
                        Success = false,
                        ErrorMessage = "接收端已启用通信密码，但未设置密码"
                    });
                    ErrorOccurred?.Invoke(this, "已启用通信密码，但未设置密码");
                    return false;
                }

                string serverNonce = CreateNonce();
                WriteJsonFrame(writer, new AuthChallenge
                {
                    Type = "AuthChallenge",
                    ServerNonce = serverNonce
                });

                AuthResponse response = ReadJsonFrame<AuthResponse>(reader);
                string expectedHash = ComputeAuthHash(config.AuthPasswordHash, request.ClientNonce, serverNonce);
                bool success = response != null &&
                    response.Type == "AuthResponse" &&
                    FixedTimeEquals(expectedHash, response.Hash);

                WriteJsonFrame(writer, new AuthResult
                {
                    Type = "AuthResult",
                    Success = success,
                    ErrorMessage = success ? null : "通信密码不正确"
                });

                if (!success)
                {
                    ErrorOccurred?.Invoke(this, string.Format("来自 {0} 的通信密码认证失败", clientIP));
                    return false;
                }

                Console.WriteLine(string.Format("[Network] 来自 {0} 的通信密码认证成功", clientIP));
                return true;
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke(this, string.Format("通信密码认证失败: {0}", ex.Message));
                return false;
            }
        }

        private bool HandleClientAuthentication(NetworkStream stream, BinaryWriter writer)
        {
            var config = _configService.GetConfig();

            try
            {
                using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    string clientNonce = CreateNonce();
                    WriteJsonFrame(writer, new AuthRequest
                    {
                        Type = "AuthRequest",
                        ClientNonce = clientNonce,
                        AuthEnabled = config.AuthEnabled
                    });

                    AuthFrame firstResponse = ReadJsonFrame<AuthFrame>(reader);
                    if (firstResponse == null)
                    {
                        ErrorOccurred?.Invoke(this, "通信密码认证失败: 服务端响应无效");
                        return false;
                    }

                    if (firstResponse.Type == "AuthResult")
                    {
                        if (!firstResponse.Success)
                        {
                            ErrorOccurred?.Invoke(this, string.IsNullOrWhiteSpace(firstResponse.ErrorMessage) ? "通信密码认证失败" : firstResponse.ErrorMessage);
                            return false;
                        }

                        Console.WriteLine("[Network] 通信密码认证跳过或成功");
                        return true;
                    }

                    if (firstResponse.Type != "AuthChallenge" || string.IsNullOrWhiteSpace(firstResponse.ServerNonce))
                    {
                        ErrorOccurred?.Invoke(this, "通信密码认证失败: 服务端响应无效");
                        return false;
                    }

                    if (!config.AuthEnabled || string.IsNullOrWhiteSpace(config.AuthPasswordHash))
                    {
                        WriteJsonFrame(writer, new AuthResponse
                        {
                            Type = "AuthResponse",
                            Hash = string.Empty
                        });

                        AuthResult failedResult = ReadJsonFrame<AuthResult>(reader);
                        string message = failedResult != null && !string.IsNullOrWhiteSpace(failedResult.ErrorMessage)
                            ? failedResult.ErrorMessage
                            : "接收端已启用通信密码，请在设置中启用并配置相同密码";
                        ErrorOccurred?.Invoke(this, message);
                        return false;
                    }

                    string authHash = ComputeAuthHash(config.AuthPasswordHash, clientNonce, firstResponse.ServerNonce);
                    WriteJsonFrame(writer, new AuthResponse
                    {
                        Type = "AuthResponse",
                        Hash = authHash
                    });

                    AuthResult result = ReadJsonFrame<AuthResult>(reader);
                    if (result == null || result.Type != "AuthResult" || !result.Success)
                    {
                        string message = result != null && !string.IsNullOrWhiteSpace(result.ErrorMessage)
                            ? result.ErrorMessage
                            : "通信密码认证失败";
                        ErrorOccurred?.Invoke(this, message);
                        return false;
                    }

                    Console.WriteLine("[Network] 通信密码认证成功");
                    return true;
                }
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke(this, string.Format("通信密码认证失败: {0}", ex.Message));
                return false;
            }
        }

        private void WriteJsonFrame<T>(BinaryWriter writer, T value)
        {
            string json = JsonConvert.SerializeObject(value);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            writer.Write(bytes.Length);
            writer.Write(bytes);
            writer.Flush();
        }

        private T ReadJsonFrame<T>(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > 1024 * 1024)
                throw new InvalidOperationException("数据帧长度无效");

            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("数据帧接收不完整");

            string json = Encoding.UTF8.GetString(bytes);
            return JsonConvert.DeserializeObject<T>(json);
        }

        private string CreateNonce()
        {
            byte[] bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return Convert.ToBase64String(bytes);
        }

        private string ComputeAuthHash(string passwordHash, string clientNonce, string serverNonce)
        {
            byte[] key = Convert.FromBase64String(passwordHash);
            byte[] payload = Encoding.UTF8.GetBytes(clientNonce + "|" + serverNonce + "|MyFileAssistant.AuthHandshake.v1");

            using (var hmac = new HMACSHA256(key))
            {
                return Convert.ToBase64String(hmac.ComputeHash(payload));
            }
        }

        private bool FixedTimeEquals(string expected, string actual)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual))
                return false;

            byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
            byte[] actualBytes = Encoding.UTF8.GetBytes(actual);
            int diff = expectedBytes.Length ^ actualBytes.Length;
            int length = Math.Min(expectedBytes.Length, actualBytes.Length);

            for (int i = 0; i < length; i++)
                diff |= expectedBytes[i] ^ actualBytes[i];

            return diff == 0;
        }

        private string GetSavePath()
        {
            var config = _configService.GetConfig();
            return config.SavePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads", "MyFileAssistant");
        }

        private string GetAvailableFilePath(string directory, string fileName)
        {
            string safeFileName = SanitizeFileName(fileName);
            string filePath = Path.Combine(directory, safeFileName);
            int counter = 1;
            string originalFileName = Path.GetFileNameWithoutExtension(safeFileName);
            string extension = Path.GetExtension(safeFileName);

            while (File.Exists(filePath) || Directory.Exists(filePath))
            {
                filePath = Path.Combine(directory, string.Format("{0}({1}){2}", originalFileName, counter, extension));
                counter++;
            }

            return filePath;
        }

        private string GetAvailableDirectoryPath(string directory, string folderName)
        {
            string safeFolderName = SanitizeFileName(folderName);
            string folderPath = Path.Combine(directory, safeFolderName);
            int counter = 1;

            while (Directory.Exists(folderPath) || File.Exists(folderPath))
            {
                folderPath = Path.Combine(directory, string.Format("{0}({1})", safeFolderName, counter));
                counter++;
            }

            return folderPath;
        }

        private string GetSafeRelativePath(string rootPath, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidOperationException("非法的相对路径");

            string normalizedRelativePath = relativePath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            string[] parts = normalizedRelativePath.Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Any(part => part == "." || part == ".."))
                throw new InvalidOperationException("非法的相对路径");

            string combinedPath = rootPath;
            foreach (string part in parts)
            {
                combinedPath = Path.Combine(combinedPath, SanitizeFileName(part));
            }

            string fullRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(combinedPath);
            if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("非法的相对路径");

            return fullPath;
        }

        private string SanitizeFileName(string name)
        {
            string safeName = string.IsNullOrWhiteSpace(name) ? "未命名" : name;
            foreach (char invalidChar in Path.GetInvalidFileNameChars())
            {
                safeName = safeName.Replace(invalidChar, '_');
            }
            return safeName;
        }

        private string GetRelativePath(string rootPath, string path)
        {
            string root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? fullPath.Substring(root.Length)
                : Path.GetFileName(fullPath);
        }

        private void TryDeleteFile(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 删除不完整文件失败: {0}", ex.Message));
            }
        }

        private void TryDeleteDirectory(string directoryPath)
        {
            try
            {
                if (Directory.Exists(directoryPath))
                    Directory.Delete(directoryPath, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Network] 删除不完整文件夹失败: {0}", ex.Message));
            }
        }

        public static string GetLocalIPAddress()
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                    {
                        return ip.ToString();
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private class FileMetadata
        {
            public string FileName { get; set; } = string.Empty;
            public long FileSize { get; set; }
            public string TransferType { get; set; }
            public List<FileItemMetadata> Files { get; set; }
            public List<string> Directories { get; set; }

            public bool IsFolderTransfer
            {
                get { return string.Equals(TransferType, "Folder", StringComparison.OrdinalIgnoreCase); }
            }
        }

        private class FileItemMetadata
        {
            public string RelativePath { get; set; }
            public long FileSize { get; set; }
        }

        private class AuthRequest
        {
            public string Type { get; set; }
            public string ClientNonce { get; set; }
            public bool AuthEnabled { get; set; }
        }

        private class AuthFrame
        {
            public string Type { get; set; }
            public string ServerNonce { get; set; }
            public bool Success { get; set; }
            public string ErrorMessage { get; set; }
        }

        private class AuthChallenge
        {
            public string Type { get; set; }
            public string ServerNonce { get; set; }
        }

        private class AuthResponse
        {
            public string Type { get; set; }
            public string Hash { get; set; }
        }

        private class AuthResult
        {
            public string Type { get; set; }
            public bool Success { get; set; }
            public string ErrorMessage { get; set; }
        }
    }
}
