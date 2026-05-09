using System.Collections.Generic;

namespace MyFileAssistant.Models
{
    public class AppConfig
    {
        public List<string> AllowedIPs { get; set; } = new List<string>();
        public int ListenPort { get; set; } = 10088;
        public string SavePath { get; set; }
        public string LastTargetIP { get; set; }
        public bool AuthEnabled { get; set; }
        public string AuthPasswordHash { get; set; }
    }
}
