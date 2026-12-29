using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    public sealed class IspInfo
    {
        public string Name { get; init; } = "";
        public string Domain { get; init; } = "";
        public bool IsEmpty => string.IsNullOrEmpty(Name) && string.IsNullOrEmpty(Domain);
    }

    /// <summary>
    /// Resolves the machine's public (WAN) IPv4 address — i.e. the address seen
    /// on the internet through the gateway that is currently in use — and the
    /// ISP (name + website domain) that owns it, plus a logo for the ISP.
    /// Several endpoints are queried in parallel, and the first usable answer
    /// wins, so a single slow/blocked provider cannot hold up the widget.
    /// </summary>
    public static class PublicIpService
    {
        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(6)
        };

        private static readonly string[] Endpoints =
        {
            "https://checkip.amazonaws.com",
            "https://ipv4.icanhazip.com",
            "https://ifconfig.me/ip",
            "https://api.ipify.org"
        };

        private static readonly Dictionary<string, IspInfo> IspCache = new();
        private static readonly Dictionary<string, byte[]?> LogoCache = new();
        private const string UserAgent = "NetworkSwitcherWidget/1.5";

        public static async Task<string> GetPublicIpAsync(CancellationToken ct = default)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pending = Endpoints.Select(url => TryGetAsync(url, linked.Token)).ToList();

            try
            {
                while (pending.Count > 0)
                {
                    var finished = await Task.WhenAny(pending).ConfigureAwait(false);
                    pending.Remove(finished);

                    string ip = await finished.ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(ip))
                    {
                        linked.Cancel(); // stop the remaining requests
                        return ip;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }

            return "";
        }

        /// <summary>Looks up the ISP name and website domain for the given public IP.</summary>
        public static async Task<IspInfo> GetIspInfoAsync(string ip, CancellationToken ct = default)
        {
            var empty = new IspInfo();
            if (string.IsNullOrWhiteSpace(ip)) return empty;
            lock (IspCache)
            {
                if (IspCache.TryGetValue(ip, out var cached)) return cached;
            }

            IspInfo result = empty;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                // ipwho.is also returns the provider's website domain, which is
                // what the logo lookup needs; ip-api is the fallback for the name.
                var pending = new List<Task<IspInfo>>
                {
                    TryIspWhoIsAsync(ip, linked.Token),
                    TryIpApiAsync(ip, linked.Token)
                };

                try
                {
                    while (pending.Count > 0)
                    {
                        var finished = await Task.WhenAny(pending).ConfigureAwait(false);
                        pending.Remove(finished);
                        IspInfo info = await finished.ConfigureAwait(false);
                        if (!info.IsEmpty)
                        {
                            result = info;
                            linked.Cancel();
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch { }
            }

            if (!result.IsEmpty)
            {
                lock (IspCache) { IspCache[ip] = result; }
            }
            return result;
        }

        /// <summary>
        /// Downloads the favicon/logo of the given website domain (used as the
        /// ISP logo). Returns null when the domain is empty or no image could be
        /// fetched. Results are cached in memory.
        /// </summary>
        public static async Task<byte[]?> GetIspLogoAsync(string domain, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(domain)) return null;
            domain = domain.Trim().Trim('/');
            lock (LogoCache)
            {
                if (LogoCache.TryGetValue(domain, out var cached)) return cached;
            }

            byte[]? bytes = null;
            string[] urls =
            {
                $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(domain)}&sz=128",
                $"https://icons.duckduckgo.com/ip3/{Uri.EscapeDataString(domain)}.ico",
                $"https://icon.horse/icon/{Uri.EscapeDataString(domain)}"
            };

            foreach (string url in urls)
            {
                ct.ThrowIfCancellationRequested();
                bytes = await TryDownloadImageAsync(url, ct).ConfigureAwait(false);
                if (bytes is not null) break;
            }

            if (bytes is not null)
            {
                lock (LogoCache) { LogoCache[domain] = bytes; }
            }
            return bytes;
        }

        private static async Task<byte[]?> TryDownloadImageAsync(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd(UserAgent);
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseContentRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;

                string? mediaType = resp.Content.Headers.ContentType?.MediaType;
                byte[] data = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (data.Length == 0 || data.Length > 512 * 1024) return null;

                bool looksLikeImage = !string.IsNullOrEmpty(mediaType) &&
                                      mediaType.StartsWith("image", StringComparison.OrdinalIgnoreCase);
                if (!looksLikeImage) looksLikeImage = IsImageSignature(data);
                return looksLikeImage ? data : null;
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

        private static bool IsImageSignature(byte[] b)
        {
            if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true; // PNG
            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true; // JPEG
            if (b.Length >= 4 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) return true; // GIF
            if (b.Length >= 4 && b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0x00) return true; // ICO
            if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return true; // WEBP
            return false;
        }

        private static async Task<string> TryGetAsync(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd(UserAgent);
                req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return "";

                string text = (await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
                return IPAddress.TryParse(text, out var ip) &&
                       ip.AddressFamily == AddressFamily.InterNetwork
                    ? ip.ToString()
                    : "";
            }
            catch
            {
                // network hiccup / DNS / TLS / cancellation — treat as no answer
                return "";
            }
        }

        private static async Task<IspInfo> TryIspWhoIsAsync(string ip, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Get, $"https://ipwho.is/{Uri.EscapeDataString(ip)}");
                req.Headers.UserAgent.ParseAdd(UserAgent);
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return new IspInfo();

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("success", out var success) &&
                    success.ValueKind == JsonValueKind.False)
                    return new IspInfo();

                string name = "";
                string domain = "";
                if (root.TryGetProperty("connection", out var connection) &&
                    connection.ValueKind == JsonValueKind.Object)
                {
                    name = GetString(connection, "isp");
                    if (string.IsNullOrWhiteSpace(name)) name = GetString(connection, "org");
                    domain = GetString(connection, "domain");
                }
                return new IspInfo { Name = name.Trim(), Domain = domain.Trim() };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch { }
            return new IspInfo();
        }

        private static async Task<IspInfo> TryIpApiAsync(string ip, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"http://ip-api.com/json/{Uri.EscapeDataString(ip)}?fields=status,isp,org");
                req.Headers.UserAgent.ParseAdd(UserAgent);
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return new IspInfo();

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("status", out var status) ||
                    status.GetString() != "success")
                    return new IspInfo();
                string isp = GetString(root, "isp");
                if (string.IsNullOrWhiteSpace(isp)) isp = GetString(root, "org");
                return new IspInfo { Name = isp.Trim(), Domain = "" };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch { }
            return new IspInfo();
        }

        private static string GetString(JsonElement element, string property)
        {
            return element.TryGetProperty(property, out var value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";
        }
    }
}
