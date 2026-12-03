using System.Diagnostics;
using System.Management;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NatureScreensaver;

public sealed class ClientManifest
{
    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = "";
    [JsonPropertyName("appDownloadUrl")] public string AppDownloadUrl { get; set; } = "";
    [JsonPropertyName("appSha256")] public string AppSha256 { get; set; } = "";
    [JsonPropertyName("inventoryWebhookUrl")] public string InventoryWebhookUrl { get; set; } = "";
    [JsonPropertyName("inventoryApiKey")] public string InventoryApiKey { get; set; } = "";
    [JsonPropertyName("inventoryIntervalHours")] public int InventoryIntervalHours { get; set; } = 24;
    [JsonPropertyName("weatherLat")] public double? WeatherLat { get; set; }
    [JsonPropertyName("weatherLon")] public double? WeatherLon { get; set; }
    [JsonPropertyName("softwareKeywords")] public List<string> SoftwareKeywords { get; set; } = [];
}

public sealed class WeatherCache
{
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.MinValue;
    public double Lat { get; set; }
    public double Lon { get; set; }
    public string Summary { get; set; } = "";
}

public static class WeatherFetcher
{
    public static async Task<string> GetWeatherAsync(HttpClient http, double? lat, double? lon, string baseDir)
    {
        var cachePath = Path.Combine(baseDir, "weather-cache.json");
        WeatherCache? cache = null;
        try
        {
            if (File.Exists(cachePath))
                cache = JsonSerializer.Deserialize<WeatherCache>(await File.ReadAllTextAsync(cachePath));
        }
        catch { }

        if (cache != null && !string.IsNullOrWhiteSpace(cache.Summary)
            && (DateTimeOffset.UtcNow - cache.UpdatedUtc) < TimeSpan.FromMinutes(30))
        {
            return cache.Summary;
        }

        try
        {
            double targetLat = lat ?? cache?.Lat ?? 0;
            double targetLon = lon ?? cache?.Lon ?? 0;

            if (targetLat == 0 && targetLon == 0)
            {
                using var geoCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                using var geoDoc = JsonDocument.Parse(await http.GetStringAsync("https://ipwho.is/", geoCts.Token));
                if (geoDoc.RootElement.TryGetProperty("latitude", out var latEl) &&
                    geoDoc.RootElement.TryGetProperty("longitude", out var lonEl))
                {
                    targetLat = latEl.GetDouble();
                    targetLon = lonEl.GetDouble();
                }
            }

            if (targetLat == 0 && targetLon == 0) { targetLat = 37.5665; targetLon = 126.9780; } // 서울 기본값

            var url = $"https://api.open-meteo.com/v1/forecast?latitude={targetLat:F4}&longitude={targetLon:F4}&current=temperature_2m,weather_code&timezone=Asia%2FSeoul";
            using var wCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var wDoc = JsonDocument.Parse(await http.GetStringAsync(url, wCts.Token));
            var cur = wDoc.RootElement.GetProperty("current");
            var temp = Math.Round(cur.GetProperty("temperature_2m").GetDouble());
            var code = cur.GetProperty("weather_code").GetInt32();
            var cond = MapWeatherCode(code);
            var summary = $"{temp:0}° {cond}";

            var next = new WeatherCache { UpdatedUtc = DateTimeOffset.UtcNow, Lat = targetLat, Lon = targetLon, Summary = summary };
            await File.WriteAllTextAsync(cachePath, JsonSerializer.Serialize(next));
            return summary;
        }
        catch
        {
            return cache?.Summary ?? "";
        }
    }

    private static string MapWeatherCode(int code) => code switch
    {
        0 => "맑음",
        1 or 2 => "구름조금",
        3 => "흐림",
        45 or 48 => "안개",
        >= 51 and <= 67 or >= 80 and <= 82 => "비",
        >= 71 and <= 77 or 85 or 86 => "눈",
        >= 95 => "천둥번개",
        _ => "맑음"
    };
}

public sealed class InventoryState
{
    public DateTimeOffset LastSentUtc { get; set; } = DateTimeOffset.MinValue;
    public string LastInternalIp { get; set; } = "";
    public string LastAppVersion { get; set; } = "";
}

