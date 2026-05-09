using MyFileAssistant.Models;
using System.IO;
using Newtonsoft.Json;
using System;
using System.Reflection;
using System.Net;
using System.Net.Sockets;

namespace MyFileAssistant.Services
{
    public class ConfigService
    {
        public const string PrivateIPv4Token = "private";
        private readonly string _configPath;
        private readonly string _configFileName = "config.json";
        private AppConfig _cachedConfig;

        public ConfigService()
        {
            // 使用程序运行目录作为配置文件目录
            string exePath = Assembly.GetExecutingAssembly().Location;
            string exeDirectory = Path.GetDirectoryName(exePath);
            
            _configPath = Path.Combine(exeDirectory, _configFileName);
            
            Console.WriteLine(string.Format("[Config] 配置文件路径: {0}", _configPath));
        }

        public AppConfig GetConfig()
        {
            if (_cachedConfig != null)
                return _cachedConfig;

            if (!File.Exists(_configPath))
            {
                Console.WriteLine("[Config] 配置文件不存在，创建默认配置");
                _cachedConfig = CreateDefaultConfig();
                SaveConfig(_cachedConfig);
                return _cachedConfig;
            }

            try
            {
                string json = File.ReadAllText(_configPath);
                Console.WriteLine(string.Format("[Config] 已加载配置文件: {0}", _configPath));
                _cachedConfig = JsonConvert.DeserializeObject<AppConfig>(json) ?? CreateDefaultConfig();
                return _cachedConfig;
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Config] 加载配置文件失败: {0}", ex.Message));
                _cachedConfig = CreateDefaultConfig();
                SaveConfig(_cachedConfig);
                return _cachedConfig;
            }
        }

        public void SaveConfig(AppConfig config)
        {
            _cachedConfig = config;
            try
            {
                string json = JsonConvert.SerializeObject(config, Formatting.Indented);
                File.WriteAllText(_configPath, json);
                Console.WriteLine(string.Format("[Config] 配置文件已保存: {0}", _configPath));
            }
            catch (Exception ex)
            {
                Console.WriteLine(string.Format("[Config] 保存配置文件失败: {0}", ex.Message));
            }
        }

        private AppConfig CreateDefaultConfig()
        {
            // 默认保存路径也改为程序运行目录
            string exePath = Assembly.GetExecutingAssembly().Location;
            string exeDirectory = Path.GetDirectoryName(exePath);
            string defaultSavePath = Path.Combine(exeDirectory, "ReceivedFiles");

            if (!Directory.Exists(defaultSavePath))
            {
                Directory.CreateDirectory(defaultSavePath);
                Console.WriteLine(string.Format("[Config] 创建默认接收目录: {0}", defaultSavePath));
            }

            return new AppConfig
            {
                AllowedIPs = new System.Collections.Generic.List<string>(),
                ListenPort = 10088,
                SavePath = defaultSavePath,
                AuthEnabled = false,
                AuthPasswordHash = string.Empty
            };
        }

        public string GetConfigFilePath()
        {
            return _configPath;
        }

        public bool IsIPAllowed(string ip)
        {
            var config = GetConfig();
            if (config.AllowedIPs == null || config.AllowedIPs.Count == 0)
                return true;

            if (config.AllowedIPs.Contains(ip))
                return true;

            if (config.AllowedIPs.Contains(PrivateIPv4Token) && IsPrivateIPv4(ip))
                return true;

            return false;
        }

        private bool IsPrivateIPv4(string ip)
        {
            IPAddress address;
            if (!IPAddress.TryParse(ip, out address) || address.AddressFamily != AddressFamily.InterNetwork)
                return false;

            byte[] bytes = address.GetAddressBytes();
            return bytes[0] == 10 ||
                (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168);
        }
    }
}
