using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSwitcherWidget
{
    /// <summary>Metadata about the latest GitHub release and whether it is newer than this build.</summary>
    public sealed class UpdateInfo
    {
        public bool IsAvailable { get; init; }
        public Version CurrentVersion { get; init; } = new(1, 0, 0);
        public Version? LatestVersion { get; init; }
        public string LatestTag { get; init; } = "";
        public string ReleaseUrl { get; init; } = "";
        public string DownloadUrl { get; init; } = "";
        public string AssetName { get; init; } = "";
        public long AssetSize { get; init; }
        public string Notes { get; init; } = "";
    }

    /// <summary>
    /// Checks the project's public GitHub repository for the newest release and
    /// downloads its installer. Releases follow Semantic Versioning: tags are
    /// <c>vMAJOR.MINOR.PATCH</c> and the asset name is
    /// <c>NetworkSwitcherWidget-Setup-MAJOR.MINOR.PATCH.exe</c>.
    /// </summary>
    public static class UpdateService
    {
        public const string RepoOwner = "mkerieba";
        public const string RepoName = "NetworkSwitcherWidget";

        private const string LatestReleaseApi =
            "https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/latest";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                $"NetworkSwitcherWidget/{CurrentVersion}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static string RepositoryUrl => $"https://github.com/{RepoOwner}/{RepoName}";

        /// <summary>This build's version, normalised to MAJOR.MINOR.PATCH.</summary>
        public static Version CurrentVersion
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
            }
        }

        public static async Task<UpdateInfo> CheckAsync(CancellationToken ct = default)
        {
            using var response = await Http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateInfo { CurrentVersion = CurrentVersion };

            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct)
                .ConfigureAwait(false);
            var root = json.RootElement;

            string tag = GetString(root, "tag_name");
            string releaseUrl = GetString(root, "html_url");
            string notes = GetString(root, "body");
            Version? latest = ParseVersion(tag);

            string downloadUrl = "";
            string assetName = "";
            long assetSize = 0;

            if (root.TryGetProperty("assets", out var assets) &&
                assets.ValueKind == JsonValueKind.Array)
            {
                var candidate = assets.EnumerateArray()
                    .Where(a =>
                    {
                        string name = GetString(a, "name");
                        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    })
                    .Select(a => new
                    {
                        Name = GetString(a, "name"),
                        Url = GetString(a, "browser_download_url"),
                        Size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0
                    })
                    .OrderByDescending(a =>
                        a.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();

                if (candidate is not null)
                {
                    downloadUrl = candidate.Url;
                    assetName = candidate.Name;
                    assetSize = candidate.Size;
                }
            }

            bool available = latest is not null && latest > CurrentVersion;

            return new UpdateInfo
            {
                IsAvailable = available,
                CurrentVersion = CurrentVersion,
                LatestVersion = latest,
                LatestTag = string.IsNullOrWhiteSpace(tag)
                    ? (latest is null ? "" : "v" + latest)
                    : tag,
                ReleaseUrl = releaseUrl,
                DownloadUrl = downloadUrl,
                AssetName = assetName,
                AssetSize = assetSize,
                Notes = notes
            };
        }

        public static async Task DownloadAsync(
            string url,
            string targetPath,
            IProgress<int>? progress,
            CancellationToken ct = default)
        {
            string? directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using var response = await Http
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var destination = new FileStream(
                targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            byte[] buffer = new byte[81920];
            long received = 0;
            int lastPercent = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;

                if (total is > 0)
                {
                    int percent = (int)(received * 100 / total.Value);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(percent);
                    }
                }
            }

            if (total is > 0 && received != total.Value)
                throw new IOException("The downloaded installer is incomplete.");
        }

        private static string GetString(JsonElement element, string property)
        {
            return element.TryGetProperty(property, out var value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";
        }

        private static Version? ParseVersion(string tag)
        {
            var match = Regex.Match(tag, @"(\d+)\.(\d+)\.(\d+)");
            if (!match.Success) return null;
            return new Version(
                int.Parse(match.Groups[1].Value),
                int.Parse(match.Groups[2].Value),
                int.Parse(match.Groups[3].Value));
        }
    }
}