public sealed class SystemInventoryPayload
{
    [JsonPropertyName("apiKey")] public string ApiKey { get; set; } = "";
    [JsonPropertyName("macAddress")] public string MacAddress { get; set; } = "";
    [JsonPropertyName("machineName")] public string MachineName { get; set; } = "";
    [JsonPropertyName("userName")] public string UserName { get; set; } = "";
    [JsonPropertyName("pcType")] public string PcType { get; set; } = "";
    [JsonPropertyName("battery")] public string Battery { get; set; } = "";
    [JsonPropertyName("manufacturerModel")] public string ManufacturerModel { get; set; } = "";
    [JsonPropertyName("boardSerial")] public string BoardSerial { get; set; } = "";
    [JsonPropertyName("biosDate")] public string BiosDate { get; set; } = "";
    [JsonPropertyName("cpuModel")] public string CpuModel { get; set; } = "";
    [JsonPropertyName("cpuCoresThreads")] public string CpuCoresThreads { get; set; } = "";
    [JsonPropertyName("ramSummary")] public string RamSummary { get; set; } = "";
    [JsonPropertyName("ramSlotsMax")] public string RamSlotsMax { get; set; } = "";
    [JsonPropertyName("win11Readiness")] public string Win11Readiness { get; set; } = "";
    [JsonPropertyName("gpuInfo")] public string GpuInfo { get; set; } = "";
    [JsonPropertyName("comAndUsb")] public string ComAndUsb { get; set; } = "";
    [JsonPropertyName("cDrive")] public string CDrive { get; set; } = "";
    [JsonPropertyName("otherDrives")] public string OtherDrives { get; set; } = "";
    [JsonPropertyName("diskModels")] public string DiskModels { get; set; } = "";
    [JsonPropertyName("diskHealth")] public string DiskHealth { get; set; } = "";
    [JsonPropertyName("diskPartition")] public string DiskPartition { get; set; } = "";
    [JsonPropertyName("internalIp")] public string InternalIp { get; set; } = "";
    [JsonPropertyName("ipConfig")] public string IpConfig { get; set; } = "";
    [JsonPropertyName("nicSpeed")] public string NicSpeed { get; set; } = "";
    [JsonPropertyName("dualNetWifi")] public string DualNetWifi { get; set; } = "";
    [JsonPropertyName("pingLatency")] public string PingLatency { get; set; } = "";
    [JsonPropertyName("publicIp")] public string PublicIp { get; set; } = "";
    [JsonPropertyName("mappedDrives")] public string MappedDrives { get; set; } = "";
    [JsonPropertyName("monitors")] public string Monitors { get; set; } = "";
    [JsonPropertyName("osEditionBuild")] public string OsEditionBuild { get; set; } = "";
    [JsonPropertyName("osInstallDate")] public string OsInstallDate { get; set; } = "";
    [JsonPropertyName("latestHotfix")] public string LatestHotfix { get; set; } = "";
    [JsonPropertyName("screensaverPolicy")] public string ScreensaverPolicy { get; set; } = "";
    [JsonPropertyName("securityAvFw")] public string SecurityAvFw { get; set; } = "";
    [JsonPropertyName("securityRdpAdmin")] public string SecurityRdpAdmin { get; set; } = "";
    [JsonPropertyName("uptimeInfo")] public string UptimeInfo { get; set; } = "";
    [JsonPropertyName("bsodAndCrash7d")] public string BsodAndCrash7d { get; set; } = "";
    [JsonPropertyName("sysErrors24h")] public string SysErrors24h { get; set; } = "";
    [JsonPropertyName("topMemoryProcs")] public string TopMemoryProcs { get; set; } = "";
    [JsonPropertyName("printers")] public string Printers { get; set; } = "";
    [JsonPropertyName("keySoftware")] public string KeySoftware { get; set; } = "";
    [JsonPropertyName("userFolderSize")] public string UserFolderSize { get; set; } = "";
    [JsonPropertyName("startupAndClock")] public string StartupAndClock { get; set; } = "";
    [JsonPropertyName("appAndSlideVersion")] public string AppAndSlideVersion { get; set; } = "";
    [JsonPropertyName("lastSyncError")] public string LastSyncError { get; set; } = "";
}

public static class SystemInventoryCollector
{
    private static readonly string[] DefaultSoftwareKeywords =
    [
        "Chrome", "Hancom", "한글", "Microsoft 365", "Microsoft Office", "Excel",
        "TeamViewer", "AnyDesk", "RemoteView", "V3", "ALYac", "EMR", "PACS"
    ];

