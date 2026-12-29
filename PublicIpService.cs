using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Resolves the machine's public (WAN) IPv4 address — i.e. the address seen
    /// on the internet through the gateway that is currently in use — and the
    /// name of the ISP that owns it.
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

        private static readonly Dictionary<string, string> IspCache = new();
        private const string UserAgent = "NetworkSwitcherWidget/1.3";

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

        /// <summary>Looks up the ISP/organisation that owns the given public IP.</summary>
        public static async Task<string> GetIspAsync(string ip, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(ip)) return "";
            lock (IspCache)
            {
                if (IspCache.TryGetValue(ip, out string? cached)) return cached;
            }

            string result = "";
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var pending = new List<Task<string>>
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
                        string isp = await finished.ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(isp))
                        {
                            result = isp;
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

            if (!string.IsNullOrEmpty(result))
            {
                lock (IspCache) { IspCache[ip] = result; }
            }
            return result;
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

        private static async Task<string> TryIspWhoIsAsync(string ip, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Get, $"https://ipwho.is/{Uri.EscapeDataString(ip)}");
                req.Headers.UserAgent.ParseAdd(UserAgent);
                using var resp = await Http
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return "";

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("success", out var success) &&
                    success.ValueKind == JsonValueKind.False)
                    return "";

                if (root.TryGetProperty("connection", out var connection) &&
                    connection.ValueKind == JsonValueKind.Object)
                {
                    string isp = GetString(connection, "isp");
                    if (string.IsNullOrWhiteSpace(isp)) isp = GetString(connection, "org");
                    return isp.Trim();
                }
            }
            catch { }
            return "";
        }

        private static async Task<string> TryIpApiAsync(string ip, CancellationToken ct)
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
                if (!resp.IsSuccessStatusCode) return "";

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("status", out var status) ||
                    status.GetString() != "success")
                    return "";
                string isp = GetString(root, "isp");
                if (string.IsNullOrWhiteSpace(isp)) isp = GetString(root, "org");
                return isp.Trim();
            }
            catch { }
            return "";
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
