using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Per-process throughput averaged over a rolling 10-second window, plus
    /// the executable file that belongs to the process.
    /// </summary>
    public sealed class ProcessNetUsage
    {
        public int Pid { get; init; }
        /// <summary>Process name (e.g. chrome).</summary>
        public string Name { get; init; } = "";
        /// <summary>Installed application display name (e.g. Google Chrome).</summary>
        public string AppName { get; init; } = "";
        public string FileName { get; init; } = "";
        public string FilePath { get; init; } = "";
        /// <summary>True for components that ship with Windows (setup/updates).</summary>
        public bool IsSystem { get; init; }
        /// <summary>10-second average download speed (used by the live top-5 list).</summary>
        public double DownloadKbps { get; init; }
        /// <summary>10-second average upload speed (used by the live top-5 list).</summary>
        public double UploadKbps { get; init; }
        /// <summary>Instantaneous speed for the current second (used by activity history).</summary>
        public double DownloadKbpsNow { get; init; }
        public double UploadKbpsNow { get; init; }
    }

    /// <summary>
    /// Measures per-process network throughput with a real-time ETW session on
    /// <c>Microsoft-Windows-Kernel-Network</c>. The data events for TCP/UDP over
    /// IPv4 and IPv6 (IDs 10/11/42/43 and 26/27/58/59) carry the owning process
    /// ID and the byte count as the first two DWORDs of the raw payload.
    /// Requires administrator rights; if ETW cannot be started the monitor
    /// stays silent and the rest of the widget keeps working.
    /// </summary>
    public sealed class ProcessNetworkMonitor : IDisposable
    {
        private static readonly Guid ProviderId =
            new Guid("7DD42A49-5329-4832-8DFD-43D979153A88");
        private const string SessionName = "NetworkSwitcherWidget-ProcessNet";
        // 0x10 = IPv4 events, 0x20 = IPv6 events.
        private const ulong NetworkKeywords = 0x30;

        private const int WindowSeconds = 10;

        private sealed class ProcInfo
        {
            public string Name = "";
            public string AppName = "";
            public string FileName = "";
            public string FilePath = "";
            public bool IsSystem;
        }

        private sealed class RollingWindow
        {
            public readonly double[] Down = new double[WindowSeconds];
            public readonly double[] Up = new double[WindowSeconds];
            public int Index;
            public long LastActiveTick;
        }

        private sealed class Counters
        {
            public long Rx;
            public long Tx;
        }

        private readonly ConcurrentDictionary<int, Counters> _live = new();
        private readonly Dictionary<int, (long Rx, long Tx)> _previous = new();
        private readonly Dictionary<int, RollingWindow> _windows = new();
        private readonly Dictionary<int, ProcInfo> _infos = new();
        private readonly CancellationTokenSource _cts = new();
        private TraceEventSession? _session;
        private Thread? _thread;
        private volatile bool _disposed;

        public event Action<IReadOnlyList<ProcessNetUsage>>? Updated;

        private long _tick;

        public void Start()
        {
            if (_disposed || _session is not null) return;

            // A force-killed instance leaves its real-time ETW session behind,
            // and Windows refuses to start a second session with the same name.
            // Stop any stale session first, then create a fresh one.
            try
            {
                StopStaleSession();
                Thread.Sleep(150);
            }
            catch { }

            try
            {
                var session = new TraceEventSession(SessionName, TraceEventSessionOptions.Create);
                session.EnableProvider(ProviderId, TraceEventLevel.Informational, NetworkKeywords);
                session.Source.AllEvents += OnEvent;
                _session = session;

                _thread = new Thread(() =>
                {
                    try { session.Source.Process(); }
                    catch { /* session stopped or ETW error */ }
                })
                {
                    IsBackground = true,
                    Name = "ProcessNetETW"
                };
                _thread.Start();
                _ = Task.Run(SampleLoop);
            }
            catch
            {
                try { _session?.Dispose(); } catch { }
                _session = null;
            }
        }

        private void OnEvent(TraceEvent data)
        {
            if (_disposed) return;

            int id = (int)data.ID;
            bool sent;
            switch (id)
            {
                case 10: // TCP IPv4 send
                case 26: // TCP IPv6 send
                case 42: // UDP IPv4 send
                case 58: // UDP IPv6 send
                    sent = true;
                    break;
                case 11: // TCP IPv4 receive
                case 27: // TCP IPv6 receive
                case 43: // UDP IPv4 receive
                case 59: // UDP IPv6 receive
                    sent = false;
                    break;
                default:
                    return;
            }

            try
            {
                byte[] raw = data.EventData();
                if (raw is null || raw.Length < 8) return;

                int pid = BitConverter.ToInt32(raw, 0);
                uint bytes = BitConverter.ToUInt32(raw, 4);
                if (pid <= 0 || bytes == 0) return;

                var counters = _live.GetOrAdd(pid, static _ => new Counters());
                if (sent) Interlocked.Add(ref counters.Tx, bytes);
                else Interlocked.Add(ref counters.Rx, bytes);
            }
            catch
            {
                // Ignore malformed events.
            }
        }

        private async Task SampleLoop()
        {
            DateTime last = DateTime.UtcNow;
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    await Task.Delay(1000, _cts.Token).ConfigureAwait(false);
                    DateTime now = DateTime.UtcNow;
                    double seconds = Math.Max(0.1, (now - last).TotalSeconds);
                    last = now;
                    long tick = ++_tick;

                    var activePids = new HashSet<int>();
                    var nowDown = new Dictionary<int, double>();
                    var nowUp = new Dictionary<int, double>();
                    foreach (var pair in _live)
                    {
                        int pid = pair.Key;
                        long rx = Interlocked.Read(ref pair.Value.Rx);
                        long tx = Interlocked.Read(ref pair.Value.Tx);

                        long deltaRx = 0, deltaTx = 0;
                        if (_previous.TryGetValue(pid, out var prev))
                        {
                            deltaRx = rx - prev.Rx;
                            deltaTx = tx - prev.Tx;
                            if (deltaRx < 0) deltaRx = 0;
                            if (deltaTx < 0) deltaTx = 0;
                        }
                        _previous[pid] = (rx, tx);

                        double downKbps = deltaRx * 8.0 / 1000.0 / seconds;
                        double upKbps = deltaTx * 8.0 / 1000.0 / seconds;
                        nowDown[pid] = downKbps;
                        nowUp[pid] = upKbps;

                        if (!_windows.TryGetValue(pid, out var win))
                        {
                            win = new RollingWindow { LastActiveTick = tick };
                            _windows[pid] = win;
                        }
                        if (downKbps > 0 || upKbps > 0) win.LastActiveTick = tick;
                        win.Down[win.Index] = downKbps;
                        win.Up[win.Index] = upKbps;
                        win.Index = (win.Index + 1) % WindowSeconds;
                        activePids.Add(pid);
                    }

                    // Processes with no packet in this second get a zero slot.
                    foreach (var pid in _windows.Keys.ToList())
                    {
                        if (activePids.Contains(pid)) continue;
                        var win = _windows[pid];
                        win.Down[win.Index] = 0;
                        win.Up[win.Index] = 0;
                        win.Index = (win.Index + 1) % WindowSeconds;
                    }

                    var list = new List<ProcessNetUsage>();
                    foreach (var pair in _windows)
                    {
                        int pid = pair.Key;
                        var win = pair.Value;
                        double downSum = 0, upSum = 0;
                        for (int i = 0; i < WindowSeconds; i++)
                        {
                            downSum += win.Down[i];
                            upSum += win.Up[i];
                        }

                        // Speed averaged over the full 10-second window.
                        double downAvg = downSum / WindowSeconds;
                        double upAvg = upSum / WindowSeconds;
                        if (downAvg <= 0.001 && upAvg <= 0.001) continue;

                        if (!_infos.TryGetValue(pid, out var info))
                        {
                            info = ResolveInfo(pid);
                            _infos[pid] = info;
                        }

                        list.Add(new ProcessNetUsage
                        {
                            Pid = pid,
                            Name = info.Name,
                            AppName = info.AppName,
                            FileName = info.FileName,
                            FilePath = info.FilePath,
                            IsSystem = info.IsSystem,
                            DownloadKbps = downAvg,
                            UploadKbps = upAvg,
                            DownloadKbpsNow = nowDown.TryGetValue(pid, out double nd) ? nd : 0,
                            UploadKbpsNow = nowUp.TryGetValue(pid, out double nu) ? nu : 0
                        });
                    }

                    // Forget processes that have been idle for a while so memory stays bounded.
                    // (Never prune on a first zero tick: the byte baseline must survive one tick
                    // to produce a non-zero delta on the following sample.)
                    foreach (var pid in _windows.Keys.ToList())
                    {
                        var win = _windows[pid];
                        if (tick - win.LastActiveTick > 30)
                        {
                            _windows.Remove(pid);
                            _previous.Remove(pid);
                        }
                    }

                    // Always report (an empty list means no application traffic in
                    // the last 10 seconds, so listeners can clear stale entries).
                    try { Updated?.Invoke(list); }
                    catch { }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private static readonly HashSet<string> KnownSystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "Registry", "Memory Compression", "Secure System",
            "System Interrupts", "smss", "csrss", "wininit", "services", "lsass",
            "winlogon", "fontdrvhost", "dwm", "sihost", "taskhostw"
        };

        private static ProcInfo ResolveInfo(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                string name = p.ProcessName;
                string path = "";
                try { path = p.MainModule?.FileName ?? ""; }
                catch { }

                string file = "";
                if (!string.IsNullOrEmpty(path))
                {
                    try { file = Path.GetFileName(path); }
                    catch { }
                }

                // Installed application display name from the executable's
                // version information (e.g. "Google Chrome", "Windows Explorer").
                string appName = "";
                if (!string.IsNullOrEmpty(path))
                {
                    try
                    {
                        var version = FileVersionInfo.GetVersionInfo(path);
                        appName = (version.FileDescription ?? "").Trim();
                        if (string.IsNullOrEmpty(appName))
                            appName = (version.ProductName ?? "").Trim();
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(appName))
                    appName = name;

                bool isSystem;
                if (!string.IsNullOrEmpty(path))
                {
                    string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    isSystem = !string.IsNullOrEmpty(windowsDir) &&
                               path.StartsWith(windowsDir + Path.DirectorySeparatorChar,
                                   StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    isSystem = KnownSystemProcessNames.Contains(name);
                }

                return new ProcInfo
                {
                    Name = name,
                    AppName = appName,
                    FileName = file,
                    FilePath = path,
                    IsSystem = isSystem
                };
            }
            catch
            {
                return new ProcInfo
                {
                    Name = $"PID {pid}",
                    AppName = $"PID {pid}",
                    FileName = "",
                    FilePath = "",
                    IsSystem = false
                };
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize;
            public uint ProviderId;
            public long HistoricalContext;
            public long TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTraceW(
            ulong traceHandle, string? instanceName, IntPtr properties, uint controlCode);

        private static void StopStaleSession()
        {
            const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
            const uint EVENT_TRACE_CONTROL_STOP = 1;

            int propsSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>();
            int totalSize = propsSize + (SessionName.Length + 1) * 2;
            IntPtr buffer = Marshal.AllocHGlobal(totalSize);
            try
            {
                for (int i = 0; i < totalSize; i++) Marshal.WriteByte(buffer, i, 0);
                var props = new EVENT_TRACE_PROPERTIES
                {
                    Wnode = new WNODE_HEADER
                    {
                        BufferSize = (uint)totalSize,
                        Flags = WNODE_FLAG_TRACED_GUID
                    },
                    LoggerNameOffset = (uint)propsSize,
                    LogFileNameOffset = 0
                };
                Marshal.StructureToPtr(props, buffer, false);
                byte[] name = Encoding.Unicode.GetBytes(SessionName + "\0");
                Marshal.Copy(name, 0, IntPtr.Add(buffer, propsSize), name.Length);
                ControlTraceW(0, SessionName, buffer, EVENT_TRACE_CONTROL_STOP);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try { _session?.Dispose(); } catch { }
            try { _thread?.Join(800); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }
}
