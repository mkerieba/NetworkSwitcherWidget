using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace NetworkSwitcherWidget
{
    /// <summary>Per-process throughput measured over one sampling second.</summary>
    public sealed class ProcessNetUsage
    {
        public int Pid { get; init; }
        public string Name { get; init; } = "";
        public double DownloadKbps { get; init; }
        public double UploadKbps { get; init; }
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

        private sealed class Counters
        {
            public long Rx;
            public long Tx;
        }

        private readonly ConcurrentDictionary<int, Counters> _live = new();
        private readonly Dictionary<int, (long Rx, long Tx)> _previous = new();
        private readonly Dictionary<int, string> _names = new();
        private readonly CancellationTokenSource _cts = new();
        private TraceEventSession? _session;
        private Thread? _thread;
        private volatile bool _disposed;

        public event Action<IReadOnlyList<ProcessNetUsage>>? Updated;

        public void Start()
        {
            if (_disposed || _session is not null) return;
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

                    var list = new List<ProcessNetUsage>();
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

                        if (deltaRx == 0 && deltaTx == 0) continue;

                        if (!_names.TryGetValue(pid, out string? name))
                        {
                            name = ResolveName(pid);
                            _names[pid] = name;
                        }

                        list.Add(new ProcessNetUsage
                        {
                            Pid = pid,
                            Name = name,
                            DownloadKbps = deltaRx * 8.0 / 1000.0 / seconds,
                            UploadKbps = deltaTx * 8.0 / 1000.0 / seconds
                        });
                    }

                    if (list.Count > 0)
                    {
                        try { Updated?.Invoke(list); }
                        catch { }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private static string ResolveName(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return p.ProcessName;
            }
            catch
            {
                return $"PID {pid}";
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
