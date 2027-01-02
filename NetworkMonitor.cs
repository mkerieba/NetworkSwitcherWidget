using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    public sealed class NetworkMonitor : IDisposable
    {
        private NetworkInterface? _selected;
        private readonly Dictionary<int, (long Rx, long Tx, DateTime At)> _baselines = new();
        private readonly CancellationTokenSource _cts = new();

        public event Action<NetworkSnapshot>? SnapshotUpdated;

        public void Start()
        {
            Task.Run(async () =>
            {
                try
                {
                    while (!_cts.IsCancellationRequested)
                    {
                        var snap = Sample();
                        SnapshotUpdated?.Invoke(snap);
                        await Task.Delay(1000, _cts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
            });
        }

        public void SelectInterface(NetworkInterface? ni)
        {
            _selected = ni;
        }

        public NetworkInterface? SelectedInterface => _selected;

        public static List<NetworkDevice> GetAllDevices()
        {
            var list = new List<NetworkDevice>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                list.Add(new NetworkDevice
                {
                    Name = ni.Name,
                    Description = ni.Description,
                    Type = ni.NetworkInterfaceType.ToString(),
                    IsOnline = ni.OperationalStatus == OperationalStatus.Up,
                    Index = GetInterfaceIndex(ni)
                });
            }
            return list.OrderByDescending(d => d.IsOnline).ThenBy(d => d.Name).ToList();
        }

        public static NetworkInterface? FindByName(string name)
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly string[] VirtualAdapterKeywords =
        {
            "vpn", "virtual", "vethernet", "hyper-v", "wsl", "loopback", "tap ", "tap-",
            "tun ", "wireguard", "tailscale", "zerotier", "hamachi", "radmin", "vmware",
            "virtualbox", "vbox", "bluetooth", "teredo", "isatap", "pseudo"
        };

        /// <summary>VPN / virtual / tunnel adapters that are not real LAN or Wi-Fi networks.</summary>
        public static bool IsVirtualAdapter(NetworkInterface ni)
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Ppp) return true;
            string text = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            foreach (string keyword in VirtualAdapterKeywords)
                if (text.Contains(keyword, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// The network card Windows actually routes internet traffic through:
        /// asks the routing table for the best interface towards the internet
        /// (8.8.8.8), so VPN/virtual/WiFi cards that are up but not carrying
        /// internet traffic are not picked by mistake.
        /// </summary>
        public static NetworkInterface? FindInternetInterface()
        {
            try
            {
                // sockaddr_in towards 8.8.8.8: family AF_INET (2), port 0, address.
                byte[] sa = new byte[16];
                sa[0] = (byte)((int)AddressFamily.InterNetwork & 0xFF);
                sa[1] = 0;
                sa[4] = 8; sa[5] = 8; sa[6] = 8; sa[7] = 8;

                if (GetBestInterfaceEx(sa, out uint bestIndex) == 0)
                {
                    var match = NetworkInterface.GetAllNetworkInterfaces()
                        .FirstOrDefault(n =>
                            n.OperationalStatus == OperationalStatus.Up &&
                            !IsVirtualAdapter(n) &&
                            GetInterfaceIndex(n) == (int)bestIndex);
                    if (match is not null) return match;
                }
            }
            catch { }
            return null;
        }

        [DllImport("iphlpapi.dll")]
        private static extern uint GetBestInterfaceEx(byte[] pDestAddr, out uint pdwBestIfIndex);

        public static NetworkInterface? FindActiveInterface()
        {
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n =>
                    n.OperationalStatus == OperationalStatus.Up &&
                    !IsVirtualAdapter(n))
                .ToList();

            // 1. The interface holding the lowest-metric default route.
            int bestRouteIndex = RouteReader.GetBestDefaultRouteInterfaceIndex();
            if (bestRouteIndex >= 0)
            {
                var byRoute = candidates.FirstOrDefault(n => GetInterfaceIndex(n) == bestRouteIndex);
                if (byRoute is not null) return byRoute;
            }

            // 2. Any interface with an IPv4 default gateway (Ethernet over WiFi).
            return candidates
                .Where(n =>
                {
                    try
                    {
                        return n.GetIPProperties().GatewayAddresses
                            .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                      !g.Address.Equals(IPAddress.Any));
                    }
                    catch { return false; }
                })
                .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 2 :
                                        n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1 : 0)
                .FirstOrDefault();
        }

        public NetworkSnapshot Sample()
        {
            var snap = new NetworkSnapshot();

            var ni = ResolveInterface();
            if (ni is not null)
            {
                var props = ni.GetIPProperties();
                snap.DeviceName = ni.Name;
                snap.DeviceType = ni.NetworkInterfaceType.ToString();
                snap.IsOnline = ni.OperationalStatus == OperationalStatus.Up;

                try
                {
                    var v4 = props.UnicastAddresses
                        .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                    !IPAddress.IsLoopback(u.Address))
                        .FirstOrDefault();
                    if (v4 is not null)
                    {
                        snap.LocalIp = v4.Address.ToString();
                        snap.LocalMask = v4.IPv4Mask?.ToString() ?? "";
                    }

                    snap.Gateway = props.GatewayAddresses
                        .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                    !g.Address.Equals(IPAddress.Any))
                        .Select(g => g.Address.ToString())
                        .FirstOrDefault() ?? "";

                    int idx = GetInterfaceIndex(ni);
                    snap.GatewayInUse = RouteReader.GetDefaultGatewayInUse(idx);

                    var stats = ni.GetIPv4Statistics();
                    long rx = stats.BytesReceived;
                    long tx = stats.BytesSent;
                    var now = DateTime.UtcNow;

                    if (_baselines.TryGetValue(idx, out var b) && b.Rx >= 0)
                    {
                        double secs = (now - b.At).TotalSeconds;
                        if (secs > 0)
                        {
                            snap.DownloadKbps = Math.Max(0, (rx - b.Rx) * 8 / 1000.0 / secs);
                            snap.UploadKbps = Math.Max(0, (tx - b.Tx) * 8 / 1000.0 / secs);
                        }
                    }

                    _baselines[idx] = (rx, tx, now);
                }
                catch { }
            }

            return snap;
        }

        private NetworkInterface? ResolveInterface()
        {
            if (_selected is not null)
            {
                try
                {
                    if (_selected.OperationalStatus == OperationalStatus.Up) return _selected;
                }
                catch { }
            }

            var active = FindInternetInterface() ?? FindActiveInterface();
            if (active is not null) return active;
            return NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up &&
                                     n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                     n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);
        }

        private static int GetInterfaceIndex(NetworkInterface ni)
        {
            try { return ni.GetIPProperties().GetIPv4Properties()?.Index ?? -1; }
            catch { return -1; }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _cts.Dispose();
        }
    }

    // Win32 helpers to read the actual default route in use
    internal static class RouteReader
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MibIpForwardRow
        {
            public uint dwForwardDest;
            public uint dwForwardMask;
            public uint dwForwardPolicy;
            public uint dwForwardNextHop;
            public uint dwForwardIfIndex;
            public uint dwForwardType;
            public uint dwForwardProto;
            public uint dwForwardAge;
            public uint dwForwardNextHopAS;
            public uint dwForwardMetric1;
            public uint dwForwardMetric2;
            public uint dwForwardMetric3;
            public uint dwForwardMetric4;
            public uint dwForwardMetric5;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MibIpForwardTable
        {
            public uint dwNumEntries;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
            public MibIpForwardRow[] table;
        }

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIpForwardTable(IntPtr pIpForwardTable, ref uint pdwSize, bool bOrder);

        private const uint NO_ERROR = 0;

        /// <summary>Returns the default route gateway (best metric) currently in use on the given interface index, or empty.</summary>
        public static string GetDefaultGatewayInUse(int interfaceIndex = -1)
        {
            uint size = 0;
            uint result = GetIpForwardTable(IntPtr.Zero, ref size, false);
            if (size == 0) return "";

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                result = GetIpForwardTable(buffer, ref size, false);
                if (result != NO_ERROR) return "";

                uint count = (uint)Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(MibIpForwardRow));
                IntPtr rowPtr = IntPtr.Add(buffer, sizeof(uint));

                string bestGateway = "";
                uint bestMetric = uint.MaxValue;

                for (int i = 0; i < count; i++)
                {
                    var row = (MibIpForwardRow?)Marshal.PtrToStructure(rowPtr, typeof(MibIpForwardRow));
                    if (row is not MibIpForwardRow r) break;
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    // default route: dest 0.0.0.0, mask 0.0.0.0
                    if (r.dwForwardDest == 0 && r.dwForwardMask == 0 && r.dwForwardNextHop != 0)
                    {
                        if (interfaceIndex >= 0 && r.dwForwardIfIndex != (uint)interfaceIndex) continue;
                        if (r.dwForwardMetric1 < bestMetric)
                        {
                            bestMetric = r.dwForwardMetric1;
                            bestGateway = ToIp(r.dwForwardNextHop);
                        }
                    }
                }

                return bestGateway;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>Interface index of the lowest-metric IPv4 default route, or -1.</summary>
        public static int GetBestDefaultRouteInterfaceIndex()
        {
            uint size = 0;
            GetIpForwardTable(IntPtr.Zero, ref size, false);
            if (size == 0) return -1;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetIpForwardTable(buffer, ref size, false) != NO_ERROR) return -1;

                uint count = (uint)Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(MibIpForwardRow));
                IntPtr rowPtr = IntPtr.Add(buffer, sizeof(uint));

                int bestIndex = -1;
                uint bestMetric = uint.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    var row = (MibIpForwardRow?)Marshal.PtrToStructure(rowPtr, typeof(MibIpForwardRow));
                    if (row is not MibIpForwardRow r) break;
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    if (r.dwForwardDest == 0 && r.dwForwardMask == 0 && r.dwForwardNextHop != 0 &&
                        r.dwForwardMetric1 < bestMetric)
                    {
                        bestMetric = r.dwForwardMetric1;
                        bestIndex = (int)r.dwForwardIfIndex;
                    }
                }
                return bestIndex;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static string ToIp(uint ip)
        {
            byte[] b = BitConverter.GetBytes(ip);
            return $"{b[0]}.{b[1]}.{b[2]}.{b[3]}";
        }
    }
}