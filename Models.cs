using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace NetworkSwitcherWidget
{
    public class GatewayEntry
    {
        public string Name { get; set; } = "";
        public string Ip { get; set; } = "";
    }

    public class GatewayConfig
    {
        public List<GatewayEntry> Gateways { get; set; } = new();
        public string Language { get; set; } = "en";
        public bool RunAtStartup { get; set; }
        public string LastSeenVersion { get; set; } = "";
        public QualityResult? Quality { get; set; }
    }

    public enum BottleneckKind
    {
        None,
        Download,
        Upload,
        Bufferbloat,
        Latency
    }

    /// <summary>Last connection quality test result (persisted in config).</summary>
    public class QualityResult
    {
        public int Score { get; set; }
        /// <summary>Excellent | Good | Fair | Poor</summary>
        public string Grade { get; set; } = "Fair";
        public BottleneckKind Bottleneck { get; set; }
        public double DownloadMbps { get; set; }
        public double UploadMbps { get; set; }
        public double PingMs { get; set; }
        public double LoadedPingMs { get; set; }
        public DateTime TestedAtUtc { get; set; }
    }

    public class NetworkDevice
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Type { get; set; } = "";
        public int Index { get; set; }
        public bool IsOnline { get; set; }
    }

    public sealed class NetworkSnapshot
    {
        public string DeviceName { get; set; } = "";
        public string DeviceType { get; set; } = "";
        public string LocalIp { get; set; } = "";
        public string LocalMask { get; set; } = "";
        public string Gateway { get; set; } = "";
        public string GatewayInUse { get; set; } = "";
        public double DownloadKbps { get; set; }
        public double UploadKbps { get; set; }
        public bool IsOnline { get; set; }
    }

    public static class ConfigStore
    {
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetworkSwitcherWidget");
        private static readonly string FilePath = Path.Combine(Dir, "config.json");

        public static GatewayConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    var cfg = JsonSerializer.Deserialize<GatewayConfig>(json);
                    if (cfg is not null) return cfg;
                }
            }
            catch { }

            return Default();
        }

        public static void Save(GatewayConfig config)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public static GatewayConfig Default()
        {
            // First run: no gateway lines configured; only "Automatic (DHCP)" is available.
            return new GatewayConfig
            {
                Gateways = new List<GatewayEntry>(),
                Language = "en"
            };
        }
    }
}