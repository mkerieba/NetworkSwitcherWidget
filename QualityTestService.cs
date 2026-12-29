using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    public enum QualityStage
    {
        Latency,
        Download,
        Upload,
        Analyzing
    }

    /// <summary>
    /// Runs a short connection quality test (idle latency, download speed,
    /// upload speed, and latency while downloading) and diagnoses the most
    /// likely bottleneck: download bandwidth, upload bandwidth, bufferbloat /
    /// congestion, latency/packet loss, or none.
    /// </summary>
    public static class QualityTestService
    {
        private const string DownloadUrl = "https://speed.cloudflare.com/__down";
        private const string UploadUrl = "https://speed.cloudflare.com/__up";
        private const string FallbackDownloadUrl = "https://proof.ovh.net/files/1Mb.dat";
        private const long MaxUploadBytes = 30_000_000;

        private static readonly HttpClient Http = CreateHttp();

        private const int DownloadRequestBytes = 6_000_000;

        private static HttpClient CreateHttp()
        {
            var handler = new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(8),
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                AutomaticDecompression = DecompressionMethods.None
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(40) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NetworkSwitcherWidget/1.3");
            return client;
        }

        public static async Task<QualityResult> RunAsync(
            Action<QualityStage>? onStage = null, CancellationToken ct = default)
        {
            onStage?.Invoke(QualityStage.Latency);
            var (idleMs, loss, icmpWorked) = await MeasureIdleLatencyAsync(ct).ConfigureAwait(false);

            onStage?.Invoke(QualityStage.Download);
            double loadedMs = 0;
            double downloadMbps;
            using (var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                Task<double> loadedTask = icmpWorked
                    ? MeasureLoadedPingAsync(pingCts.Token)
                    : Task.FromResult(0.0);

                downloadMbps = await MeasureDownloadAsync(ct).ConfigureAwait(false);
                pingCts.Cancel();
                try { loadedMs = await loadedTask.ConfigureAwait(false); }
                catch { loadedMs = 0; }
            }

            onStage?.Invoke(QualityStage.Upload);
            double uploadMbps = await MeasureUploadAsync(ct).ConfigureAwait(false);

            onStage?.Invoke(QualityStage.Analyzing);
            return Analyze(idleMs, loss, downloadMbps, uploadMbps, loadedMs);
        }

        // ---------- latency ----------

        private static async Task<(double ms, double loss, bool icmpWorked)> MeasureIdleLatencyAsync(
            CancellationToken ct)
        {
            const int samples = 4;
            using var ping = new Ping();
            double sum = 0;
            int ok = 0;
            for (int i = 0; i < samples; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var reply = await ping.SendPingAsync("1.1.1.1", 1000).WaitAsync(ct).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success)
                    {
                        sum += reply.RoundtripTime;
                        ok++;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
                if (i < samples - 1)
                    await Task.Delay(120, ct).ConfigureAwait(false);
            }

            if (ok > 0)
            {
                double loss = (samples - ok) * 100.0 / samples;
                return (sum / ok, loss, true);
            }

            // ICMP blocked or unavailable: fall back to HTTP timing.
            double httpMs = await MeasureHttpLatencyAsync(ct).ConfigureAwait(false);
            return (httpMs, 0, false);
        }

        private static async Task<double> MeasureHttpLatencyAsync(CancellationToken ct)
        {
            double total = 0;
            int ok = 0;
            for (int i = 0; i < 3; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var sw = Stopwatch.StartNew();
                    using var req = new HttpRequestMessage(
                        HttpMethod.Get, $"{DownloadUrl}?bytes=1");
                    req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                    using var resp = await Http
                        .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                        .ConfigureAwait(false);
                    sw.Stop();
                    if (resp.IsSuccessStatusCode)
                    {
                        total += sw.Elapsed.TotalMilliseconds;
                        ok++;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
            return ok > 0 ? total / ok : 0;
        }

        private static async Task<double> MeasureLoadedPingAsync(CancellationToken ct)
        {
            using var ping = new Ping();
            double sum = 0;
            int ok = 0;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var reply = await ping.SendPingAsync("1.1.1.1", 1000).WaitAsync(ct)
                            .ConfigureAwait(false);
                        if (reply.Status == IPStatus.Success)
                        {
                            sum += reply.RoundtripTime;
                            ok++;
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { }

                    try { await Task.Delay(350, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
            catch (OperationCanceledException) { }
            return ok > 0 ? sum / ok : 0;
        }

        // ---------- download ----------

        private static async Task<double> MeasureDownloadAsync(CancellationToken ct)
        {
            double primary = await DownloadFromAsync(DownloadUrl, ct).ConfigureAwait(false);
            if (primary > 0) return primary;
            return await DownloadFromAsync(FallbackDownloadUrl, ct).ConfigureAwait(false);
        }

        private static async Task<double> DownloadFromAsync(string baseUrl, CancellationToken ct)
        {
            // Give the server up to 12 seconds to return headers and the first
            // byte (connection setup + TLS can be slow), then measure throughput
            // over a fixed 5-second window from the first payload byte.
            TimeSpan measureWindow = TimeSpan.FromSeconds(5);
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(12));

            string url = baseUrl.Contains("__down", StringComparison.Ordinal)
                ? $"{baseUrl}?bytes={DownloadRequestBytes}"
                : baseUrl;

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, connectCts.Token)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return 0;

                await using var stream = await resp.Content.ReadAsStreamAsync(connectCts.Token)
                    .ConfigureAwait(false);
                byte[] buffer = new byte[32768];

                long total = 0;
                var sw = new Stopwatch();

                using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    readCts.CancelAfter(measureWindow);
                    int read;
                    try
                    {
                        while ((read = await stream.ReadAsync(buffer, readCts.Token).ConfigureAwait(false)) > 0)
                        {
                            if (total == 0) sw.Start();
                            total += read;
                        }
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // Measurement window elapsed.
                    }
                    catch (OperationCanceledException) { throw; }
                }
                sw.Stop();

                if (total <= 0 || sw.Elapsed.TotalSeconds <= 0.05) return 0;
                double seconds = Math.Max(0.25, Math.Min(sw.Elapsed.TotalSeconds, measureWindow.TotalSeconds + 0.5));
                return total * 8.0 / 1_000_000.0 / seconds;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return 0;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                return 0;
            }
        }

        // ---------- upload ----------

        private sealed class TimedUploadContent : HttpContent
        {
            private readonly TimeSpan _duration;
            private readonly long _maxBytes;
            private readonly CancellationToken _ct;
            private long _written;

            public long BytesWritten => Interlocked.Read(ref _written);

            public TimedUploadContent(TimeSpan duration, long maxBytes, CancellationToken ct)
            {
                _duration = duration;
                _maxBytes = maxBytes;
                _ct = ct;
                Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            }

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            {
                byte[] buffer = new byte[32768];
                Array.Fill(buffer, (byte)0x5A);
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed < _duration && BytesWritten < _maxBytes)
                {
                    int count = (int)Math.Min(buffer.Length, _maxBytes - BytesWritten);
                    await stream.WriteAsync(buffer.AsMemory(0, count), _ct).ConfigureAwait(false);
                    Interlocked.Add(ref _written, count);
                    if (sw.Elapsed >= _duration) break;
                }
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private static async Task<double> MeasureUploadAsync(CancellationToken ct)
        {
            TimeSpan duration = TimeSpan.FromSeconds(5);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(duration.Add(TimeSpan.FromMilliseconds(900)));

            var content = new TimedUploadContent(duration, MaxUploadBytes, cts.Token);
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, UploadUrl)
                {
                    Content = content
                };
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Time budget reached.
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            sw.Stop();

            long bytes = content.BytesWritten;
            if (bytes <= 0 || sw.Elapsed.TotalSeconds <= 0.05) return 0;
            double seconds = Math.Max(0.25, Math.Min(sw.Elapsed.TotalSeconds, duration.TotalSeconds + 1.0));
            return bytes * 8.0 / 1_000_000.0 / seconds;
        }

        // ---------- analysis ----------

        private static QualityResult Analyze(
            double pingMs, double lossPercent, double downMbps, double upMbps, double loadedPingMs)
        {
            double added = loadedPingMs > 0 && pingMs > 0 ? Math.Max(0, loadedPingMs - pingMs) : 0;

            int score = 0;
            score += pingMs <= 0 ? 8 : pingMs <= 20 ? 30 : pingMs <= 50 ? 24 : pingMs <= 100 ? 15 : 6;
            score += downMbps >= 100 ? 35 : downMbps >= 50 ? 30 : downMbps >= 25 ? 24 :
                     downMbps >= 10 ? 16 : downMbps >= 5 ? 10 : 4;
            score += upMbps >= 20 ? 20 : upMbps >= 10 ? 16 : upMbps >= 5 ? 11 : upMbps >= 2 ? 7 : 3;
            score += added <= 30 ? 15 : added <= 60 ? 11 : added <= 120 ? 6 : 1;
            if (lossPercent >= 10) score -= 10;
            else if (lossPercent >= 3) score -= 5;
            score = Math.Clamp(score, 0, 100);

            string grade = score >= 80 ? "Excellent" : score >= 60 ? "Good" :
                           score >= 40 ? "Fair" : "Poor";

            BottleneckKind bottleneck;
            if (added > 80) bottleneck = BottleneckKind.Bufferbloat;
            else if (pingMs > 120 || lossPercent >= 3) bottleneck = BottleneckKind.Latency;
            else if (downMbps > 0 && downMbps < 5) bottleneck = BottleneckKind.Download;
            else if (upMbps > 0 && (upMbps < 1.5 || (downMbps > 0 && upMbps < downMbps * 0.08)))
                bottleneck = BottleneckKind.Upload;
            else if (added > 40) bottleneck = BottleneckKind.Bufferbloat;
            else bottleneck = BottleneckKind.None;

            return new QualityResult
            {
                Score = score,
                Grade = grade,
                Bottleneck = bottleneck,
                DownloadMbps = Math.Round(downMbps, 1),
                UploadMbps = Math.Round(upMbps, 1),
                PingMs = Math.Round(pingMs, 0),
                LoadedPingMs = Math.Round(loadedPingMs, 0),
                TestedAtUtc = DateTime.UtcNow
            };
        }
    }
}
