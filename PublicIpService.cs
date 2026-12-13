using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Resolves the machine's public (WAN) IPv4 address — i.e. the address seen
    /// on the internet through the gateway that is currently in use.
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

        private static async Task<string> TryGetAsync(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("NetworkSwitcherWidget/1.0");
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
    }
}