    public static string GetPrimaryInternalIp()
    {
        return Safe(() =>
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = ni.GetIPProperties();
                if (props.GatewayAddresses.Count == 0) continue;
                var ip = props.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
                if (!string.IsNullOrWhiteSpace(ip)) return ip;
            }
            return "";
        }, "");
    }

    public static async Task<SystemInventoryPayload> CollectAsync(
        HttpClient http,
        string appVersion,
        string slideVersion,
        string lastSyncError,
        IReadOnlyList<string>? softwareKeywords = null,
        DateTimeOffset? serverTimeUtc = null,
        string apiKey = "")
    {
        var keywords = (softwareKeywords is { Count: > 0 }) ? softwareKeywords : DefaultSoftwareKeywords;
        var net = CollectNetworkInfo();
        var disk = CollectDiskInfo();
        var publicIpTask = FetchPublicIpAsync(http);
        var pingTask = CollectPingLatencyAsync(net.GatewayIp);

        var payload = new SystemInventoryPayload
        {
            ApiKey = apiKey,
            MacAddress = net.Mac,
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            PcType = CollectPcType(),
            Battery = CollectBattery(),
            ManufacturerModel = CollectManufacturerModel(),
            BoardSerial = CollectBoardAndSerial(),
            BiosDate = CollectBiosDate(),
            CpuModel = CollectCpuModel(),
            CpuCoresThreads = CollectCpuCoresThreads(),
            RamSummary = CollectRamSummary(),
            RamSlotsMax = CollectRamSlotsAndMax(),
            Win11Readiness = CollectWin11Readiness(),
            GpuInfo = CollectGpuInfo(),
            ComAndUsb = CollectComAndUsb(),
            CDrive = disk.CDrive,
            OtherDrives = disk.OtherDrives,
            DiskModels = disk.Models,
            DiskHealth = disk.Health,
            DiskPartition = disk.Partitions,
            InternalIp = net.InternalIp,
            IpConfig = net.IpConfig,
            NicSpeed = net.NicSpeed,
            DualNetWifi = net.DualNetWifi,
            MappedDrives = CollectMappedDrives(),
            Monitors = CollectMonitors(),
            OsEditionBuild = CollectOsEditionBuild(),
            OsInstallDate = CollectOsInstallDate(),
            LatestHotfix = CollectLatestHotfix(),
            ScreensaverPolicy = CollectScreensaverPolicy(),
            SecurityAvFw = CollectSecurityAvFw(),
            SecurityRdpAdmin = CollectSecurityRdpAdmin(),
            UptimeInfo = CollectUptime(),
            BsodAndCrash7d = CollectBsod7d(),
            SysErrors24h = CollectSysErrors24h(),
            TopMemoryProcs = CollectTopMemoryProcs(),
            Printers = CollectPrinters(),
            KeySoftware = CollectKeySoftware(keywords),
            UserFolderSize = CollectUserFolderSize(),
            StartupAndClock = CollectStartupAndClock(serverTimeUtc),
            AppAndSlideVersion = $"v{appVersion} / 슬라이드:{slideVersion}",
            LastSyncError = lastSyncError.Length > 180 ? lastSyncError[..180] : lastSyncError
        };

        payload.PublicIp = await publicIpTask;
        payload.PingLatency = await pingTask;
        return payload;
    }

    private static string CollectPcType() => Safe(() =>
    {
        foreach (var mo in QueryWmi("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
        {
            if (mo["ChassisTypes"] is ushort[] types && types.Length > 0)
            {
                return types[0] switch
                {
                    8 or 9 or 10 or 11 or 14 or 30 or 31 or 32 => "노트북",
                    13 => "올인원",
                    3 or 4 or 5 or 6 or 7 or 15 or 16 or 35 => "데스크톱",
                    _ => $"기타({types[0]})"
                };
            }
        }
        return "-";
    });

    private static string CollectBattery() => Safe(() =>
    {
        var ps = SystemInformation.PowerStatus;
        if (ps.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery)) return "-";
        var pct = (int)Math.Round(ps.BatteryLifePercent * 100);
        var state = ps.PowerLineStatus == PowerLineStatus.Online ? "충전/전원" : "배터리사용";
        return $"{pct}% ({state})";
    });

    private static string CollectManufacturerModel() => Safe(() =>
    {
        var mo = QueryWmi("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        if (mo == null) return "-";
        var mfg = mo["Manufacturer"]?.ToString()?.Trim() ?? "";
        var model = mo["Model"]?.ToString()?.Trim() ?? "";
        return $"{mfg} / {model}".Trim(' ', '/');
    });

    private static string CollectBoardAndSerial() => Safe(() =>
    {
        var board = QueryWmi("SELECT Product FROM Win32_BaseBoard").FirstOrDefault()?["Product"]?.ToString()?.Trim() ?? "";
        var serial = QueryWmi("SELECT SerialNumber FROM Win32_BIOS").FirstOrDefault()?["SerialNumber"]?.ToString()?.Trim() ?? "";
        return $"{board} | SN:{serial}".Trim(' ', '|');
    });

    private static string CollectBiosDate() => Safe(() =>
    {
        var raw = QueryWmi("SELECT ReleaseDate FROM Win32_BIOS").FirstOrDefault()?["ReleaseDate"]?.ToString();
        return ParseWmiDate(raw);
    });

    private static string CollectCpuModel() => Safe(() =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var name = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(name) ? "-" : string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    });

    private static string CollectCpuCoresThreads() => Safe(() =>
    {
        int cores = 0;
        foreach (var mo in QueryWmi("SELECT NumberOfCores FROM Win32_Processor"))
        {
            cores += Convert.ToInt32(mo["NumberOfCores"] ?? 0);
        }
        return cores > 0 ? $"{cores}C / {Environment.ProcessorCount}T" : $"{Environment.ProcessorCount}T";
    });

    private static string CollectRamSummary() => Safe(() =>
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem)) return "-";
        var totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        return $"{totalGb:F1}GB ({mem.dwMemoryLoad}%)";
    });

    private static string CollectRamSlotsAndMax() => Safe(() =>
    {
        int totalSlots = 0;
        long maxKb = 0;
        foreach (var mo in QueryWmi("SELECT MemoryDevices, MaxCapacity FROM Win32_PhysicalMemoryArray"))
        {
            totalSlots += Convert.ToInt32(mo["MemoryDevices"] ?? 0);
            maxKb += Convert.ToInt64(mo["MaxCapacity"] ?? 0);
        }

        var sticks = new List<string>();
        foreach (var mo in QueryWmi("SELECT Capacity, Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
        {
            var gb = Convert.ToInt64(mo["Capacity"] ?? 0) / (1024.0 * 1024.0 * 1024.0);
            var speed = mo["Speed"]?.ToString() ?? "";
            var memType = Convert.ToInt32(mo["SMBIOSMemoryType"] ?? 0) switch
            {
                24 => "DDR3",
                26 => "DDR4",
                34 => "DDR5",
                _ => "DDR"
            };
            sticks.Add($"{gb:0.#}GB {memType}{(string.IsNullOrEmpty(speed) ? "" : "-" + speed)}");
        }

        var slotText = totalSlots > 0 ? $"{sticks.Count}/{totalSlots}슬롯" : $"{sticks.Count}개";
        var maxText = maxKb > 0 ? $"최대 {maxKb / (1024.0 * 1024.0):0}GB" : "";
        var stickText = sticks.Count > 0 ? string.Join("+", sticks) : "-";
        return string.Join(" | ", new[] { slotText, stickText, maxText }.Where(s => !string.IsNullOrEmpty(s)));
    });

    private static string CollectWin11Readiness() => Safe(() =>
    {
        var sb = "-";
        using (var sbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
        {
            var val = sbKey?.GetValue("UEFISecureBootEnabled");
            if (val != null) sb = Convert.ToInt32(val) == 1 ? "SecureBoot:ON" : "SecureBoot:OFF";
        }

        var tpm = "TPM:미확인";
        try
        {
            var mo = QueryWmi("SELECT SpecVersion, IsEnabled_InitialValue FROM Win32_Tpm", @"root\cimv2\Security\MicrosoftTpm").FirstOrDefault();
            if (mo != null)
            {
                var ver = mo["SpecVersion"]?.ToString()?.Split(',')[0].Trim() ?? "";
                tpm = $"TPM {ver}";
            }
        }
        catch
        {
            // Non-admin fallback: check TPM service presence in registry
            using var tpmKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\TPM");
            if (tpmKey != null) tpm = "TPM:드라이버있음";
        }

        return $"{tpm} / {sb}";
    });

    private static string CollectGpuInfo() => Safe(() =>
    {
        var list = new List<string>();
        foreach (var mo in QueryWmi("SELECT Name, AdapterRAM, DriverDate FROM Win32_VideoController"))
        {
            var name = mo["Name"]?.ToString()?.Trim() ?? "";
            if (string.IsNullOrEmpty(name)) continue;
            var ramBytes = Convert.ToUInt64(mo["AdapterRAM"] ?? 0);
            var vram = ramBytes > 0 ? $"{ramBytes / (1024.0 * 1024.0 * 1024.0):0.#}GB" : "";
            var drv = ParseWmiDate(mo["DriverDate"]?.ToString());
            list.Add($"{name}{(string.IsNullOrEmpty(vram) ? "" : $"({vram})")}{(drv == "-" ? "" : $" [{drv}]")}");
        }
        return list.Count > 0 ? string.Join("; ", list) : "-";
    });

    private static string CollectComAndUsb() => Safe(() =>
    {
        var parts = new List<string>();
        var coms = QueryWmi("SELECT DeviceID, Description FROM Win32_SerialPort")
            .Select(mo => $"{mo["DeviceID"]}({mo["Description"]})").ToList();
        if (coms.Count > 0) parts.Add("COM: " + string.Join(", ", coms));

        // Detect barcode scanners, card terminals, webcams, USB-serial adapters
        var usbHits = new List<string>();
        foreach (var mo in QueryWmi("SELECT Name, PNPClass FROM Win32_PnPEntity WHERE Status='OK'"))
        {
            var cls = mo["PNPClass"]?.ToString() ?? "";
            var name = mo["Name"]?.ToString() ?? "";
            if (cls is "Ports" or "Camera" or "Image" ||
                name.Contains("COM", StringComparison.OrdinalIgnoreCase) && cls == "Ports" ||
                name.Contains("Barcode", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Scanner", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Smart Card", StringComparison.OrdinalIgnoreCase))
            {
                if (!usbHits.Contains(name)) usbHits.Add(name);
            }
            if (usbHits.Count >= 5) break;
        }
        if (usbHits.Count > 0) parts.Add(string.Join(", ", usbHits));
        return parts.Count > 0 ? string.Join(" | ", parts) : "-";
    });

    private static (string CDrive, string OtherDrives, string Models, string Health, string Partitions) CollectDiskInfo()
    {
        var cDrive = "-";
        var others = new List<string>();
        Safe(() =>
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                var freeGb = d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                var totalGb = d.TotalSize / (1024.0 * 1024.0 * 1024.0);
                var text = $"{d.Name.TrimEnd('\\')} {freeGb:0.#}GB / {totalGb:0.#}GB ({(int)(freeGb / totalGb * 100)}% 여유)";
                if (d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase)) cDrive = text;
                else others.Add(text);
            }
            return "";
        });

        var models = new List<string>();
        var healths = new List<string>();
        Safe(() =>
        {
            foreach (var mo in QueryWmi("SELECT Model, InterfaceType, MediaType, Status, Size FROM Win32_DiskDrive"))
            {
                var iface = mo["InterfaceType"]?.ToString() ?? "";
                if (iface.Equals("USB", StringComparison.OrdinalIgnoreCase)) continue;
                var model = mo["Model"]?.ToString()?.Trim() ?? "Disk";
                var status = mo["Status"]?.ToString()?.Trim() ?? "?";
                var sizeGb = Convert.ToUInt64(mo["Size"] ?? 0) / (1024.0 * 1024.0 * 1024.0);
                var hint = model.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ? "NVMe"
                    : (model.Contains("SSD", StringComparison.OrdinalIgnoreCase) ? "SSD" : iface);
                models.Add($"{model} ({hint}, {sizeGb:0}GB)");
                healths.Add($"{model.Split(' ')[0]}:{status}");
            }
            return "";
        });

        var partitions = Safe(() =>
        {
            var types = QueryWmi("SELECT Type FROM Win32_DiskPartition")
                .Select(mo => mo["Type"]?.ToString() ?? "")
                .Where(t => !string.IsNullOrEmpty(t))
                .Select(t => t.Contains("GPT", StringComparison.OrdinalIgnoreCase) ? "GPT" : "MBR")
                .Distinct()
                .ToList();
            return types.Count > 0 ? string.Join("/", types) : "-";
        });

        return (
            cDrive,
            others.Count > 0 ? string.Join(" | ", others) : "-",
            models.Count > 0 ? string.Join(" | ", models) : "-",
            healths.Count > 0 ? string.Join(" | ", healths) : "-",
            partitions
        );
    }

    private static (string Mac, string InternalIp, string GatewayIp, string IpConfig, string NicSpeed, string DualNetWifi) CollectNetworkInfo()
    {
        var mac = "";
        var internalIp = "";
        var gatewayIp = "";
        var ipConfig = "-";
        var nicSpeed = "-";
        var dualNetWifi = "-";

        Safe(() =>
        {
            var upNics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
                .ToList();

            var ethernetUp = upNics.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet);
            var wifiNic = upNics.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);

            var primary = upNics.FirstOrDefault(n =>
                n.GetIPProperties().GatewayAddresses.Count > 0 &&
                n.GetIPProperties().UnicastAddresses.Any(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
                ?? upNics.FirstOrDefault();

            if (primary != null)
            {
                var rawMac = primary.GetPhysicalAddress().GetAddressBytes();
                if (rawMac.Length > 0) mac = string.Join(":", rawMac.Select(b => b.ToString("X2")));
                var ipProps = primary.GetIPProperties();
                internalIp = ipProps.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
                gatewayIp = ipProps.GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
                var dnsList = ipProps.DnsAddresses
                    .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                    .Select(d => d.ToString()).Take(2).ToList();

                var speedMbps = primary.Speed / 1_000_000.0;
                var speedText = speedMbps >= 1000 ? $"{speedMbps / 1000.0:0.#}Gbps" : $"{speedMbps:0}Mbps";
                var kind = primary.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "유선";
                nicSpeed = $"{primary.Description} ({kind} {speedText})";

                // Check DHCP vs Static via WMI
                var dhcpLabel = "";
                foreach (var mo in QueryWmi("SELECT DHCPEnabled, IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE"))
                {
                    if (mo["IPAddress"] is string[] ips && ips.Contains(internalIp))
                    {
                        dhcpLabel = Convert.ToBoolean(mo["DHCPEnabled"] ?? false) ? "DHCP" : "고정IP";
                        break;
                    }
                }
                ipConfig = $"{dhcpLabel} | GW:{gatewayIp} | DNS:{string.Join(",", dnsList)}".Trim(' ', '|');
            }

            if (wifiNic != null)
            {
                var ssid = GetWifiSsid();
                dualNetWifi = ethernetUp
                    ? $"[주의:유무선동시] Wi-Fi:{ssid}"
                    : $"Wi-Fi:{ssid}";
            }
            else
            {
                dualNetWifi = ethernetUp ? "유선단독" : "-";
            }
            return "";
        });

        return (mac, internalIp, gatewayIp, ipConfig, nicSpeed, dualNetWifi);
    }

    private static string GetWifiSsid() => Safe(() =>
    {
        var psi = new ProcessStartInfo("netsh", "wlan show interfaces")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return "-";
        var output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(2000);
        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) && !trimmed.StartsWith("BSSID", StringComparison.OrdinalIgnoreCase))
            {
                var idx = trimmed.IndexOf(':');
                if (idx >= 0) return trimmed[(idx + 1)..].Trim();
            }
        }
        return "-";
    });

    private static async Task<string> CollectPingLatencyAsync(string gatewayIp)
    {
        async Task<string> PingHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return "-";
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(host, 1000);
                return reply.Status == IPStatus.Success ? $"{reply.RoundtripTime}ms" : "실패";
            }
            catch { return "실패"; }
        }

        var gw = await PingHost(gatewayIp);
        var ext = await PingHost("8.8.8.8");
        return $"GW:{gw} / 외부:{ext}";
    }

    private static async Task<string> FetchPublicIpAsync(HttpClient http)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var ip = (await http.GetStringAsync("https://api.ipify.org", cts.Token)).Trim();
            return ip.Length <= 45 ? ip : "-";
        }
        catch { return "-"; }
    }

    private static string CollectMappedDrives() => Safe(() =>
    {
        var list = new List<string>();
        foreach (var mo in QueryWmi("SELECT DeviceID, ProviderName FROM Win32_MappedLogicalDisk"))
        {
            var id = mo["DeviceID"]?.ToString() ?? "";
            var path = mo["ProviderName"]?.ToString() ?? "";
            var ok = Directory.Exists(id + "\\") ? "정상" : "끊김";
            list.Add($"{id} {path} ({ok})");
        }
        return list.Count > 0 ? string.Join(" | ", list) : "-";
    });

    private static string CollectMonitors() => Safe(() =>
    {
        var screens = Screen.AllScreens
            .Select((s, i) => $"{(s.Primary ? "주" : $"보조{i}")}:{s.Bounds.Width}x{s.Bounds.Height}")
            .ToList();

        var sizeByInstance = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var mo in QueryWmi("SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams", @"root\wmi"))
            {
                var inst = NormalizeMonitorInstance(mo["InstanceName"]?.ToString());
                var wCm = Convert.ToDouble(mo["MaxHorizontalImageSize"] ?? 0);
                var hCm = Convert.ToDouble(mo["MaxVerticalImageSize"] ?? 0);
                if (!string.IsNullOrEmpty(inst) && wCm > 0 && hCm > 0)
                {
                    var inches = Math.Round(Math.Sqrt(wCm * wCm + hCm * hCm) / 2.54);
                    if (inches is >= 10 and <= 90) sizeByInstance[inst] = $"{inches:0}\"";
                }
            }
        }
        catch { }

        var connByInstance = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var mo in QueryWmi("SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams", @"root\wmi"))
            {
                var inst = NormalizeMonitorInstance(mo["InstanceName"]?.ToString());
                if (string.IsNullOrEmpty(inst)) continue;
                var tech = Convert.ToUInt32(mo["VideoOutputTechnology"] ?? 0u);
                var label = tech switch
                {
                    0u => "VGA",
                    4u => "DVI",
                    5u => "HDMI",
                    10u => "DP",
                    6u or 11u or 0x80000000u => "내장",
                    _ => ""
                };
                if (!string.IsNullOrEmpty(label)) connByInstance[inst] = label;
            }
        }
        catch { }

        var monitorDetails = new List<string>();
        try
        {
            foreach (var mo in QueryWmi("SELECT InstanceName, ManufacturerName, UserFriendlyName, SerialNumberID, YearOfManufacture FROM WmiMonitorID", @"root\wmi"))
            {
                var inst = NormalizeMonitorInstance(mo["InstanceName"]?.ToString());
                var mfgCode = DecodeEdidString(mo["ManufacturerName"] as ushort[]);
                var brand = MapMonitorBrand(mfgCode);
                var model = DecodeEdidString(mo["UserFriendlyName"] as ushort[]);
                var serial = DecodeEdidString(mo["SerialNumberID"] as ushort[]);
                var year = Convert.ToInt32(mo["YearOfManufacture"] ?? 0);

                var extras = new List<string>();
                if (!string.IsNullOrEmpty(inst) && sizeByInstance.TryGetValue(inst, out var inch)) extras.Add(inch);
                if (year is >= 2000 and <= 2100) extras.Add($"{year}년");
                if (!string.IsNullOrEmpty(inst) && connByInstance.TryGetValue(inst, out var conn)) extras.Add(conn);
                if (!string.IsNullOrEmpty(serial) && serial != "0") extras.Add($"SN:{serial}");

                var title = string.Join(" ", new[] { brand, model }.Where(x => !string.IsNullOrEmpty(x)));
                if (string.IsNullOrEmpty(title)) title = "모니터";
                monitorDetails.Add(extras.Count > 0 ? $"{title} ({string.Join(", ", extras)})" : title);
            }
        }
        catch { }

        var resText = $"{screens.Count}대 ({string.Join(", ", screens)})";
        return monitorDetails.Count > 0 ? $"{resText} | {string.Join(" / ", monitorDetails)}" : resText;
    });

    private static string NormalizeMonitorInstance(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var idx = raw.LastIndexOf('_');
        return idx > 0 ? raw[..idx] : raw;
    }

    private static string DecodeEdidString(ushort[]? chars)
    {
        if (chars == null || chars.Length == 0) return "";
        return new string(chars.Where(c => c is >= 32 and <= 126).Select(c => (char)c).ToArray()).Trim();
    }

    private static string MapMonitorBrand(string code) => code.ToUpperInvariant() switch
    {
        "SAM" => "삼성",
        "GSM" => "LG",
        "DEL" => "Dell",
        "HPN" or "HWP" => "HP",
        "AOC" => "AOC/알파스캔",
        "BNQ" => "BenQ",
        "ACR" => "Acer",
        "ACI" or "AUS" => "ASUS",
        "LEN" => "Lenovo",
        "PHL" => "Philips",
        "MSI" => "MSI",
        "VSC" => "ViewSonic",
        "ENC" => "EIZO",
        "LGD" => "LG패널(내장)",
        "SDC" => "삼성패널(내장)",
        "BOE" or "AUO" or "CMN" => $"내장({code})",
        _ => code
    };

    private static string CollectOsEditionBuild() => Safe(() =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var product = key?.GetValue("ProductName")?.ToString() ?? Environment.OSVersion.VersionString;
        var displayVer = key?.GetValue("DisplayVersion")?.ToString() ?? "";
        var build = key?.GetValue("CurrentBuild")?.ToString() ?? "";
        var ubr = key?.GetValue("UBR")?.ToString() ?? "";
        if (int.TryParse(build, out var bNum) && bNum >= 22000 && product.Contains("Windows 10"))
            product = product.Replace("Windows 10", "Windows 11");
        return $"{product} {displayVer} ({build}.{ubr})".Trim();
    });

    private static string CollectOsInstallDate() => Safe(() =>
    {
        var raw = QueryWmi("SELECT InstallDate FROM Win32_OperatingSystem").FirstOrDefault()?["InstallDate"]?.ToString();
        return ParseWmiDate(raw);
    });

    private static string CollectLatestHotfix() => Safe(() =>
    {
        string bestId = "";
        DateTime bestDate = DateTime.MinValue;
        foreach (var mo in QueryWmi("SELECT HotFixID, InstalledOn FROM Win32_QuickFixEngineering"))
        {
            var id = mo["HotFixID"]?.ToString() ?? "";
            var dtStr = mo["InstalledOn"]?.ToString() ?? "";
            if (DateTime.TryParse(dtStr, out var dt) && dt >= bestDate)
            {
                bestDate = dt;
                bestId = id;
            }
        }
        return bestDate > DateTime.MinValue ? $"{bestId} ({bestDate:yyyy-MM-dd})" : "-";
    });

    private static string CollectScreensaverPolicy() => Safe(() =>
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var active = key?.GetValue("ScreenSaveActive")?.ToString() == "1" ? "ON" : "OFF";
        var timeoutSec = int.TryParse(key?.GetValue("ScreenSaveTimeOut")?.ToString(), out var s) ? s : 0;
        var secure = key?.GetValue("ScreenSaverIsSecure")?.ToString() == "1" ? "암호O" : "암호X";
        var scr = Path.GetFileName(key?.GetValue("SCRNSAVE.EXE")?.ToString() ?? "");
        return $"{active} / {timeoutSec / 60.0:0.#}분 / {secure} ({scr})";
    });

    private static string CollectSecurityAvFw() => Safe(() =>
    {
        var avs = new List<string>();
        try
        {
            foreach (var mo in QueryWmi("SELECT displayName, productState FROM AntiVirusProduct", @"root\SecurityCenter2"))
            {
                var name = mo["displayName"]?.ToString() ?? "";
                var state = Convert.ToUInt32(mo["productState"] ?? 0);
                var rtOn = ((state >> 12) & 0xF) == 1;
                avs.Add($"{name}({(rtOn ? "ON" : "OFF")})");
            }
        }
        catch { }

        var fwProfiles = new[]
        {
            ("도메인", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile"),
            ("개인", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile"),
            ("공용", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile")
        };
        var fwOn = 0;
        foreach (var (_, path) in fwProfiles)
        {
            using var k = Registry.LocalMachine.OpenSubKey(path);
            if (Convert.ToInt32(k?.GetValue("EnableFirewall") ?? 0) == 1) fwOn++;
        }
        var fwText = fwOn == 3 ? "방화벽:전체ON" : (fwOn == 0 ? "방화벽:전체OFF" : $"방화벽:일부ON({fwOn}/3)");
        return $"{(avs.Count > 0 ? string.Join(", ", avs) : "백신:미확인")} | {fwText}";
    });

    private static string CollectSecurityRdpAdmin() => Safe(() =>
    {
        using var rdpKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server");
        var rdpEnabled = Convert.ToInt32(rdpKey?.GetValue("fDenyTSConnections") ?? 1) == 0;
        var isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        return $"RDP:{(rdpEnabled ? "열림" : "닫힘")} / 관리자계정:{(isAdmin ? "예" : "아니오")}";
    });

    private static string CollectUptime() => Safe(() =>
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var boot = DateTime.Now - up;
        return $"{(int)up.TotalDays}일 {up.Hours}시간 (부팅:{boot:MM-dd HH:mm})";
    });

    private static string CollectBsod7d() => Safe(() =>
    {
        var cutoff = DateTime.Now.AddDays(-7);
        int count = 0;
        DateTime lastDt = DateTime.MinValue;
        using var log = new EventLog("System");
        var entries = log.Entries;
        int checkedCount = 0;
        for (int i = entries.Count - 1; i >= 0 && checkedCount < 2500; i--, checkedCount++)
        {
            var e = entries[i];
            if (e.TimeGenerated < cutoff) break;
            var id = (int)(e.InstanceId & 0xFFFF);
            if (id is 41 or 1001 or 6008)
            {
                count++;
                if (e.TimeGenerated > lastDt) lastDt = e.TimeGenerated;
            }
        }
        return count == 0 ? "없음" : $"{count}건 (최근:{lastDt:MM-dd HH:mm})";
    });

    private static string CollectSysErrors24h() => Safe(() =>
    {
        var cutoff = DateTime.Now.AddHours(-24);
        var sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int total = 0;

        foreach (var logName in new[] { "System", "Application" })
        {
            try
            {
                using var log = new EventLog(logName);
                var entries = log.Entries;
                int checkedCount = 0;
                for (int i = entries.Count - 1; i >= 0 && checkedCount < 1500; i--, checkedCount++)
                {
                    var e = entries[i];
                    if (e.TimeGenerated < cutoff) break;
                    if (e.EntryType == EventLogEntryType.Error)
                    {
                        total++;
                        var src = e.Source ?? "Unknown";
                        sources[src] = sources.GetValueOrDefault(src) + 1;
                    }
                }
            }
            catch { }
        }

        if (total == 0) return "0건";
        var top = sources.OrderByDescending(kv => kv.Value).Take(2).Select(kv => $"{kv.Key}:{kv.Value}");
        return $"{total}건 ({string.Join(", ", top)})";
    });

    private static string CollectTopMemoryProcs() => Safe(() =>
    {
        var top = Process.GetProcesses()
            .Select(p =>
            {
                try { return (Name: p.ProcessName, Mb: p.WorkingSet64 / (1024.0 * 1024.0)); }
                catch { return (Name: "", Mb: 0.0); }
                finally { p.Dispose(); }
            })
            .Where(x => !string.IsNullOrEmpty(x.Name))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Mb: g.Sum(x => x.Mb)))
            .OrderByDescending(x => x.Mb)
            .Take(3)
            .Select(x => $"{x.Name}({x.Mb:0}MB)");
        return string.Join(", ", top);
    });

    private static string CollectPrinters() => Safe(() =>
    {
        var jobsByPrinter = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var mo in QueryWmi("SELECT Name FROM Win32_PrintJob"))
            {
                var pName = (mo["Name"]?.ToString() ?? "").Split(',')[0].Trim();
                if (!string.IsNullOrEmpty(pName))
                    jobsByPrinter[pName] = jobsByPrinter.GetValueOrDefault(pName) + 1;
            }
        }
        catch { }

        string defaultPrinter = "";
        int totalCount = 0;
        foreach (var mo in QueryWmi("SELECT Name, PortName, Default, WorkOffline FROM Win32_Printer"))
        {
            var name = mo["Name"]?.ToString() ?? "";
            if (name.Contains("OneNote", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("XPS", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Fax", StringComparison.OrdinalIgnoreCase)) continue;
            totalCount++;

            if (Convert.ToBoolean(mo["Default"] ?? false) || string.IsNullOrEmpty(defaultPrinter))
            {
                var port = mo["PortName"]?.ToString() ?? "";
                var offline = Convert.ToBoolean(mo["WorkOffline"] ?? false) ? "오프라인" : "온라인";
                var jobs = jobsByPrinter.GetValueOrDefault(name);
                defaultPrinter = $"{name} [{port}, {offline}{(jobs > 0 ? $", 대기:{jobs}" : "")}]";
            }
        }
        return totalCount == 0 ? "없음" : $"{defaultPrinter} (총 {totalCount}대)";
    });

    private static string CollectKeySoftware(IReadOnlyList<string> keywords) => Safe(() =>
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var roots = new (RegistryKey Hive, string Path)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, path) in roots)
        {
            using var baseKey = hive.OpenSubKey(path);
            if (baseKey == null) continue;
            foreach (var subName in baseKey.GetSubKeyNames())
            {
                using var sub = baseKey.OpenSubKey(subName);
                var name = sub?.GetValue("DisplayName")?.ToString();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var matched = keywords.FirstOrDefault(kw => name.Contains(kw, StringComparison.OrdinalIgnoreCase));
                if (matched == null) continue;
                var ver = sub?.GetValue("DisplayVersion")?.ToString() ?? "";
                if (!found.ContainsKey(matched))
                    found[matched] = string.IsNullOrWhiteSpace(ver) ? name : $"{matched}({ver})";
            }
        }
        return found.Count > 0 ? string.Join(", ", found.Values) : "-";
    });

    private static string CollectUserFolderSize() => Safe(() =>
    {
        var sw = Stopwatch.StartNew();
        long desktopBytes = GetFolderBytesBounded(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), sw, 1000);
        var downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        long downloadsBytes = GetFolderBytesBounded(downloadsDir, sw, 2000);
        return $"바탕화면:{FormatSize(desktopBytes)} / 다운로드:{FormatSize(downloadsBytes)}";
    });

    private static long GetFolderBytesBounded(string dir, Stopwatch sw, long maxMs)
    {
        if (!Directory.Exists(dir)) return 0;
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0 && sw.ElapsedMilliseconds < maxMs)
        {
            var cur = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(cur))
                {
                    if (sw.ElapsedMilliseconds >= maxMs) break;
                    try { total += new FileInfo(f).Length; } catch { }
                }
                foreach (var d in Directory.EnumerateDirectories(cur)) stack.Push(d);
            }
            catch { }
        }
        return total;
    }

    private static string CollectStartupAndClock(DateTimeOffset? serverTimeUtc) => Safe(() =>
    {
        int startupCount = 0;
        using (var k1 = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"))
            startupCount += k1?.GetValueNames().Length ?? 0;
        using (var k2 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"))
            startupCount += k2?.GetValueNames().Length ?? 0;

        var clockText = "시계:정상";
        if (serverTimeUtc.HasValue)
        {
            var diffSec = Math.Abs((DateTimeOffset.UtcNow - serverTimeUtc.Value).TotalSeconds);
            clockText = diffSec >= 120 ? $"[주의:시계오차 {(int)(diffSec / 60)}분]" : "시계:정상";
        }
        return $"시작앱:{startupCount}개 / {clockText}";
    });

    private static List<ManagementBaseObject> QueryWmi(string query, string scope = @"root\cimv2")
    {
        var results = new List<ManagementBaseObject>();
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var collection = searcher.Get();
        foreach (var item in collection) results.Add(item);
        return results;
    }

    private static string ParseWmiDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 8) return "-";
        try { return ManagementDateTimeConverter.ToDateTime(raw).ToString("yyyy-MM-dd"); }
        catch { return raw[..8]; }
    }

    private static string FormatSize(long bytes)
    {
        var gb = bytes / (1024.0 * 1024.0 * 1024.0);
        if (gb >= 1.0) return $"{gb:0.#}GB";
        return $"{bytes / (1024.0 * 1024.0):0}MB";
    }

    private static string Safe(Func<string> action, string fallback = "-")
    {
        try
        {
            var val = action();
            return string.IsNullOrWhiteSpace(val) ? fallback : val;
        }
        catch
        {
            return fallback;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}

public static class ClientUpdater
{
    private static int _stagingInProgress;
    private static volatile string _stagedVersion = "";

    public static bool IsNewerVersion(string remoteVersion, string currentVersion)
    {
        if (!Version.TryParse(remoteVersion?.TrimStart('v', 'V'), out var remote)) return false;
        if (!Version.TryParse(currentVersion?.TrimStart('v', 'V'), out var current)) return false;
        return remote > current;
    }

    public static async Task TryStageUpdateAsync(HttpClient http, ClientManifest manifest, string currentVersion, string baseDir, string logPath)
    {
        if (!IsNewerVersion(manifest.AppVersion, currentVersion)) return;
        if (string.IsNullOrWhiteSpace(manifest.AppDownloadUrl) || !manifest.AppDownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        if (string.IsNullOrWhiteSpace(manifest.AppSha256)) return; // Require SHA-256 integrity check
        if (string.Equals(_stagedVersion, manifest.AppVersion, StringComparison.OrdinalIgnoreCase)) return;
        if (Interlocked.CompareExchange(ref _stagingInProgress, 1, 0) != 0) return;

        try
        {
            var updateDir = Path.Combine(baseDir, "update");
            Directory.CreateDirectory(updateDir);
            var stagedPath = Path.Combine(updateDir, $"NatureScreensaver_{manifest.AppVersion}.exe");
            var expectedHash = manifest.AppSha256.Trim();

            // Reuse already-downloaded file if SHA-256 matches
            bool alreadyValid = false;
            if (File.Exists(stagedPath))
            {
                var existingHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(stagedPath)));
                alreadyValid = existingHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
            }

            if (!alreadyValid)
            {
                Program.SafeLog(logPath, $"AutoUpdate: Downloading v{manifest.AppVersion}...");
                using var dlHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
                dlHttp.DefaultRequestHeaders.UserAgent.ParseAdd($"NatureScreensaver/{currentVersion}");
                var bytes = await dlHttp.GetByteArrayAsync(manifest.AppDownloadUrl);
                var actualHash = Convert.ToHexString(SHA256.HashData(bytes));
                if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    Program.SafeLog(logPath, "AutoUpdate ABORTED: SHA-256 mismatch.");
                    return;
                }
                await File.WriteAllBytesAsync(stagedPath, bytes);
            }

            var installDir = AppContext.BaseDirectory.TrimEnd('\\');
            var targetExe = Path.Combine(installDir, "NatureScreensaver.exe");
            var targetScr = Path.Combine(installDir, "NatureScreensaver.scr");

            // Copy .scr FIRST (the locked running screensaver binary) so we only succeed after screensaver exits.
            // Use UTF-8 + chcp 65001 for Korean user profile paths, and wait up to 60 minutes (1800 x 2s).
            var batPath = Path.Combine(updateDir, "apply-update.cmd");
            var bat = $"""
                @echo off
                chcp 65001 >nul
                setlocal
                for /L %%i in (1,1,1800) do (
                  if not exist "{stagedPath}" exit /b 0
                  timeout /t 2 /nobreak >nul
                  copy /Y "{stagedPath}" "{targetScr}" >nul 2>&1
                  if not errorlevel 1 (
                    copy /Y "{stagedPath}" "{targetExe}" >nul 2>&1
                    del /F /Q "{stagedPath}" >nul 2>&1
                    exit /b 0
                  )
                )
                """;
            await File.WriteAllTextAsync(batPath, bat, new UTF8Encoding(false));

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{batPath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            _stagedVersion = manifest.AppVersion;
            Program.SafeLog(logPath, $"AutoUpdate staged for v{manifest.AppVersion}.");
        }
        catch (Exception ex)
        {
            Program.SafeLog(logPath, $"AutoUpdate ERROR: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _stagingInProgress, 0);
        }
    }
}
