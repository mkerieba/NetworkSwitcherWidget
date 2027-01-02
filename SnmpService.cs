using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    public sealed class SnmpSettings
    {
        public bool Enabled { get; set; }
        public string Version { get; set; } = "2c";
        public string Community { get; set; } = "public";
        public int Port { get; set; } = 161;

        public SnmpSettings Clone() => new()
        {
            Enabled = Enabled,
            Version = Version,
            Community = Community,
            Port = Port
        };
    }

    public sealed class SnmpInterfaceInfo
    {
        public int Index { get; set; }
        public string Descr { get; set; } = "";
        public string Mac { get; set; } = "";
        public string Status { get; set; } = "";
        public long SpeedBps { get; set; }
    }

    public sealed class SnmpReading
    {
        public long TimestampUnix { get; set; }
        public string SysDescr { get; set; } = "";
        public string SysObjectId { get; set; } = "";
        public string SysUpTime { get; set; } = "";
        public string SysContact { get; set; } = "";
        public string SysName { get; set; } = "";
        public string SysLocation { get; set; } = "";
        public string SysServices { get; set; } = "";
        public int IfNumber { get; set; }
        public List<SnmpInterfaceInfo> Interfaces { get; set; } = new();
    }

    /// <summary>
    /// Minimal SNMP v1/v2c GET/GETNEXT client (BER over UDP) plus a persistent
    /// per-device history of successful readings (snmp.json).
    /// </summary>
    public sealed class SnmpService
    {
        private const int MaxHistoryPerDevice = 120;
        private readonly object _lock = new();
        private readonly Dictionary<string, List<SnmpReading>> _history = new(StringComparer.OrdinalIgnoreCase);
        private readonly string _dir;
        private readonly string _legacyPath;
        private string _profileKey = "";
        private string _path;
        private bool _legacyLoaded;

        public SnmpService(string directory)
        {
            _dir = directory;
            _legacyPath = Path.Combine(directory, "snmp.json");
            _path = _legacyPath;
            LoadInto(_path);
            _legacyLoaded = File.Exists(_legacyPath);
        }

        public string ProfileKey
        {
            get { lock (_lock) return _profileKey; }
        }

        public static string ProfileFilePath(string directory, string prefix, string profileKey)
        {
            var sb = new StringBuilder(profileKey.Length + prefix.Length);
            sb.Append(prefix);
            foreach (char c in profileKey)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '-');
            return Path.Combine(directory, sb + ".json");
        }

        /// <summary>Switches to the readings history of another network profile.</summary>
        public void SetProfile(string profileKey)
        {
            profileKey ??= "";
            lock (_lock)
            {
                if (string.Equals(_profileKey, profileKey, StringComparison.OrdinalIgnoreCase)) return;
                if (string.IsNullOrEmpty(_profileKey) && _legacyLoaded)
                {
                    // First profile after upgrading from the single snmp.json:
                    // migrate the legacy readings into that profile.
                    _legacyLoaded = false;
                    _profileKey = profileKey;
                    _path = ProfileFilePath(_dir, "snmp_", profileKey);
                    if (File.Exists(_path))
                    {
                        _history.Clear();
                        LoadInto(_path);
                    }
                    else
                    {
                        SaveLocked();
                        try { File.Delete(_legacyPath); } catch { }
                    }
                    return;
                }
                SaveLocked();
                _profileKey = profileKey;
                _path = ProfileFilePath(_dir, "snmp_", profileKey);
                _history.Clear();
                LoadInto(_path);
            }
        }

        public bool HasData(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return false;
            lock (_lock)
            {
                return _history.TryGetValue(mac, out var list) && list.Count > 0;
            }
        }

        public IReadOnlyList<SnmpReading> GetHistory(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return Array.Empty<SnmpReading>();
            lock (_lock)
            {
                return _history.TryGetValue(mac, out var list)
                    ? list.ToList()
                    : new List<SnmpReading>();
            }
        }

        public void AddReading(string mac, SnmpReading reading)
        {
            if (string.IsNullOrEmpty(mac) || reading is null) return;
            lock (_lock)
            {
                if (!_history.TryGetValue(mac, out var list))
                {
                    list = new List<SnmpReading>();
                    _history[mac] = list;
                }
                list.Add(reading);
                if (list.Count > MaxHistoryPerDevice)
                    list.RemoveRange(0, list.Count - MaxHistoryPerDevice);
                SaveLocked();
            }
        }

        private void LoadInto(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var data = JsonSerializer.Deserialize<Dictionary<string, List<SnmpReading>>>(
                    File.ReadAllText(path));
                if (data is null) return;
                foreach (var pair in data)
                {
                    if (pair.Value is not null && pair.Value.Count > 0)
                        _history[pair.Key] = pair.Value;
                }
            }
            catch { }
        }

        private void SaveLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_path) ?? ".";
                Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(_history);
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _path, true);
            }
            catch { }
        }

        // ---------- SNMP polling ----------

        private static readonly string[] SystemOids =
        {
            "1.3.6.1.2.1.1.1.0", // sysDescr
            "1.3.6.1.2.1.1.2.0", // sysObjectID
            "1.3.6.1.2.1.1.3.0", // sysUpTime
            "1.3.6.1.2.1.1.4.0", // sysContact
            "1.3.6.1.2.1.1.5.0", // sysName
            "1.3.6.1.2.1.1.6.0", // sysLocation
            "1.3.6.1.2.1.1.7.0", // sysServices
            "1.3.6.1.2.1.2.1.0"  // ifNumber
        };

        public async Task<SnmpReading?> PollAsync(string ip, SnmpSettings settings, CancellationToken ct)
        {
            if (!IPAddress.TryParse(ip, out var address)) return null;
            if (settings is null || string.IsNullOrEmpty(settings.Community)) return null;

            int version = settings.Version == "1" ? 0 : 1;
            int port = settings.Port > 0 && settings.Port <= 65535 ? settings.Port : 161;
            var endpoint = new IPEndPoint(address, port);
            int requestId = 0x4E530001;

            try
            {
                byte[] request = BuildGetRequest(settings.Community, version, requestId, SystemOids, 0xA0);
                byte[]? response = await ExchangeAsync(request, endpoint, ct).ConfigureAwait(false);
                if (response is null) return null;
                var parsed = ParseResponse(response);
                if (parsed is null || parsed.ErrorStatus != 0 ||
                    parsed.VarBinds.Count < SystemOids.Length)
                    return null;

                var reading = new SnmpReading
                {
                    TimestampUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    SysDescr = parsed.VarBinds[0].AsString(),
                    SysObjectId = parsed.VarBinds[1].AsOid(),
                    SysContact = parsed.VarBinds[3].AsString(),
                    SysName = parsed.VarBinds[4].AsString(),
                    SysLocation = parsed.VarBinds[5].AsString(),
                    SysServices = parsed.VarBinds[6].AsString()
                };
                long ticks = parsed.VarBinds[2].AsLong();
                reading.SysUpTime = FormatUptime(ticks);
                int.TryParse(parsed.VarBinds[7].AsString(), out int ifNumber);
                reading.IfNumber = ifNumber;

                // Interface table (best-effort, bounded).
                var descr = await WalkAsync("1.3.6.1.2.1.2.2.1.2", settings, endpoint, version, ct)
                    .ConfigureAwait(false);
                var macs = await WalkAsync("1.3.6.1.2.1.2.2.1.6", settings, endpoint, version, ct)
                    .ConfigureAwait(false);
                var status = await WalkAsync("1.3.6.1.2.1.2.2.1.8", settings, endpoint, version, ct)
                    .ConfigureAwait(false);
                var speed = await WalkAsync("1.3.6.1.2.1.2.2.1.5", settings, endpoint, version, ct)
                    .ConfigureAwait(false);

                var indexes = new SortedSet<int>();
                foreach (int i in descr.Keys) indexes.Add(i);
                foreach (int i in status.Keys) indexes.Add(i);
                foreach (var pair in descr)
                {
                    int index = pair.Key;
                    var info = new SnmpInterfaceInfo
                    {
                        Index = index,
                        Descr = CleanText(pair.Value.AsString()),
                        Mac = FormatSnmpMac(macs.TryGetValue(index, out var m) ? m.RawBytes() : Array.Empty<byte>()),
                        Status = StatusName(status.TryGetValue(index, out var st) ? (int)st.AsLong() : 0),
                        SpeedBps = speed.TryGetValue(index, out var sp) ? sp.AsLong() : 0
                    };
                    reading.Interfaces.Add(info);
                    if (reading.Interfaces.Count >= 16) break;
                }
                return reading;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<Dictionary<int, SnmpVarBind>> WalkAsync(
            string baseOid, SnmpSettings settings, IPEndPoint endpoint, int version,
            CancellationToken ct)
        {
            var result = new Dictionary<int, SnmpVarBind>();
            string current = baseOid;
            int requestId = 0x4E530100;
            for (int i = 0; i < 24 && result.Count < 16; i++)
            {
                requestId++;
                byte[] request = BuildGetRequest(
                    settings.Community, version, requestId, new[] { current }, 0xA1);
                byte[]? response = await ExchangeAsync(request, endpoint, ct, 1200).ConfigureAwait(false);
                if (response is null) break;
                var parsed = ParseResponse(response);
                if (parsed is null || parsed.ErrorStatus != 0 || parsed.VarBinds.Count == 0) break;
                var vb = parsed.VarBinds[0];
                if (vb.Oid is null || !vb.Oid.StartsWith(baseOid + ".", StringComparison.Ordinal)) break;
                string suffix = vb.Oid[(baseOid.Length + 1)..];
                if (!int.TryParse(suffix, out int index)) break;
                result[index] = vb;
                current = vb.Oid;
            }
            return result;
        }

        private static async Task<byte[]?> ExchangeAsync(
            byte[] request, IPEndPoint endpoint, CancellationToken ct, int timeoutMs = 1500)
        {
            try
            {
                using var udp = new UdpClient();
                await udp.SendAsync(request, request.Length, endpoint).WaitAsync(ct).ConfigureAwait(false);
                var received = await udp.ReceiveAsync()
                    .WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct).ConfigureAwait(false);
                return received.Buffer;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        private static string FormatUptime(long ticks)
        {
            if (ticks <= 0) return "0s";
            long totalSeconds = ticks / 100;
            long days = totalSeconds / 86400;
            long hours = totalSeconds % 86400 / 3600;
            long minutes = totalSeconds % 3600 / 60;
            long seconds = totalSeconds % 60;
            return days > 0
                ? $"{days}d {hours:00}:{minutes:00}:{seconds:00}"
                : $"{hours:00}:{minutes:00}:{seconds:00}";
        }

        private static string FormatSnmpMac(byte[] bytes)
        {
            if (bytes is null || bytes.Length != 6) return "";
            return string.Join(":", bytes.Select(b => b.ToString("X2")));
        }

        private static string StatusName(int status) => status switch
        {
            1 => "up",
            2 => "down",
            3 => "testing",
            4 => "unknown",
            5 => "dormant",
            6 => "notPresent",
            7 => "lowerLayerDown",
            _ => ""
        };

        private static string CleanText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var builder = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (c == '\r' || c == '\n') builder.Append(' ');
                else if (!char.IsControl(c)) builder.Append(c);
            }
            return builder.ToString().Trim();
        }

        // ---------- BER encoding ----------

        private static byte[] EncodeLength(int length)
        {
            if (length < 0x80) return new[] { (byte)length };
            var bytes = new List<byte>();
            int v = length;
            while (v > 0)
            {
                bytes.Insert(0, (byte)(v & 0xFF));
                v >>= 8;
            }
            bytes.Insert(0, (byte)(0x80 | bytes.Count));
            return bytes.ToArray();
        }

        private static void AppendTlv(List<byte> target, byte tag, byte[] content)
        {
            target.Add(tag);
            target.AddRange(EncodeLength(content.Length));
            target.AddRange(content);
        }

        private static byte[] EncodeInteger(long value)
        {
            var bytes = new List<byte>();
            if (value == 0)
            {
                bytes.Add(0);
            }
            else
            {
                while (value != 0)
                {
                    bytes.Insert(0, (byte)(value & 0xFF));
                    value >>= 8;
                }
                if ((bytes[0] & 0x80) != 0) bytes.Insert(0, 0);
            }
            return bytes.ToArray();
        }

        private static byte[] EncodeOid(string oid)
        {
            int[] parts = oid.Split('.').Select(p => int.Parse(p)).ToArray();
            var output = new List<byte>();
            if (parts.Length >= 2)
                output.Add((byte)(parts[0] * 40 + parts[1]));
            for (int i = 2; i < parts.Length; i++)
            {
                int v = parts[i];
                if (v == 0)
                {
                    output.Add(0);
                    continue;
                }
                var tmp = new List<byte>();
                while (v > 0)
                {
                    tmp.Insert(0, (byte)(v & 0x7F));
                    v >>= 7;
                }
                for (int j = 0; j < tmp.Count - 1; j++) tmp[j] |= 0x80;
                output.AddRange(tmp);
            }
            return output.ToArray();
        }

        private static byte[] BuildGetRequest(
            string community, int version, int requestId, string[] oids, byte pduTag)
        {
            var varbinds = new List<byte>();
            foreach (string oid in oids)
            {
                var vb = new List<byte>();
                AppendTlv(vb, 0x06, EncodeOid(oid));
                AppendTlv(vb, 0x05, Array.Empty<byte>());
                AppendTlv(varbinds, 0x30, vb.ToArray());
            }

            var pdu = new List<byte>();
            AppendTlv(pdu, 0x02, EncodeInteger(requestId));
            AppendTlv(pdu, 0x02, EncodeInteger(0));
            AppendTlv(pdu, 0x02, EncodeInteger(0));
            AppendTlv(pdu, 0x30, varbinds.ToArray());

            var message = new List<byte>();
            AppendTlv(message, 0x02, EncodeInteger(version));
            AppendTlv(message, 0x04, Encoding.ASCII.GetBytes(community));
            AppendTlv(message, pduTag, pdu.ToArray());

            var outer = new List<byte>();
            AppendTlv(outer, 0x30, message.ToArray());
            return outer.ToArray();
        }

        // ---------- BER decoding ----------

        private sealed class SnmpVarBind
        {
            public string Oid = "";
            public byte Tag;
            public byte[] Data = Array.Empty<byte>();
            public int ValueStart;
            public int ValueLength;

            public byte[] RawBytes()
            {
                if (Data.Length < ValueStart + ValueLength) return Array.Empty<byte>();
                var copy = new byte[ValueLength];
                Array.Copy(Data, ValueStart, copy, 0, ValueLength);
                return copy;
            }

            public string AsString()
            {
                switch (Tag)
                {
                    case 0x04:
                        return Encoding.UTF8.GetString(Data, ValueStart, ValueLength).TrimEnd('\0');
                    case 0x06:
                        return DecodeOid(Data, ValueStart, ValueLength);
                    case 0x40:
                        return ValueLength == 4 ? new IPAddress(RawBytes()).ToString() : "";
                    case 0x02:
                    case 0x41:
                    case 0x42:
                    case 0x43:
                    case 0x46:
                        return AsLong().ToString();
                    case 0x05:
                    case 0x80:
                    case 0x81:
                    case 0x82:
                        return "";
                    default:
                        return Convert.ToHexString(RawBytes());
                }
            }

            public string AsOid() =>
                Tag == 0x06 ? DecodeOid(Data, ValueStart, ValueLength) : "";

            public long AsLong()
            {
                if (Tag == 0x04)
                {
                    string text = AsString();
                    return long.TryParse(text, out long parsed) ? parsed : 0;
                }
                long value = 0;
                bool negative = ValueLength > 0 && (Data[ValueStart] & 0x80) != 0 && Tag == 0x02;
                for (int i = 0; i < ValueLength; i++)
                    value = (value << 8) | Data[ValueStart + i];
                if (negative && ValueLength < 8)
                    value |= -1L << (ValueLength * 8);
                return value;
            }
        }

        private sealed class SnmpResponse
        {
            public int ErrorStatus;
            public List<SnmpVarBind> VarBinds = new();
        }

        private static bool TryReadTlv(
            byte[] data, ref int pos, out byte tag, out int contentStart, out int contentLength)
        {
            tag = 0;
            contentStart = 0;
            contentLength = 0;
            if (pos >= data.Length) return false;
            tag = data[pos++];
            if (pos >= data.Length) return false;
            int len = data[pos++];
            if ((len & 0x80) != 0)
            {
                int count = len & 0x7F;
                if (count == 0 || count > 4 || pos + count > data.Length) return false;
                len = 0;
                for (int i = 0; i < count; i++) len = (len << 8) | data[pos++];
            }
            if (len < 0 || pos + len > data.Length) return false;
            contentStart = pos;
            contentLength = len;
            pos += len;
            return true;
        }

        private static SnmpResponse? ParseResponse(byte[] data)
        {
            int pos = 0;
            if (!TryReadTlv(data, ref pos, out byte tag, out int start, out int len) || tag != 0x30)
                return null;
            int p = start;
            int end = start + len;

            if (!TryReadTlv(data, ref p, out tag, out int s, out int l) || tag != 0x02) return null;
            if (!TryReadTlv(data, ref p, out tag, out s, out l) || tag != 0x04) return null;
            string community = Encoding.ASCII.GetString(data, s, l);
            if (!TryReadTlv(data, ref p, out tag, out s, out l)) return null;
            if (tag != 0xA2) return null; // GetResponse

            int q = s;
            if (!TryReadTlv(data, ref q, out tag, out s, out l) || tag != 0x02) return null;
            if (!TryReadTlv(data, ref q, out tag, out s, out l) || tag != 0x02) return null;
            int errorStatus = DecodeInt(data, s, l);
            if (!TryReadTlv(data, ref q, out tag, out s, out l) || tag != 0x02) return null;
            if (!TryReadTlv(data, ref q, out tag, out s, out l) || tag != 0x30) return null;

            var response = new SnmpResponse { ErrorStatus = errorStatus };
            int vbStart = s;
            int vbEnd = s + l;
            int r = vbStart;
            while (r < vbEnd)
            {
                if (!TryReadTlv(data, ref r, out tag, out s, out l) || tag != 0x30) break;
                int itemEnd = s + l;
                int x = s;
                if (!TryReadTlv(data, ref x, out byte oidTag, out int oidStart, out int oidLen) ||
                    oidTag != 0x06) break;
                string oid = DecodeOid(data, oidStart, oidLen);
                if (!TryReadTlv(data, ref x, out byte valueTag, out int valueStart, out int valueLen))
                    break;
                response.VarBinds.Add(new SnmpVarBind
                {
                    Oid = oid,
                    Tag = valueTag,
                    Data = data,
                    ValueStart = valueStart,
                    ValueLength = valueLen
                });
                r = itemEnd;
            }
            return response;
        }

        private static int DecodeInt(byte[] data, int start, int length)
        {
            int value = 0;
            for (int i = 0; i < length && i < 4; i++)
                value = (value << 8) | data[start + i];
            return value;
        }

        private static string DecodeOid(byte[] data, int start, int length)
        {
            if (length <= 0) return "";
            var parts = new List<long>();
            long first = data[start];
            parts.Add(first / 40);
            parts.Add(first % 40);
            long current = 0;
            for (int i = start + 1; i < start + length; i++)
            {
                byte b = data[i];
                current = (current << 7) | (long)(b & 0x7F);
                if ((b & 0x80) == 0)
                {
                    parts.Add(current);
                    current = 0;
                }
            }
            return string.Join(".", parts);
        }
    }
}
