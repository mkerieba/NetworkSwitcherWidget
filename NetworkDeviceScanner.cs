using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    public enum DeviceKind
    {
        Other = 0,
        Desktop = 1,
        Mobile = 2,
        Router = 3,
        Switch = 4,
        WirelessAp = 5,
        Laptop = 6,
        Tablet = 7,
        NetworkPrinter = 8,
        Tv = 9,
        MiniPc = 10
    }

    public sealed class NetworkDeviceInfo
    {
        public string Mac { get; init; } = "";
        public string Name { get; init; } = "";
        public string CustomName { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string Ip { get; init; } = "";
        public DeviceKind Kind { get; init; }
        public int KindOverride { get; init; } = -1;
        /// <summary>wifi, ethernet, both or lan</summary>
        public string Medium { get; init; } = "lan";
        public bool IsOnline { get; init; }
        public bool IsSelf { get; init; }
        public bool IsGateway { get; init; }
        public string Vendor { get; init; } = "";
        public SnmpSettings Snmp { get; init; } = new();
        public bool HasSnmpData { get; init; }
        /// <summary>Names of the other saved network profiles where this same device (MAC) also exists.</summary>
        public IReadOnlyList<string> OtherProfiles { get; init; } = Array.Empty<string>();
        /// <summary>Custom colour index chosen for the device (0 = default, 1..5 = palette colours).</summary>
        public int Color { get; init; }
        public bool NotifyOnline { get; init; }
        public bool NotifyOffline { get; init; }
    }

    /// <summary>Raised when a device with notifications enabled comes online or goes offline.</summary>
    public sealed class DeviceStatusNotification
    {
        public string Mac { get; init; } = "";
        public string Name { get; init; } = "";
        public string Ip { get; init; } = "";
        public bool Online { get; init; }
        public string ProfileName { get; init; } = "";
    }

    /// <summary>Summary of a saved network profile.</summary>
    public sealed class NetworkProfileInfo
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string GatewayMac { get; init; } = "";
        public string GatewayFingerprint { get; init; } = "";
        public string GatewayIp { get; init; } = "";
        public string GatewayName { get; init; } = "";
        public string Subnet { get; init; } = "";
        public int DeviceCount { get; init; }
    }

    public sealed class NewProfileDetectedEventArgs : EventArgs
    {
        public NetworkProfileInfo Profile { get; init; } = new();
        public string SuggestedName { get; init; } = "";
    }

    /// <summary>
    /// Automatically discovers devices on the local subnet and keeps a
    /// persistent registry split into a profile per network. A network profile
    /// is identified by the gateway (the router the PC uses to reach the
    /// internet), through its MAC address or — when the MAC cannot be read —
    /// a fingerprint built from its HTTP/TLS/name signals:
    ///   - ARP/ping sweep for the active internet interface's subnet
    ///   - names from NetBIOS (NBSTAT), mDNS/LLMNR and reverse DNS
    ///   - vendor from the MAC OUI (cached, looked up online when needed)
    ///   - device type from hostname, open ports, vendor and ping TTL
    ///   - a new gateway creates a new profile (named by the user); returning
    ///     to a known gateway recalls only that profile's devices
    ///   - each device is either online (green light) or offline, never both;
    ///     the widget's own PC is kept as a single entry per profile.
    /// </summary>
    public sealed class NetworkDeviceScanner : IDisposable
    {
        private const int ScanIntervalSeconds = 10;

        private readonly CancellationTokenSource _cts = new();
        private readonly SemaphoreSlim _scanSignal = new(0, int.MaxValue);
        private readonly object _lock = new();
        // Registry split into profiles keyed by "mac:<gateway MAC>" or "fp:<fingerprint>".
        private readonly Dictionary<string, ProfileRecord> _profiles = new(StringComparer.OrdinalIgnoreCase);
        private string _currentProfileId = "";
        private List<DeviceRecord>? _legacyDevices;
        private readonly HashSet<string> _namePromptedIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _resetSuggestions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _vendorCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _lastOnlineMacs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _lastSnmpPoll = new(StringComparer.OrdinalIgnoreCase);
        private string _lastNotifiedProfileId = "";
        private string _onlineStateProfileId = "";
        private readonly SnmpService _snmp;
        private string _snmpProfileId = "";
        private bool _started;
        private volatile bool _disposed;
        private DateTime _vendorBlockedUntilUtc = DateTime.MinValue;

        public event Action<IReadOnlyList<NetworkDeviceInfo>>? Updated;
        public event Action? ScanStarted;
        /// <summary>Raised when the active network profile changes (different gateway) or gets (re)named.</summary>
        public event Action<NetworkProfileInfo>? ProfileChanged;
        /// <summary>Raised when a previously unknown gateway is detected and needs a profile name.</summary>
        public event Action<NewProfileDetectedEventArgs>? NewProfileDetected;
        /// <summary>Raised when a device with online/offline notifications enabled changes state.</summary>
        public event Action<DeviceStatusNotification>? DeviceStatusChanged;

        private static readonly HttpClient VendorHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetworkSwitcherWidget");
        private static readonly string RegistryPath = Path.Combine(Dir, "devices.json");

        private sealed class DeviceRecord
        {
            public string Mac { get; set; } = "";
            public string Name { get; set; } = "";
            public string CustomName { get; set; } = "";
            public string Vendor { get; set; } = "";
            public string Ip { get; set; } = "";
            public int Kind { get; set; }
            public int KindOverride { get; set; } = -1;
            public string Medium { get; set; } = "lan";
            public long LastSeenUnix { get; set; }
            public int MissCount { get; set; }
            public bool IsSelf { get; set; }
            public bool IsGateway { get; set; }
            public int Color { get; set; }
            public bool NotifyOnline { get; set; }
            public bool NotifyOffline { get; set; }
            public SnmpSettings Snmp { get; set; } = new();
        }

        /// <summary>A saved network profile: the gateway identity, user-given network name and its devices.</summary>
        private sealed class ProfileRecord
        {
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string GatewayMac { get; set; } = "";
            public string GatewayFingerprint { get; set; } = "";
            public string GatewayIp { get; set; } = "";
            public string GatewayName { get; set; } = "";
            public string Subnet { get; set; } = "";
            public long FirstSeenUnix { get; set; }
            public long LastSeenUnix { get; set; }
            public List<DeviceRecord> Devices { get; set; } = new();
        }

        /// <summary>Registry v2 network entry — read for migration only, never written.</summary>
        private sealed class NetworkRecord
        {
            public string Key { get; set; } = "";
            public string GatewayMac { get; set; } = "";
            public string GatewayIp { get; set; } = "";
            public string GatewayName { get; set; } = "";
            public string Subnet { get; set; } = "";
            public long FirstSeenUnix { get; set; }
            public long LastSeenUnix { get; set; }
            public List<DeviceRecord> Devices { get; set; } = new();
        }

        private sealed class RegistryFile
        {
            public int Version { get; set; } = 3;
            public string CurrentProfileId { get; set; } = "";
            public List<ProfileRecord> Profiles { get; set; } = new();

            /// <summary>Legacy (v2) networks — read for migration only, never written.</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? CurrentNetworkKey { get; set; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<NetworkRecord>? Networks { get; set; }

            /// <summary>Legacy (v1) flat registry — read for migration only, never written.</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<DeviceRecord>? Devices { get; set; }
        }

        private sealed class Candidate
        {
            public string Mac = "";
            public string Ip = "";
            public string Name = "";
            public string Vendor = "";
            public DeviceKind Kind = DeviceKind.Other;
            public string Medium = "lan";
            public bool IsSelf;
            public bool IsGateway;
            public bool SelfIsWifi;
            public bool SelfIsLaptop;
            public int Ttl;
            public readonly HashSet<int> OpenPorts = new();
        }

        public NetworkDeviceScanner()
        {
            _snmp = new SnmpService(Dir);
            LoadRegistry();
        }

        public SnmpService Snmp => _snmp;

        public void UpdateDevice(
            string mac, string customName, int kindOverride, SnmpSettings snmp,
            int color = 0, bool notifyOnline = false, bool notifyOffline = false)
        {
            if (string.IsNullOrEmpty(mac)) return;
            lock (_lock)
            {
                var rec = FindDevice(GetProfile(_currentProfileId), mac);
                if (rec is null) return;
                rec.CustomName = (customName ?? "").Trim();
                rec.KindOverride = kindOverride;
                rec.Color = color < 0 || color > 5 ? 0 : color;
                rec.NotifyOnline = notifyOnline;
                rec.NotifyOffline = notifyOffline;
                rec.Snmp = snmp ?? new SnmpSettings();
                _lastSnmpPoll.Remove(rec.Mac);
            }
            SaveRegistry();
            PublishOutput();
            RequestScan();
        }

        /// <summary>Saved network profiles (for the devices panel / profile pickers).</summary>
        public IReadOnlyList<NetworkProfileInfo> GetProfiles()
        {
            lock (_lock)
            {
                return _profiles.Values
                    .OrderByDescending(p => p.LastSeenUnix)
                    .Select(ToProfileInfo)
                    .ToList();
            }
        }

        public NetworkProfileInfo? CurrentProfile
        {
            get
            {
                lock (_lock)
                {
                    var profile = GetProfile(_currentProfileId);
                    return profile is null ? null : ToProfileInfo(profile);
                }
            }
        }

        /// <summary>Renames a network profile (prompted when a new network is first seen).</summary>
        public void SetProfileName(string profileId, string name)
        {
            if (string.IsNullOrEmpty(profileId)) return;
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            bool isCurrent = false;
            NetworkProfileInfo? info = null;
            lock (_lock)
            {
                if (!_profiles.TryGetValue(profileId, out var profile)) return;
                profile.Name = name;
                isCurrent = string.Equals(profileId, _currentProfileId, StringComparison.OrdinalIgnoreCase);
                if (isCurrent) info = ToProfileInfo(profile);
            }
            SaveRegistry();
            if (isCurrent && info is not null)
            {
                try { ProfileChanged?.Invoke(info); } catch { }
            }
        }

        private static NetworkProfileInfo ToProfileInfo(ProfileRecord p) => new()
        {
            Id = p.Id,
            Name = p.Name,
            GatewayMac = p.GatewayMac,
            GatewayFingerprint = p.GatewayFingerprint,
            GatewayIp = p.GatewayIp,
            GatewayName = p.GatewayName,
            Subnet = p.Subnet,
            DeviceCount = p.Devices.Count
        };

        /// <summary>
        /// Deletes the profile of the currently connected network only (its
        /// devices, custom names/types, SNMP settings and name) and requests an
        /// immediate scan so the network is registered again from scratch. Other
        /// saved profiles are not touched.
        /// </summary>
        public void ResetCurrentNetwork()
        {
            bool removed = false;
            lock (_lock)
            {
                if (!string.IsNullOrEmpty(_currentProfileId) &&
                    _profiles.TryGetValue(_currentProfileId, out var profile))
                {
                    if (!string.IsNullOrEmpty(profile.Name))
                        _resetSuggestions[profile.Id] = profile.Name;
                    _profiles.Remove(profile.Id);
                    _namePromptedIds.Remove(profile.Id);
                    _lastNotifiedProfileId = "";
                    _onlineStateProfileId = "";
                    _snmpProfileId = ""; // force SNMP profile rebind after the fresh scan
                    removed = true;
                }
                if (_legacyDevices is not null)
                {
                    _legacyDevices = null;
                    removed = true;
                }
                _lastOnlineMacs.Clear();
                _lastSnmpPoll.Clear();
            }
            if (!removed) return;
            SaveRegistry();
            PublishOutput();
            RequestScan();
        }

        public IReadOnlyList<SnmpReading> GetSnmpHistory(string mac) => _snmp.GetHistory(mac);

        public void Start()
        {
            if (_started || _disposed) return;
            _started = true;
            _ = Task.Run(RunLoop);
        }

        /// <summary>Requests an immediate scan (in addition to the periodic 10 s scan).</summary>
        public void RequestScan()
        {
            if (_disposed) return;
            try { _scanSignal.Release(); } catch { }
        }

        private async Task RunLoop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    try { await ScanOnceAsync().ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    catch { }

                    try
                    {
                        await _scanSignal.WaitAsync(TimeSpan.FromSeconds(ScanIntervalSeconds), _cts.Token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { break; }

                    while (_scanSignal.CurrentCount > 0)
                    {
                        try { _scanSignal.Wait(0); } catch { }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private async Task ScanOnceAsync()
        {
            if (_disposed) return;
            try { ScanStarted?.Invoke(); } catch { }
            try
            {
                var ni = NetworkMonitor.FindInternetInterface() ?? NetworkMonitor.FindActiveInterface();
                if (ni is null) { HandleNoNetwork(); return; }

                IPAddress? localIp = null;
                IPAddress? localMask = null;
                try
                {
                    var props = ni.GetIPProperties();
                    var v4 = props.UnicastAddresses.FirstOrDefault(u =>
                        u.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(u.Address));
                    if (v4 is null) { HandleNoNetwork(); return; }
                    localIp = v4.Address;
                    localMask = v4.IPv4Mask;

                    string gatewayIp = props.GatewayAddresses
                        .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                    !g.Address.Equals(IPAddress.Any))
                        .Select(g => g.Address.ToString())
                        .FirstOrDefault() ?? "";
                    if (string.IsNullOrEmpty(gatewayIp))
                    {
                        int idx = GetInterfaceIndex(ni);
                        gatewayIp = RouteReader.GetDefaultGatewayInUse(idx);
                        if (string.IsNullOrEmpty(gatewayIp)) gatewayIp = RouteReader.GetDefaultGatewayInUse();
                    }

                    int prefix = MaskToPrefix(localMask);
                    if (prefix <= 0) prefix = 24;
                    bool selfWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    string selfMac = FormatMac(ni.GetPhysicalAddress());

                    var hosts = BuildHostList(localIp, prefix, 512);
                    var ttlMap = new Dictionary<string, int>();

                    // Ping sweep: populates the ARP cache even for devices that block ICMP.
                    await Parallel.ForEachAsync(hosts, new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 96,
                        CancellationToken = _cts.Token
                    }, async (ip, token) =>
                    {
                        try
                        {
                            using var ping = new Ping();
                            var reply = await ping.SendPingAsync(ip, 350).WaitAsync(token).ConfigureAwait(false);
                            if (reply.Status == IPStatus.Success)
                            {
                                int ttl = reply.Options?.Ttl ?? 0;
                                lock (ttlMap) ttlMap[ip] = ttl;
                            }
                        }
                        catch (OperationCanceledException) { }
                        catch { }
                    }).ConfigureAwait(false);

                    if (!string.IsNullOrEmpty(gatewayIp)) TrySendArp(gatewayIp);
                    await Task.Delay(150, _cts.Token).ConfigureAwait(false);

                    uint localU = ToUInt(localIp);
                    uint maskU = prefix >= 32 ? 0xFFFFFFFFu : 0xFFFFFFFFu << (32 - prefix);
                    var arp = ReadArpTable();
                    // Gateway MAC = identity of the network we are currently connected to.
                    string gatewayMac = "";
                    if (!string.IsNullOrEmpty(gatewayIp))
                    {
                        if (arp.TryGetValue(gatewayIp, out var arpGw) && IsRealMac(NormalizeMac(arpGw)))
                            gatewayMac = NormalizeMac(arpGw);
                        if (string.IsNullOrEmpty(gatewayMac)) gatewayMac = SendArpMac(gatewayIp);
                    }
                    var byKey = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in arp)
                    {
                        string ip = pair.Key;
                        string mac = pair.Value;
                        if (string.IsNullOrEmpty(mac) || string.IsNullOrEmpty(ip)) continue;
                        if (!IPAddress.TryParse(ip, out var ipAddr)) continue;
                        if ((ToUInt(ipAddr) & maskU) != (localU & maskU)) continue;
                        if (!IsValidUnicastMac(mac)) continue;
                        if (string.Equals(ip, localIp.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                        if (!byKey.ContainsKey(mac))
                        {
                            byKey[mac] = new Candidate { Mac = mac, Ip = ip };
                        }
                    }

                    string selfKey = string.IsNullOrEmpty(selfMac) ? "ip:" + localIp : selfMac;
                    byKey[selfKey] = new Candidate
                    {
                        Mac = selfKey,
                        Ip = localIp.ToString(),
                        Name = Environment.MachineName,
                        IsSelf = true,
                        SelfIsWifi = selfWifi,
                        SelfIsLaptop = HasBattery()
                    };

                    var candidates = byKey.Values.ToList();
                    foreach (var c in candidates)
                    {
                        c.IsGateway = !string.IsNullOrEmpty(gatewayIp) &&
                                      string.Equals(c.Ip, gatewayIp, StringComparison.OrdinalIgnoreCase);
                        if (c.IsSelf) c.Name = Environment.MachineName;
                        if (ttlMap.TryGetValue(c.Ip, out int ttl)) c.Ttl = ttl;
                    }

                    // Resolve host names (NetBIOS, LLMNR, mDNS, private DNS PTR) concurrently.
                    var remote = candidates.Where(c => !c.IsSelf).ToList();
                    var nameIps = remote.Select(c => c.Ip).ToList();
                    var dnsServers = ni.GetIPProperties().DnsAddresses
                        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivateAddress(a))
                        .ToList();
                    var mdnsTask = ResolveMdnsAsync(nameIps, _cts.Token);
                    var llnmrTask = ResolveLlnmrAsync(nameIps, _cts.Token);
                    var netbiosNames = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    await Task.WhenAll(
                        mdnsTask,
                        llnmrTask,
                        Parallel.ForEachAsync(remote, new ParallelOptions
                        {
                            MaxDegreeOfParallelism = 24,
                            CancellationToken = _cts.Token
                        }, async (c, token) =>
                        {
                            try
                            {
                                string nb = await QueryNetBiosNameAsync(c.Ip, token).ConfigureAwait(false);
                                if (!string.IsNullOrEmpty(nb)) netbiosNames[c.Ip] = nb;
                            }
                            catch { }
                        })).ConfigureAwait(false);
                    var mdnsNames = mdnsTask.Result;
                    var llnmrNames = llnmrTask.Result;

                    var dnsNames = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (dnsServers.Count > 0)
                    {
                        await Parallel.ForEachAsync(remote, new ParallelOptions
                        {
                            MaxDegreeOfParallelism = 8,
                            CancellationToken = _cts.Token
                        }, async (c, token) =>
                        {
                            if (netbiosNames.ContainsKey(c.Ip) || llnmrNames.ContainsKey(c.Ip) || mdnsNames.ContainsKey(c.Ip))
                                return;
                            try
                            {
                                string dns = await DnsPtrQueryAsync(c.Ip, dnsServers, token).ConfigureAwait(false);
                                if (!string.IsNullOrEmpty(dns)) dnsNames[c.Ip] = dns;
                            }
                            catch { }
                        }).ConfigureAwait(false);
                    }

                    foreach (var c in remote)
                    {
                        string name = "";
                        if (netbiosNames.TryGetValue(c.Ip, out string? nb)) name = nb;
                        if (string.IsNullOrEmpty(name) && llnmrNames.TryGetValue(c.Ip, out string? ll))
                            name = ll;
                        if (string.IsNullOrEmpty(name) && mdnsNames.TryGetValue(c.Ip, out string? md))
                            name = md;
                        if (string.IsNullOrEmpty(name) && dnsNames.TryGetValue(c.Ip, out string? dn))
                            name = dn;
                        c.Name = CleanHostName(name);
                    }
                    foreach (var c in candidates)
                    {
                        if (c.IsSelf) c.Name = Environment.MachineName;
                    }

                    await Task.WhenAll(
                        ResolveVendorsAsync(candidates),
                        ProbePortsAsync(remote, _cts.Token)).ConfigureAwait(false);
                    foreach (var c in candidates)
                    {
                        c.Kind = Classify(c);
                        c.Medium = MediumFor(c);
                    }

                    var gatewayCandidate = candidates.FirstOrDefault(c => c.IsGateway);
                    if (gatewayCandidate is not null && IsRealMac(NormalizeMac(gatewayCandidate.Mac)))
                        gatewayMac = NormalizeMac(gatewayCandidate.Mac);

                    string subnet = $"{FromUInt(localU & maskU)}/{prefix}";
                    string gatewayName = gatewayCandidate?.Name ?? "";
                    string gatewayVendor = gatewayCandidate?.Vendor ?? "";

                    // Network profile identity: the gateway's MAC address, or — when the
                    // MAC cannot be read — a fingerprint built from the gateway itself.
                    string gatewayFp = "";
                    if (!IsRealMac(gatewayMac))
                    {
                        gatewayFp = await ComputeGatewayFingerprintAsync(
                            gatewayIp, subnet, gatewayName, _cts.Token).ConfigureAwait(false);
                    }
                    if (string.IsNullOrEmpty(gatewayFp) && !IsRealMac(gatewayMac) && !string.IsNullOrEmpty(gatewayIp))
                        gatewayFp = ShortHash($"ip|{gatewayIp}|{subnet}");
                    string profileId = IsRealMac(gatewayMac)
                        ? "mac:" + gatewayMac
                        : "fp:" + gatewayFp;

                    // Bind the per-profile SNMP history to the current network.
                    if (!string.Equals(_snmpProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                    {
                        _snmp.SetProfile(profileId);
                        _snmpProfileId = profileId;
                    }

                    await PollSnmpAsync(candidates, profileId).ConfigureAwait(false);
                    ApplyScanResults(candidates, profileId, gatewayIp, gatewayMac, gatewayFp, gatewayName, gatewayVendor, subnet);
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Keep the last known list; try again on the next tick.
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        // ---------- registry / publishing ----------

        private async Task PollSnmpAsync(List<Candidate> candidates, string profileId)
        {
            var toPoll = new List<(Candidate C, SnmpSettings Settings)>();
            lock (_lock)
            {
                var profile = GetProfile(profileId);
                foreach (var c in candidates)
                {
                    if (c.IsSelf || string.IsNullOrEmpty(c.Mac)) continue;
                    var rec = FindDevice(profile, c.Mac);
                    if (rec?.Snmp is null || !rec.Snmp.Enabled) continue;
                    if (_lastSnmpPoll.TryGetValue(c.Mac, out var last) &&
                        (DateTime.UtcNow - last).TotalSeconds < 10) continue;
                    _lastSnmpPoll[c.Mac] = DateTime.UtcNow;
                    toPoll.Add((c, rec.Snmp.Clone()));
                }
            }
            if (toPoll.Count == 0) return;

            var tasks = toPoll.Select(async item =>
            {
                try
                {
                    var reading = await _snmp.PollAsync(item.C.Ip, item.Settings, _cts.Token)
                        .ConfigureAwait(false);
                    if (reading is not null) _snmp.AddReading(item.C.Mac, reading);
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
                catch { }
            }).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        private const int MaxProfiles = 64;

        private ProfileRecord? GetProfile(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return _profiles.TryGetValue(id, out var profile) ? profile : null;
        }

        private static DeviceRecord? FindDevice(ProfileRecord? profile, string mac)
        {
            if (profile is null || string.IsNullOrEmpty(mac)) return null;
            string key = NormalizeMac(mac);
            foreach (var rec in profile.Devices)
            {
                if (string.Equals(NormalizeMac(rec.Mac), key, StringComparison.OrdinalIgnoreCase))
                    return rec;
            }
            return null;
        }

        private static string NormalizeMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return "";
            string s = mac.Trim();
            string candidate = s.Replace('-', ':').ToUpperInvariant();
            if (candidate.Length == 17 && candidate.Count(c => c == ':') == 5)
                return candidate;
            if (candidate.Length == 12 && candidate.All(Uri.IsHexDigit))
                return string.Join(":", Enumerable.Range(0, 6).Select(i => candidate.Substring(i * 2, 2)));
            return s;
        }

        private static string ShortHash(string text)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }

        private static readonly HttpClient FingerprintHttp = new()
        {
            Timeout = TimeSpan.FromMilliseconds(900)
        };

        /// <summary>
        /// Fallback network identity used when the gateway's MAC address cannot be
        /// read: a hash of the gateway's observable signals (HTTP response, HTTPS
        /// certificate, gateway address/subnet and resolved name), so the same
        /// router is still recognised across connections.
        /// </summary>
        private static async Task<string> ComputeGatewayFingerprintAsync(
            string gatewayIp, string subnet, string gatewayName, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(gatewayIp)) return "";
            var sb = new StringBuilder();
            sb.Append("gw|").Append(gatewayIp).Append('|').Append(subnet).Append('|');
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://{gatewayIp}/");
                using var resp = await FingerprintHttp
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                sb.Append((int)resp.StatusCode).Append('|')
                  .Append(resp.Headers.Server?.ToString() ?? "").Append('|')
                  .Append(resp.Content.Headers.ContentType?.ToString() ?? "").Append('|');
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }

            try
            {
                using var tcp = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(900);
                await tcp.ConnectAsync(gatewayIp, 443, cts.Token).ConfigureAwait(false);
                using var ssl = new System.Net.Security.SslStream(
                    tcp.GetStream(), false, (_, _, _, _) => true);
                await ssl.AuthenticateAsClientAsync(
                    new System.Net.Security.SslClientAuthenticationOptions { TargetHost = gatewayIp },
                    cts.Token).ConfigureAwait(false);
                if (ssl.RemoteCertificate is not null)
                    sb.Append(ssl.RemoteCertificate.GetCertHashString()).Append('|');
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }

            sb.Append(gatewayName ?? "");
            return ShortHash(sb.ToString());
        }

        /// <summary>Merges a stale/duplicate record into the kept one, preserving user customisation.</summary>
        private static void MergeDeviceRecord(DeviceRecord target, DeviceRecord source)
        {
            if (source.LastSeenUnix >= target.LastSeenUnix)
            {
                if (!string.IsNullOrEmpty(source.Name)) target.Name = source.Name;
                if (!string.IsNullOrEmpty(source.Vendor)) target.Vendor = source.Vendor;
                if (!string.IsNullOrEmpty(source.Ip)) target.Ip = source.Ip;
                target.Kind = source.Kind;
                if (!string.IsNullOrEmpty(source.Medium)) target.Medium = source.Medium;
                target.LastSeenUnix = source.LastSeenUnix;
                target.IsSelf = target.IsSelf || source.IsSelf;
                target.IsGateway = target.IsGateway || source.IsGateway;
            }
            if (string.IsNullOrEmpty(target.CustomName) && !string.IsNullOrEmpty(source.CustomName))
                target.CustomName = source.CustomName;
            if (target.KindOverride < 0 && source.KindOverride >= 0)
                target.KindOverride = source.KindOverride;
            if (target.Color <= 0 && source.Color > 0)
                target.Color = source.Color;
            target.NotifyOnline = target.NotifyOnline || source.NotifyOnline;
            target.NotifyOffline = target.NotifyOffline || source.NotifyOffline;
            if ((target.Snmp is null || !target.Snmp.Enabled) && source.Snmp is { Enabled: true })
                target.Snmp = source.Snmp;
        }

        private void ApplyScanResults(
            List<Candidate> candidates, string profileId, string gatewayIp, string gatewayMac,
            string gatewayFp, string gatewayName, string gatewayVendor, string subnet)
        {
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bool profileChanged;
            bool promptName = false;
            string suggested = "";
            NetworkProfileInfo? profileInfo = null;
            var notifications = new List<DeviceStatusNotification>();

            lock (_lock)
            {
                // First scan of a profile (startup or after switching networks) is the
                // baseline: online/offline notifications only fire on later changes.
                bool baseline = !string.Equals(_onlineStateProfileId, profileId, StringComparison.OrdinalIgnoreCase);
                var onlineMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in candidates)
                {
                    if (!string.IsNullOrEmpty(c.Mac)) onlineMacs.Add(NormalizeMac(c.Mac));
                }

                // A network profile is identified by its gateway (MAC or fingerprint).
                // A new gateway creates a new profile; returning to a known gateway
                // recalls only that profile's device list.
                bool created = false;
                if (!_profiles.TryGetValue(profileId, out var profile))
                {
                    if (_profiles.Count >= MaxProfiles)
                    {
                        var oldest = _profiles.Values
                            .Where(p => !string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase))
                            .OrderBy(p => p.LastSeenUnix)
                            .FirstOrDefault();
                        if (oldest is not null) _profiles.Remove(oldest.Id);
                    }
                    profile = new ProfileRecord { Id = profileId, FirstSeenUnix = nowUnix };
                    _profiles[profileId] = profile;
                    created = true;
                    if (_legacyDevices is { Count: > 0 })
                    {
                        foreach (var legacy in _legacyDevices)
                        {
                            if (string.IsNullOrEmpty(legacy.Mac)) continue;
                            legacy.Mac = NormalizeMac(legacy.Mac);
                            var dup = FindDevice(profile, legacy.Mac);
                            if (dup is null) profile.Devices.Add(legacy);
                            else MergeDeviceRecord(dup, legacy);
                        }
                        _legacyDevices = null;
                    }
                }

                bool wasCurrent = string.Equals(_currentProfileId, profileId, StringComparison.OrdinalIgnoreCase);
                // Always notify once for the first scan of a run (so listeners bind the
                // active profile's history/SNMP/label), plus on every profile change.
                profileChanged = created || !wasCurrent ||
                    !string.Equals(_lastNotifiedProfileId, profileId, StringComparison.OrdinalIgnoreCase);
                _currentProfileId = profileId;
                _lastNotifiedProfileId = profileId;

                profile.LastSeenUnix = nowUnix;
                if (!string.IsNullOrEmpty(gatewayMac)) profile.GatewayMac = NormalizeMac(gatewayMac);
                if (!string.IsNullOrEmpty(gatewayFp)) profile.GatewayFingerprint = gatewayFp;
                if (!string.IsNullOrEmpty(gatewayIp)) profile.GatewayIp = gatewayIp;
                if (!string.IsNullOrEmpty(subnet)) profile.Subnet = subnet;

                foreach (var c in candidates)
                {
                    if (string.IsNullOrEmpty(c.Mac)) continue;
                    string mac = NormalizeMac(c.Mac);
                    var rec = FindDevice(profile, mac);
                    if (rec is null)
                    {
                        rec = new DeviceRecord { Mac = mac };
                        profile.Devices.Add(rec);
                    }
                    rec.Mac = mac;
                    if (!string.IsNullOrEmpty(c.Name)) rec.Name = c.Name;
                    if (!string.IsNullOrEmpty(c.Vendor)) rec.Vendor = c.Vendor;
                    rec.Ip = c.Ip;
                    rec.Kind = (int)c.Kind;
                    rec.Medium = c.Medium;
                    rec.LastSeenUnix = nowUnix;
                    rec.MissCount = 0;
                    rec.IsSelf = c.IsSelf;
                    rec.IsGateway = c.IsGateway;
                    rec.Snmp ??= new SnmpSettings();
                }

                // Gateway name: freshly resolved name, else the stored device name/vendor.
                string gwName = gatewayName;
                if (string.IsNullOrEmpty(gwName) && !string.IsNullOrEmpty(profile.GatewayMac))
                    gwName = FindDevice(profile, profile.GatewayMac)?.Name ?? "";
                if (string.IsNullOrEmpty(gwName)) gwName = gatewayVendor;
                if (!string.IsNullOrEmpty(gwName)) profile.GatewayName = gwName;

                // The widget's own PC may be seen through several adapters on the same
                // network (e.g. Ethernet and Wi-Fi): keep only the online entry and
                // carry over its custom name / type / SNMP settings.
                var selfOnline = candidates.FirstOrDefault(c => c.IsSelf && !string.IsNullOrEmpty(c.Mac));
                if (selfOnline is not null)
                {
                    var selfRec = FindDevice(profile, selfOnline.Mac);
                    if (selfRec is not null)
                    {
                        foreach (var other in profile.Devices
                            .Where(d => d.IsSelf && !ReferenceEquals(d, selfRec))
                            .ToList())
                        {
                            if (string.IsNullOrEmpty(selfRec.CustomName) && !string.IsNullOrEmpty(other.CustomName))
                                selfRec.CustomName = other.CustomName;
                            if (selfRec.KindOverride < 0 && other.KindOverride >= 0)
                                selfRec.KindOverride = other.KindOverride;
                            if ((selfRec.Snmp is null || !selfRec.Snmp.Enabled) && other.Snmp is { Enabled: true })
                                selfRec.Snmp = other.Snmp;
                            profile.Devices.Remove(other);
                        }
                    }
                }

                // Online/offline notifications for devices the user enabled them for.
                if (!baseline)
                {
                    string profName = !string.IsNullOrEmpty(profile.Name)
                        ? profile.Name
                        : (!string.IsNullOrEmpty(profile.GatewayName) ? profile.GatewayName : profile.GatewayIp);
                    foreach (var rec in profile.Devices)
                    {
                        string mac = NormalizeMac(rec.Mac);
                        if (!IsRealMac(mac)) continue;
                        bool nowOnline = onlineMacs.Contains(mac);
                        bool wasOnline = _lastOnlineMacs.Contains(mac);
                        if (nowOnline == wasOnline) continue;
                        if (nowOnline && !rec.NotifyOnline) continue;
                        if (!nowOnline && !rec.NotifyOffline) continue;
                        string display = !string.IsNullOrEmpty(rec.CustomName)
                            ? rec.CustomName
                            : (!string.IsNullOrEmpty(rec.Name) ? rec.Name : rec.Vendor);
                        notifications.Add(new DeviceStatusNotification
                        {
                            Mac = mac,
                            Name = string.IsNullOrWhiteSpace(display) ? rec.Ip : display,
                            Ip = rec.Ip,
                            Online = nowOnline,
                            ProfileName = profName
                        });
                    }
                }
                _onlineStateProfileId = profileId;

                foreach (var rec in profile.Devices)
                {
                    if (onlineMacs.Contains(NormalizeMac(rec.Mac))) continue;
                    rec.MissCount++;
                }

                _lastOnlineMacs.Clear();
                foreach (string mac in onlineMacs) _lastOnlineMacs.Add(mac);

                if (string.IsNullOrEmpty(profile.Name) && _namePromptedIds.Add(profileId))
                {
                    promptName = true;
                    if (_resetSuggestions.Remove(profileId, out var previous) && !string.IsNullOrEmpty(previous))
                        suggested = previous;
                    else if (!string.IsNullOrEmpty(gatewayName))
                        suggested = gatewayName;
                    else if (!string.IsNullOrEmpty(gatewayVendor))
                        suggested = gatewayVendor;
                    else
                        suggested = "Network " + _profiles.Count;
                }
                profileInfo = ToProfileInfo(profile);
            }

            SaveRegistry();
            if (profileChanged && profileInfo is not null)
            {
                try { ProfileChanged?.Invoke(profileInfo); } catch { }
            }
            if (promptName && profileInfo is not null)
            {
                try
                {
                    NewProfileDetected?.Invoke(new NewProfileDetectedEventArgs
                    {
                        Profile = profileInfo,
                        SuggestedName = suggested
                    });
                }
                catch { }
            }
            foreach (var note in notifications)
            {
                try { DeviceStatusChanged?.Invoke(note); } catch { }
            }
            PublishOutput();
        }

        private void HandleNoNetwork()
        {
            lock (_lock)
            {
                _lastOnlineMacs.Clear();
                _onlineStateProfileId = "";
                var profile = GetProfile(_currentProfileId);
                if (profile is not null)
                    foreach (var rec in profile.Devices) rec.MissCount++;
            }
            SaveRegistry();
            PublishOutput();
        }

        private void PublishOutput()
        {
            var list = new List<NetworkDeviceInfo>();
            lock (_lock)
            {
                // Only the devices of the currently connected network profile are listed.
                var profile = GetProfile(_currentProfileId);
                if (profile is not null)
                {
                    foreach (var rec in profile.Devices)
                    {
                        bool online = _lastOnlineMacs.Contains(NormalizeMac(rec.Mac));
                        DeviceKind kind = rec.KindOverride >= 0 &&
                                          Enum.IsDefined(typeof(DeviceKind), rec.KindOverride)
                            ? (DeviceKind)rec.KindOverride
                            : (DeviceKind)rec.Kind;
                        if (!Enum.IsDefined(typeof(DeviceKind), kind)) kind = DeviceKind.Other;
                        string display = !string.IsNullOrEmpty(rec.CustomName)
                            ? rec.CustomName
                            : (!string.IsNullOrEmpty(rec.Name) ? rec.Name : rec.Vendor);

                        // Mark devices that also exist in other saved network profiles.
                        var otherProfiles = new List<string>();
                        if (IsRealMac(NormalizeMac(rec.Mac)))
                        {
                            foreach (var pair in _profiles)
                            {
                                if (string.Equals(pair.Key, _currentProfileId, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (FindDevice(pair.Value, rec.Mac) is null) continue;
                                string otherName = !string.IsNullOrEmpty(pair.Value.Name)
                                    ? pair.Value.Name
                                    : (!string.IsNullOrEmpty(pair.Value.GatewayName)
                                        ? pair.Value.GatewayName
                                        : pair.Value.GatewayIp);
                                if (!string.IsNullOrEmpty(otherName) &&
                                    !otherProfiles.Contains(otherName, StringComparer.OrdinalIgnoreCase))
                                    otherProfiles.Add(otherName);
                            }
                        }

                        list.Add(new NetworkDeviceInfo
                        {
                            Mac = rec.Mac,
                            Name = rec.Name,
                            CustomName = rec.CustomName,
                            DisplayName = display ?? "",
                            Ip = rec.Ip,
                            Kind = kind,
                            KindOverride = rec.KindOverride,
                            Medium = rec.Medium,
                            IsOnline = online,
                            IsSelf = online && rec.IsSelf,
                            IsGateway = online && rec.IsGateway,
                            Vendor = rec.Vendor,
                            Snmp = rec.Snmp ?? new SnmpSettings(),
                            HasSnmpData = _snmp.HasData(rec.Mac),
                            OtherProfiles = otherProfiles,
                            Color = rec.Color,
                            NotifyOnline = rec.NotifyOnline,
                            NotifyOffline = rec.NotifyOffline
                        });
                    }
                }
            }
            var ordered = list
                .OrderByDescending(d => d.IsOnline)
                .ThenBy(d => IpSortKey(d.Ip))
                .ToList();
            try { Updated?.Invoke(ordered); } catch { }
        }

        private static long IpSortKey(string ip)
        {
            return IPAddress.TryParse(ip, out var addr) ? ToUInt(addr) : uint.MaxValue;
        }

        private void LoadRegistry()
        {
            try
            {
                if (!File.Exists(RegistryPath)) return;
                var file = JsonSerializer.Deserialize<RegistryFile>(File.ReadAllText(RegistryPath));
                if (file is null) return;

                if (file.Version >= 3 && file.Profiles is { Count: > 0 })
                {
                    foreach (var src in file.Profiles)
                    {
                        if (src is null || string.IsNullOrEmpty(src.Id)) continue;
                        var clean = new ProfileRecord
                        {
                            Id = src.Id,
                            Name = src.Name ?? "",
                            GatewayMac = NormalizeMac(src.GatewayMac ?? ""),
                            GatewayFingerprint = src.GatewayFingerprint ?? "",
                            GatewayIp = src.GatewayIp ?? "",
                            GatewayName = src.GatewayName ?? "",
                            Subnet = src.Subnet ?? "",
                            FirstSeenUnix = src.FirstSeenUnix,
                            LastSeenUnix = src.LastSeenUnix
                        };
                        if (src.Devices is not null)
                        {
                            foreach (var rec in src.Devices)
                            {
                                if (rec is null || string.IsNullOrEmpty(rec.Mac)) continue;
                                rec.Mac = NormalizeMac(rec.Mac);
                                rec.MissCount = 0;
                                rec.Ip ??= "";
                                rec.Name ??= "";
                                rec.CustomName ??= "";
                                rec.Vendor ??= "";
                                rec.Medium ??= "lan";
                                rec.Snmp ??= new SnmpSettings();
                                var existing = FindDevice(clean, rec.Mac);
                                if (existing is null) clean.Devices.Add(rec);
                                else MergeDeviceRecord(existing, rec);
                                if (!string.IsNullOrEmpty(rec.Vendor)) _vendorCache[rec.Mac] = rec.Vendor;
                            }
                        }
                        _profiles[clean.Id] = clean;
                        if (!string.IsNullOrEmpty(clean.Name)) _namePromptedIds.Add(clean.Id);
                    }
                    _currentProfileId = !string.IsNullOrEmpty(file.CurrentProfileId) &&
                                        _profiles.ContainsKey(file.CurrentProfileId)
                        ? file.CurrentProfileId
                        : _profiles.Values.OrderByDescending(p => p.LastSeenUnix).First().Id;
                }
                else if (file.Networks is { Count: > 0 })
                {
                    // v2 registry (networks keyed by "gw:<gateway MAC>") -> v3 profiles.
                    var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int n = 0;
                    foreach (var net in file.Networks)
                    {
                        if (net is null || string.IsNullOrEmpty(net.Key)) continue;
                        n++;
                        string mac = NormalizeMac(net.GatewayMac ?? "");
                        if (!IsRealMac(mac) && net.Key.StartsWith("gw:", StringComparison.OrdinalIgnoreCase))
                        {
                            string fromKey = NormalizeMac(net.Key[3..]);
                            if (IsRealMac(fromKey)) mac = fromKey;
                        }
                        string id = IsRealMac(mac)
                            ? "mac:" + mac
                            : "fp:" + ShortHash($"{net.Key}|{net.GatewayIp}|{net.Subnet}");
                        string name = !string.IsNullOrEmpty(net.GatewayName)
                            ? net.GatewayName!
                            : $"Network {n}";
                        var clean = new ProfileRecord
                        {
                            Id = id,
                            Name = name,
                            GatewayMac = IsRealMac(mac) ? mac : "",
                            GatewayFingerprint = IsRealMac(mac) ? "" : id[3..],
                            GatewayIp = net.GatewayIp ?? "",
                            GatewayName = net.GatewayName ?? "",
                            Subnet = net.Subnet ?? "",
                            FirstSeenUnix = net.FirstSeenUnix,
                            LastSeenUnix = net.LastSeenUnix
                        };
                        if (net.Devices is not null)
                        {
                            foreach (var rec in net.Devices)
                            {
                                if (rec is null || string.IsNullOrEmpty(rec.Mac)) continue;
                                rec.Mac = NormalizeMac(rec.Mac);
                                rec.MissCount = 0;
                                rec.Ip ??= "";
                                rec.Name ??= "";
                                rec.CustomName ??= "";
                                rec.Vendor ??= "";
                                rec.Medium ??= "lan";
                                rec.Snmp ??= new SnmpSettings();
                                var existing = FindDevice(clean, rec.Mac);
                                if (existing is null) clean.Devices.Add(rec);
                                else MergeDeviceRecord(existing, rec);
                                if (!string.IsNullOrEmpty(rec.Vendor)) _vendorCache[rec.Mac] = rec.Vendor;
                            }
                        }
                        _profiles[clean.Id] = clean;
                        _namePromptedIds.Add(clean.Id);
                        idMap[net.Key] = clean.Id;
                    }
                    if (!string.IsNullOrEmpty(file.CurrentNetworkKey) &&
                        idMap.TryGetValue(file.CurrentNetworkKey, out var mappedId))
                        _currentProfileId = mappedId;
                    else if (_profiles.Count > 0)
                        _currentProfileId = _profiles.Values.OrderByDescending(p => p.LastSeenUnix).First().Id;
                }
                else if (file.Devices is { Count: > 0 })
                {
                    // v1 flat registry: its devices are attached to the first profile
                    // detected after this upgrade.
                    _legacyDevices = new List<DeviceRecord>();
                    foreach (var rec in file.Devices)
                    {
                        if (rec is null || string.IsNullOrEmpty(rec.Mac)) continue;
                        rec.Mac = NormalizeMac(rec.Mac);
                        rec.MissCount = 0;
                        rec.Ip ??= "";
                        rec.Name ??= "";
                        rec.CustomName ??= "";
                        rec.Vendor ??= "";
                        rec.Medium ??= "lan";
                        rec.Snmp ??= new SnmpSettings();
                        _legacyDevices.Add(rec);
                        if (!string.IsNullOrEmpty(rec.Vendor)) _vendorCache[rec.Mac] = rec.Vendor;
                    }
                }
            }
            catch { }
        }

        private void SaveRegistry()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string json;
                lock (_lock)
                {
                    var file = new RegistryFile
                    {
                        Version = 3,
                        CurrentProfileId = _currentProfileId,
                        Profiles = _profiles.Values
                            .OrderBy(p => p.FirstSeenUnix)
                            .Select(p => new ProfileRecord
                            {
                                Id = p.Id,
                                Name = p.Name,
                                GatewayMac = p.GatewayMac,
                                GatewayFingerprint = p.GatewayFingerprint,
                                GatewayIp = p.GatewayIp,
                                GatewayName = p.GatewayName,
                                Subnet = p.Subnet,
                                FirstSeenUnix = p.FirstSeenUnix,
                                LastSeenUnix = p.LastSeenUnix,
                                Devices = p.Devices
                                    .OrderBy(d => d.Mac, StringComparer.OrdinalIgnoreCase)
                                    .ToList()
                            })
                            .ToList()
                    };
                    json = JsonSerializer.Serialize(file);
                }
                string tmp = RegistryPath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, RegistryPath, true);
            }
            catch { }
        }

        // ---------- network helpers ----------

        private static uint ToUInt(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        private static IPAddress FromUInt(uint value) => new(new byte[]
        {
            (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
        });

        private static int MaskToPrefix(IPAddress? mask)
        {
            if (mask is null) return 24;
            int bits = 0;
            foreach (byte b in mask.GetAddressBytes())
            {
                byte v = b;
                while (v != 0)
                {
                    bits += v & 1;
                    v >>= 1;
                }
            }
            return bits;
        }

        private static List<string> BuildHostList(IPAddress localIp, int prefix, int maxHosts)
        {
            uint ip = ToUInt(localIp);
            if (prefix < 8) prefix = 8;
            if (prefix > 30) prefix = 30;
            uint mask = 0xFFFFFFFFu << (32 - prefix);
            uint network = ip & mask;
            uint broadcast = network | ~mask;

            if ((broadcast - network - 1) > maxHosts)
            {
                mask = 0xFFFFFF00u; // fall back to the local /24
                network = ip & mask;
                broadcast = network | 0xFFu;
            }

            var list = new List<string>();
            for (uint h = network + 1; h < broadcast; h++)
            {
                if (h == ip) continue;
                list.Add(FromUInt(h).ToString());
            }
            return list;
        }

        private static int GetInterfaceIndex(NetworkInterface ni)
        {
            try { return ni.GetIPProperties().GetIPv4Properties()?.Index ?? -1; }
            catch { return -1; }
        }

        private static string FormatMac(PhysicalAddress? address)
        {
            byte[]? bytes = address?.GetAddressBytes();
            if (bytes is null || bytes.Length < 6) return "";
            bool allZero = bytes.Take(6).All(b => b == 0);
            if (allZero) return "";
            return string.Join(":", bytes.Take(6).Select(b => b.ToString("X2")));
        }

        private static bool IsValidUnicastMac(string mac)
        {
            if (mac.Length != 17) return false;
            string[] parts = mac.Split(':');
            if (parts.Length != 6) return false;
            if (!byte.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out byte first))
                return false;
            if ((first & 0x01) != 0) return false; // multicast
            bool allZero = true;
            foreach (string p in parts)
            {
                if (!byte.TryParse(p, System.Globalization.NumberStyles.HexNumber, null, out byte b))
                    return false;
                if (b != 0) allZero = false;
            }
            return !allZero;
        }

        private static bool IsRealMac(string mac) => mac.Length == 17 && mac.Count(c => c == ':') == 5;

        private static bool IsLocallyAdministeredMac(string mac)
        {
            if (!IsRealMac(mac)) return false;
            if (!byte.TryParse(mac[..2], System.Globalization.NumberStyles.HexNumber, null, out byte first))
                return false;
            return (first & 0x02) != 0;
        }

        // ---------- ARP ----------

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_IPNETROW
        {
            public uint dwIndex;
            public uint dwPhysAddrLen;
            public byte b0, b1, b2, b3, b4, b5, b6, b7;
            public uint dwAddr;
            public uint dwType;
        }

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, bool bOrder);

        [DllImport("iphlpapi.dll")]
        private static extern uint SendARP(uint destIp, uint srcIp, byte[] macAddr, ref uint phyAddrLen);

        private static Dictionary<string, string> ReadArpTable()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int size = 0;
            GetIpNetTable(IntPtr.Zero, ref size, false);
            if (size <= 0) return result;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIpNetTable(buffer, ref size, false) != 0) return result;
                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf<MIB_IPNETROW>();
                IntPtr ptr = IntPtr.Add(buffer, sizeof(uint));
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_IPNETROW>(ptr);
                    ptr = IntPtr.Add(ptr, rowSize);
                    if (row.dwPhysAddrLen < 6) continue;
                    if (row.dwType != 3 && row.dwType != 4) continue; // dynamic / static
                    byte[] ipBytes = BitConverter.GetBytes(row.dwAddr);
                    string ip = $"{ipBytes[0]}.{ipBytes[1]}.{ipBytes[2]}.{ipBytes[3]}";
                    string mac = $"{row.b0:X2}:{row.b1:X2}:{row.b2:X2}:{row.b3:X2}:{row.b4:X2}:{row.b5:X2}";
                    result[ip] = mac;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return result;
        }

        private static void TrySendArp(string ip)
        {
            try
            {
                if (!IPAddress.TryParse(ip, out var addr)) return;
                uint dest = BitConverter.ToUInt32(addr.GetAddressBytes(), 0);
                byte[] mac = new byte[6];
                uint len = 6;
                SendARP(dest, 0, mac, ref len);
            }
            catch { }
        }

        private static string SendArpMac(string ip)
        {
            try
            {
                if (!IPAddress.TryParse(ip, out var addr)) return "";
                uint dest = BitConverter.ToUInt32(addr.GetAddressBytes(), 0);
                byte[] mac = new byte[6];
                uint len = 6;
                if (SendARP(dest, 0, mac, ref len) != 0 || len < 6) return "";
                return string.Join(":", mac.Take(6).Select(b => b.ToString("X2")));
            }
            catch
            {
                return "";
            }
        }

        // ---------- names ----------

        private static async Task<string> ReverseDnsAsync(string ip, CancellationToken ct)
        {
            try
            {
                var entry = await Dns.GetHostEntryAsync(ip)
                    .WaitAsync(TimeSpan.FromMilliseconds(600), ct).ConfigureAwait(false);
                return entry.HostName ?? "";
            }
            catch
            {
                return "";
            }
        }

        // ---------- direct DNS PTR query (fast, own timeout) ----------

        private static byte[] BuildDnsPtrQuery(string ip)
        {
            var bytes = new List<byte>
            {
                0x1A, 0x2B, 0x01, 0x00, // ID, flags: recursion desired
                0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            };
            if (IPAddress.TryParse(ip, out var addr))
            {
                byte[] parts = addr.GetAddressBytes();
                for (int i = 3; i >= 0; i--)
                {
                    string label = parts[i].ToString();
                    bytes.Add((byte)label.Length);
                    bytes.AddRange(Encoding.ASCII.GetBytes(label));
                }
                foreach (string label in new[] { "in-addr", "arpa" })
                {
                    bytes.Add((byte)label.Length);
                    bytes.AddRange(Encoding.ASCII.GetBytes(label));
                }
            }
            bytes.Add(0x00);
            bytes.Add(0x00); bytes.Add(0x0C); // PTR
            bytes.Add(0x00); bytes.Add(0x01); // IN
            return bytes.ToArray();
        }

        private static async Task<string> DnsPtrQueryAsync(
            string ip, IReadOnlyList<IPAddress> dnsServers, CancellationToken ct)
        {
            foreach (var server in dnsServers)
            {
                try
                {
                    using var udp = new UdpClient();
                    var endpoint = new IPEndPoint(server, 53);
                    byte[] query = BuildDnsPtrQuery(ip);
                    await udp.SendAsync(query, query.Length, endpoint).WaitAsync(ct).ConfigureAwait(false);
                    var received = await udp.ReceiveAsync()
                        .WaitAsync(TimeSpan.FromMilliseconds(700), ct).ConfigureAwait(false);
                    string name = ParseDnsPtrResponse(received.Buffer, received.Buffer.Length);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch { }
            }
            return "";
        }

        private static string ParseDnsPtrResponse(byte[] data, int length)
        {
            try
            {
                if (length < 12) return "";
                int qd = (data[4] << 8) | data[5];
                int an = (data[6] << 8) | data[7];
                int offset = 12;
                for (int i = 0; i < qd; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    offset += 4;
                }
                for (int i = 0; i < an; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    if (offset + 10 > length) return "";
                    int type = (data[offset] << 8) | data[offset + 1];
                    int rdLength = (data[offset + 8] << 8) | data[offset + 9];
                    offset += 10;
                    if (offset + rdLength > length) return "";
                    if (type == 12)
                    {
                        string name = ReadDnsName(data, offset);
                        if (!string.IsNullOrEmpty(name)) return name;
                    }
                    offset += rdLength;
                }
            }
            catch { }
            return "";
        }

        private static string CleanHostName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().TrimEnd('.');
            if (s.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) s = s[..^6];
            int dot = s.IndexOf('.');
            if (dot > 0) s = s[..dot];
            s = s.Trim();
            if (s.Length == 0 || s.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
                IPAddress.TryParse(s, out _))
                return "";
            return s;
        }

        private static byte[] BuildNbstatQuery()
        {
            // NetBIOS first-level encoding of the wildcard name "*" followed by
            // 15 null bytes: 0x20, "CK" (0x2A), then 30 x 'A' (0x00), terminator.
            var list = new List<byte>
            {
                0x12, 0x34, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x20, (byte)'C', (byte)'K'
            };
            for (int i = 0; i < 30; i++) list.Add(0x41);
            list.Add(0x00);
            list.Add(0x00); list.Add(0x21); // NBSTAT
            list.Add(0x00); list.Add(0x01); // IN
            return list.ToArray();
        }

        private static async Task<string> QueryNetBiosNameAsync(string ip, CancellationToken ct)
        {
            try
            {
                if (!IPAddress.TryParse(ip, out var addr)) return "";
                using var udp = new UdpClient();
                var endpoint = new IPEndPoint(addr, 137);
                byte[] query = BuildNbstatQuery();
                await udp.SendAsync(query, query.Length, endpoint).WaitAsync(ct).ConfigureAwait(false);
                var received = await udp.ReceiveAsync()
                    .WaitAsync(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
                return ParseNbstatResponse(received.Buffer);
            }
            catch
            {
                return "";
            }
        }

        private static string ParseNbstatResponse(byte[] data)
        {
            try
            {
                if (data.Length < 12) return "";
                int qd = (data[4] << 8) | data[5];
                int an = (data[6] << 8) | data[7];
                int offset = 12;
                for (int i = 0; i < qd; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    offset += 4;
                }
                string fallback = "";
                for (int i = 0; i < an; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    if (offset + 10 > data.Length) return "";
                    int type = (data[offset] << 8) | data[offset + 1];
                    int rdLength = (data[offset + 8] << 8) | data[offset + 9];
                    offset += 10;
                    if (offset + rdLength > data.Length) return "";
                    if (type == 0x0021 && rdLength >= 1)
                    {
                        int numNames = data[offset];
                        int p = offset + 1;
                        for (int n = 0; n < numNames && p + 18 <= offset + rdLength; n++, p += 18)
                        {
                            string name = Encoding.ASCII.GetString(data, p, 15).TrimEnd('\0', ' ');
                            byte suffix = data[p + 15];
                            ushort flags = (ushort)((data[p + 16] << 8) | data[p + 17]);
                            bool group = (flags & 0x8000) != 0;
                            if (name.Length == 0 || group) continue;
                            if (suffix == 0x00) return name;
                            if (fallback.Length == 0) fallback = name;
                        }
                    }
                    offset += rdLength;
                    if (fallback.Length > 0 && type == 0x0021) return fallback;
                }
                return fallback;
            }
            catch
            {
                return "";
            }
        }

        private static bool SkipDnsName(byte[] data, ref int offset)
        {
            int guard = 0;
            while (offset < data.Length && guard++ < 128)
            {
                int len = data[offset];
                if (len == 0)
                {
                    offset++;
                    return true;
                }
                if ((len & 0xC0) == 0xC0)
                {
                    offset += 2;
                    return true;
                }
                offset += 1 + len;
            }
            return false;
        }

        // ---------- mDNS reverse lookup ----------

        private static bool IsPrivateAddress(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 127) return true;
            return false;
        }

        private static byte[] BuildPtrQuery(List<string> ips, bool quBit)
        {
            var bytes = new List<byte>
            {
                0x00, 0x00, 0x00, 0x00,
                (byte)(ips.Count >> 8), (byte)(ips.Count & 0xFF),
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            };
            foreach (string ip in ips)
            {
                if (!IPAddress.TryParse(ip, out var addr)) continue;
                byte[] parts = addr.GetAddressBytes();
                for (int i = 3; i >= 0; i--)
                {
                    string label = parts[i].ToString();
                    bytes.Add((byte)label.Length);
                    bytes.AddRange(Encoding.ASCII.GetBytes(label));
                }
                foreach (string label in new[] { "in-addr", "arpa" })
                {
                    bytes.Add((byte)label.Length);
                    bytes.AddRange(Encoding.ASCII.GetBytes(label));
                }
                bytes.Add(0);
                bytes.Add(0x00); bytes.Add(0x0C); // PTR
                bytes.Add((byte)(quBit ? 0x80 : 0x00)); bytes.Add(0x01); // QU + IN or IN
            }
            return bytes.ToArray();
        }

        private static async Task<Dictionary<string, string>> ResolveMdnsAsync(
            List<string> ips, CancellationToken ct)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ips.Count == 0) return result;
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                var target = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);

                for (int off = 0; off < ips.Count; off += 16)
                {
                    var chunk = ips.Skip(off).Take(16).ToList();
                    byte[] packet = BuildPtrQuery(chunk, quBit: true);
                    await socket.SendToAsync(packet, SocketFlags.None, target, ct).ConfigureAwait(false);
                }

                var deadline = DateTime.UtcNow.AddMilliseconds(1000);
                byte[] buffer = new byte[4096];
                while (DateTime.UtcNow < deadline)
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero) break;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(remaining);
                    try
                    {
                        var received = await socket.ReceiveFromAsync(
                            new ArraySegment<byte>(buffer), SocketFlags.None,
                            new IPEndPoint(IPAddress.Any, 0), timeout.Token).ConfigureAwait(false);
                        string responder = received.RemoteEndPoint is IPEndPoint ep
                            ? ep.Address.ToString()
                            : "";
                        string name = ParseMdnsPtrResponse(buffer, received.ReceivedBytes);
                        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(responder) &&
                            !result.ContainsKey(responder))
                        {
                            result[responder] = name;
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { }
                }
            }
            catch { }
            return result;
        }

        private static async Task<Dictionary<string, string>> ResolveLlnmrAsync(
            List<string> ips, CancellationToken ct)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ips.Count == 0) return result;
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                var target = new IPEndPoint(IPAddress.Parse("224.0.0.252"), 5355);

                for (int off = 0; off < ips.Count; off += 16)
                {
                    var chunk = ips.Skip(off).Take(16).ToList();
                    byte[] packet = BuildPtrQuery(chunk, quBit: false);
                    await socket.SendToAsync(packet, SocketFlags.None, target, ct).ConfigureAwait(false);
                }

                var deadline = DateTime.UtcNow.AddMilliseconds(700);
                byte[] buffer = new byte[4096];
                while (DateTime.UtcNow < deadline)
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero) break;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(remaining);
                    try
                    {
                        var received = await socket.ReceiveFromAsync(
                            new ArraySegment<byte>(buffer), SocketFlags.None,
                            new IPEndPoint(IPAddress.Any, 0), timeout.Token).ConfigureAwait(false);
                        string responder = received.RemoteEndPoint is IPEndPoint ep
                            ? ep.Address.ToString()
                            : "";
                        string name = ParseMdnsPtrResponse(buffer, received.ReceivedBytes);
                        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(responder) &&
                            !result.ContainsKey(responder))
                        {
                            result[responder] = name;
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { }
                }
            }
            catch { }
            return result;
        }

        private static string ParseMdnsPtrResponse(byte[] data, int length)
        {
            try
            {
                if (length < 12) return "";
                int qd = (data[4] << 8) | data[5];
                int an = (data[6] << 8) | data[7];
                int offset = 12;
                for (int i = 0; i < qd; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    offset += 4;
                }
                for (int i = 0; i < an; i++)
                {
                    if (!SkipDnsName(data, ref offset)) return "";
                    if (offset + 10 > length) return "";
                    int type = (data[offset] << 8) | data[offset + 1];
                    int rdLength = (data[offset + 8] << 8) | data[offset + 9];
                    offset += 10;
                    if (offset + rdLength > length) return "";
                    if (type == 12) // PTR
                    {
                        string name = ReadDnsName(data, offset);
                        if (!string.IsNullOrEmpty(name)) return name;
                    }
                    offset += rdLength;
                }
            }
            catch { }
            return "";
        }

        private static string ReadDnsName(byte[] data, int offset)
        {
            var builder = new StringBuilder();
            int guard = 0;
            int pos = offset;
            bool jumped = false;
            while (pos < data.Length && guard++ < 128)
            {
                int len = data[pos];
                if (len == 0) break;
                if ((len & 0xC0) == 0xC0)
                {
                    if (pos + 1 >= data.Length) break;
                    int pointer = ((len & 0x3F) << 8) | data[pos + 1];
                    if (!jumped) offset = pos + 2;
                    jumped = true;
                    pos = pointer;
                    continue;
                }
                pos++;
                if (pos + len > data.Length) break;
                if (builder.Length > 0) builder.Append('.');
                builder.Append(Encoding.ASCII.GetString(data, pos, len));
                pos += len;
                if (jumped) { /* keep following within pointer chain */ }
            }
            return builder.ToString();
        }

        // ---------- vendor ----------

        private static readonly string[] MobileVendorKeywords =
        {
            "samsung", "xiaomi", "huawei", "oppo", "vivo", "oneplus", "realme",
            "motorola", "google", "sony", "lg electronics", "honor", "tecno",
            "infinix", "itel", "nothing", "meizu", "zte", "nokia", "tcl", "apple"
        };

        private static readonly string[] PcVendorKeywords =
        {
            "dell", "hewlett", "hp inc", "lenovo", "asus", "acer", "msi",
            "micro-star", "gigabyte", "intel", "microsoft", "razer", "apple"
        };

        private static readonly string[] ApVendorKeywords =
        {
            "ubiquiti", "aruba", "ruckus", "cambium", "meraki", "extreme networks",
            "aerohive", "tp-link", "tenda", "totolink", "linksys", "belkin"
        };

        private static readonly string[] SwitchVendorKeywords =
        {
            "cisco", "netgear", "d-link", "mikrotik", "zyxel", "h3c", "ruijie",
            "juniper", "huawei"
        };

        private async Task ResolveVendorsAsync(List<Candidate> candidates)
        {
            var pending = new List<Candidate>();
            foreach (var c in candidates)
            {
                if (c.IsSelf) { c.Vendor = ""; continue; }
                if (!IsRealMac(c.Mac)) continue;
                if (_vendorCache.TryGetValue(c.Mac, out string? cached))
                {
                    c.Vendor = cached;
                    continue;
                }
                if (IsLocallyAdministeredMac(c.Mac)) continue;
                pending.Add(c);
            }
            if (pending.Count == 0 || DateTime.UtcNow < _vendorBlockedUntilUtc) return;

            var gate = new SemaphoreSlim(6);
            int blocked = 0;
            var tasks = pending.Select(async c =>
            {
                await gate.WaitAsync(_cts.Token).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref blocked) != 0) return;
                    string url = $"https://api.maclookup.app/v2/macs/{Uri.EscapeDataString(c.Mac)}";
                    using var resp = await VendorHttp.GetAsync(url, _cts.Token).ConfigureAwait(false);
                    if ((int)resp.StatusCode == 429)
                    {
                        Interlocked.Exchange(ref blocked, 1);
                        _vendorBlockedUntilUtc = DateTime.UtcNow.AddMinutes(10);
                        return;
                    }
                    if (!resp.IsSuccessStatusCode) return;
                    string json = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    string company = root.TryGetProperty("company", out var comp) &&
                                     comp.ValueKind == JsonValueKind.String
                        ? (comp.GetString() ?? "").Trim()
                        : "";
                    _vendorCache[c.Mac] = company;
                    c.Vendor = company;
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // API unreachable: don't slow down every device of this scan.
                    Interlocked.Exchange(ref blocked, 1);
                    _vendorBlockedUntilUtc = DateTime.UtcNow.AddMinutes(2);
                }
                finally
                {
                    try { gate.Release(); } catch { }
                }
            }).ToList();
            try { await Task.WhenAll(tasks).ConfigureAwait(false); }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { throw; }
            catch { }
        }

        // ---------- port probe ----------

        private static readonly int[] ProbePorts =
        {
            80, 139, 443, 445, 3389, 9100, 62078
        };

        private static async Task ProbePortsAsync(List<Candidate> candidates, CancellationToken ct)
        {
            var gate = new SemaphoreSlim(48);
            var tasks = new List<Task>();
            foreach (var c in candidates)
            {
                if (!IPAddress.TryParse(c.Ip, out var addr)) continue;
                foreach (int port in ProbePorts)
                {
                    await gate.WaitAsync(ct).ConfigureAwait(false);
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            cts.CancelAfter(220);
                            using var client = new TcpClient();
                            await client.ConnectAsync(addr, port, cts.Token).ConfigureAwait(false);
                            lock (c.OpenPorts) c.OpenPorts.Add(port);
                        }
                        catch { }
                        finally
                        {
                            try { gate.Release(); } catch { }
                        }
                    }, ct));
                }
            }
            try { await Task.WhenAll(tasks).ConfigureAwait(false); }
            catch { }
        }

        // ---------- classification ----------

        private static readonly string[] MobileNameKeywords =
        {
            "iphone", "ipod", "android", "galaxy", "redmi", "xiaomi", "poco",
            "huawei", "honor", "oppo", "vivo", "oneplus", "realme", "pixel", "moto",
            "sm-", "tecno", "infinix", "itel"
        };

        private static readonly string[] TabletNameKeywords =
        {
            "ipad", "tablet", "tab-", "tab_", "sm-t", "lenovo tab", "galaxy tab"
        };

        private static readonly string[] LaptopNameKeywords =
        {
            "laptop", "macbook", "notebook", "thinkpad", "ideapad", "elitebook", "latitude"
        };

        private static readonly string[] DesktopNameKeywords =
        {
            "desktop", "pc-", "pc_", "windows", "win-", "imac", "surface", "workstation"
        };

        private static readonly string[] ApNameKeywords =
        {
            "access point", "accesspoint", "unifi", "omada", "wifi-ap", "repeater",
            "extender", "wireless", "wlan"
        };

        private static readonly string[] TvNameKeywords =
        {
            "smarttv", "smart-tv", "smart_tv", "androidtv", "android-tv", "googletv",
            "appletv", "apple-tv", "firetv", "fire-tv", "samsungtv", "samsung-tv",
            "webostv", "webos", "bravia", "chromecast", "roku", "vizio", "hisense",
            "skyworth", "changhong", "konka"
        };

        private static readonly string[] TvVendorKeywords =
        {
            "vizio", "roku", "hisense", "skyworth", "changhong", "konka", "vestel", "tcl"
        };

        private static readonly string[] MiniPcNameKeywords =
        {
            "minipc", "mini-pc", "mini_pc", "mini pc", "macmini", "mac-mini", "mac mini",
            "beelink", "minisforum", "geekom", "acemagic", "chatreey", "topton",
            "optiplex micro", "thinkcentre", "elite mini", "brix", "nuc"
        };

        private static readonly string[] MiniPcVendorKeywords =
        {
            "beelink", "minisforum", "geekom", "acemagic", "chatreey", "topton", "zotac"
        };

        private static readonly string[] RouterNameKeywords =
        {
            "archer", "deco", "orbi", "nighthawk", "router", "gateway", "fritz",
            "speedport", "airties", "keenetic"
        };

        private static readonly string[] PrinterVendorKeywords =
        {
            "ricoh", "canon", "epson", "brother", "xerox", "kyocera", "lexmark",
            "zebra", "oki data"
        };

        private static bool ContainsToken(string text, string token)
        {
            int index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                bool startOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
                int end = index + token.Length;
                bool endOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                if (startOk && endOk) return true;
                index += token.Length;
            }
            return false;
        }

        private static DeviceKind Classify(Candidate c)
        {
            if (c.IsGateway) return DeviceKind.Router;
            if (c.IsSelf) return c.SelfIsLaptop ? DeviceKind.Laptop : DeviceKind.Desktop;

            string name = c.Name.ToLowerInvariant();
            string vendor = c.Vendor.ToLowerInvariant();

            // Printers and other office devices.
            if (c.OpenPorts.Contains(9100) || name.Contains("printer") ||
                PrinterVendorKeywords.Any(vendor.Contains))
                return DeviceKind.NetworkPrinter;

            if (name.Contains("switch")) return DeviceKind.Switch;
            if (RouterNameKeywords.Any(name.Contains)) return DeviceKind.Router;
            if (ApNameKeywords.Any(name.Contains) || ContainsToken(name, "ap") || ContainsToken(name, "wap"))
                return DeviceKind.WirelessAp;
            if (TvNameKeywords.Any(name.Contains) || ContainsToken(name, "tv")) return DeviceKind.Tv;
            if (MiniPcNameKeywords.Any(name.Contains)) return DeviceKind.MiniPc;
            if (TabletNameKeywords.Any(name.Contains)) return DeviceKind.Tablet;
            if (MobileNameKeywords.Any(name.Contains)) return DeviceKind.Mobile;
            if (LaptopNameKeywords.Any(name.Contains)) return DeviceKind.Laptop;
            if (DesktopNameKeywords.Any(name.Contains)) return DeviceKind.Desktop;

            if (c.OpenPorts.Contains(62078)) return DeviceKind.Mobile; // iPhone/iPad lockdown port
            if (c.OpenPorts.Contains(3389)) return DeviceKind.Desktop; // Windows Remote Desktop

            // Network-equipment vendors (checked before the generic SMB ports,
            // which many routers also expose for USB sharing).
            if (!string.IsNullOrEmpty(vendor))
            {
                if (vendor.Contains("ubiquiti") || vendor.Contains("aruba") ||
                    vendor.Contains("ruckus") || vendor.Contains("cambium") ||
                    vendor.Contains("meraki") || vendor.Contains("extreme networks") ||
                    vendor.Contains("aerohive") || vendor.Contains("tp-link") ||
                    vendor.Contains("tenda") || vendor.Contains("totolink") ||
                    vendor.Contains("linksys") || vendor.Contains("belkin"))
                    return DeviceKind.WirelessAp;

                if (vendor.Contains("cisco") || vendor.Contains("netgear") ||
                    vendor.Contains("d-link") || vendor.Contains("mikrotik") ||
                    vendor.Contains("zyxel") || vendor.Contains("h3c") ||
                    vendor.Contains("ruijie") || vendor.Contains("juniper"))
                    return DeviceKind.Switch;
            }

            // Smart TVs: casting/remote ports (Roku ECP, LG webOS, Chromecast/Google TV, AirPlay).
            if (c.OpenPorts.Contains(8060) || c.OpenPorts.Contains(55000) ||
                c.OpenPorts.Contains(8009) || c.OpenPorts.Contains(7000))
                return DeviceKind.Tv;

            if (TvVendorKeywords.Any(vendor.Contains)) return DeviceKind.Tv;
            if (MiniPcVendorKeywords.Any(vendor.Contains)) return DeviceKind.MiniPc;

            if (c.OpenPorts.Contains(445) || c.OpenPorts.Contains(139))
                return DeviceKind.Desktop; // Windows file sharing

            if (!string.IsNullOrEmpty(vendor))
            {
                if (vendor.Contains("apple"))
                {
                    return (c.Ttl > 64 && c.Ttl <= 128) ? DeviceKind.Desktop : DeviceKind.Mobile;
                }
                if (MobileVendorKeywords.Any(vendor.Contains)) return DeviceKind.Mobile;
                if (PcVendorKeywords.Any(vendor.Contains)) return DeviceKind.Desktop;
            }

            // Windows hosts typically reply to ping with TTL 128 (Linux/Android/embedded: 64).
            if (c.Ttl > 64 && c.Ttl <= 128) return DeviceKind.Desktop;
            return DeviceKind.Other;
        }

        private static string MediumFor(Candidate c)
        {
            if (c.IsSelf) return c.SelfIsWifi ? "wifi" : "ethernet";
            return c.Kind switch
            {
                DeviceKind.Router => "both",
                DeviceKind.Mobile => "wifi",
                DeviceKind.Tablet => "wifi",
                DeviceKind.WirelessAp => "wifi",
                DeviceKind.Switch => "ethernet",
                _ => "lan"
            };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        private static bool HasBattery()
        {
            try
            {
                if (!GetSystemPowerStatus(out var status)) return false;
                // BatteryFlag: 128 = no system battery, 255 = unknown.
                return status.BatteryFlag != 128 && status.BatteryFlag != 255;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try { _scanSignal.Release(); } catch { }
            try { SaveRegistry(); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }
}
