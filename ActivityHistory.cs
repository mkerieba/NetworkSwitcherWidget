using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NetworkSwitcherWidget
{
    public enum HistoryRange
    {
        Last30Minutes,
        LastHour,
        Last24Hours,
        LastWeek
    }

    public sealed class HistorySample
    {
        public long T { get; set; } // unix time in seconds (UTC)
        public double D { get; set; } // download speed, kbps
        public double U { get; set; } // upload speed, kbps
    }

    /// <summary>One application's activity over a historical range.</summary>
    public sealed class AppHistorySeries
    {
        public string Name { get; init; } = "";
        public string AppName { get; init; } = "";
        public string FilePath { get; init; } = "";
        public bool IsSystem { get; init; }
        public double AverageKbps { get; init; }
        public double[] Values { get; init; } = Array.Empty<double>();
    }

    public sealed class AppHistoryTop
    {
        public int BucketCount { get; init; }
        public IReadOnlyList<AppHistorySeries> Download { get; init; } = Array.Empty<AppHistorySeries>();
        public IReadOnlyList<AppHistorySeries> Upload { get; init; } = Array.Empty<AppHistorySeries>();
    }

    /// <summary>
    /// Rolling multi-resolution history of total network activity and per-application
    /// activity, persisted to %APPDATA%\NetworkSwitcherWidget\history.json:
    ///   - totals: 1-second samples for 1 hour, 1-minute averages for 24 hours,
    ///     10-minute averages for 7 days
    ///   - apps: 5-second buckets for 1 hour, 1-minute buckets for 24 hours,
    ///     10-minute buckets for 7 days
    /// </summary>
    public sealed class ActivityHistory
    {
        private const int MaxSeconds = 3600;
        private const int MaxMinutes = 1440;
        private const int MaxTens = 1008; // 7 days * 24 hours * 6

        private readonly List<HistorySample> _seconds = new();
        private readonly List<HistorySample> _minutes = new();
        private readonly List<HistorySample> _tens = new();

        private long _curMinuteKey = -1;
        private double _minD, _minU;
        private int _minN;

        private long _curTenKey = -1;
        private double _tenD, _tenU;
        private int _tenN;

        private DateTime _lastSaveUtc = DateTime.MinValue;
        private bool _dirty;

        // ---------- per-application history ----------

        private sealed class AppMeta
        {
            public int Id;
            public string Key = "";
            public string Name = "";
            public string AppName = "";
            public string FilePath = "";
            public bool IsSystem;
        }

        private sealed class AppBucket
        {
            public long T;
            public Dictionary<int, (double Down, double Up)> Apps = new();
        }

        private sealed class AppAccEntry
        {
            public string Key = "";
            public string Name = "";
            public string AppName = "";
            public string FilePath = "";
            public bool IsSystem;
            public double DownSum;
            public double UpSum;
        }

        private sealed class AppAcc
        {
            public long T;
            public int Seconds;
            public Dictionary<string, AppAccEntry> Apps = new(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class AppLevel
        {
            public readonly int BucketSeconds;
            public readonly int MaxBuckets;
            public readonly List<AppBucket> Buckets = new();
            public AppAcc? Current;

            public AppLevel(int bucketSeconds, int maxBuckets)
            {
                BucketSeconds = bucketSeconds;
                MaxBuckets = maxBuckets;
            }

            public void Reset()
            {
                Buckets.Clear();
                Current = null;
            }

            public void Add(ActivityHistory owner, long t, IReadOnlyList<ProcessNetUsage>? apps)
            {
                long bucketStart = t / BucketSeconds * BucketSeconds;
                if (Current is null || Current.T != bucketStart)
                {
                    FinalizeCurrent(owner);
                    Current = new AppAcc { T = bucketStart };
                }
                Current.Seconds++;
                if (apps is null) return;

                foreach (var app in apps)
                {
                    if (app.DownloadKbpsNow <= 0 && app.UploadKbpsNow <= 0) continue;
                    string key = string.IsNullOrEmpty(app.FilePath)
                        ? "n:" + app.Name
                        : app.FilePath.ToLowerInvariant();
                    if (!Current.Apps.TryGetValue(key, out var entry))
                    {
                        entry = new AppAccEntry
                        {
                            Key = key,
                            Name = app.Name,
                            AppName = app.AppName,
                            FilePath = app.FilePath,
                            IsSystem = app.IsSystem
                        };
                        Current.Apps[key] = entry;
                    }
                    entry.DownSum += app.DownloadKbpsNow;
                    entry.UpSum += app.UploadKbpsNow;
                }
            }

            public void FinalizeCurrent(ActivityHistory owner)
            {
                if (Current is null) return;
                if (Current.Seconds > 0 && Current.Apps.Count > 0)
                {
                    AppBucket bucket = BuildBucket(owner, Current);
                    if (bucket.Apps.Count > 0)
                    {
                        Buckets.Add(bucket);
                        if (Buckets.Count > MaxBuckets)
                            Buckets.RemoveRange(0, Buckets.Count - MaxBuckets);
                    }
                }
                Current = null;
            }

            private static AppBucket BuildBucket(ActivityHistory owner, AppAcc acc)
            {
                // Keep the busiest applications in each bucket (top 8 per direction)
                // so the saved history stays compact.
                var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in acc.Apps.Values.OrderByDescending(x => x.DownSum).Take(8))
                    selected.Add(e.Key);
                foreach (var e in acc.Apps.Values.OrderByDescending(x => x.UpSum).Take(8))
                    selected.Add(e.Key);

                double seconds = Math.Max(1, acc.Seconds);
                var bucket = new AppBucket { T = acc.T };
                foreach (string key in selected)
                {
                    var e = acc.Apps[key];
                    double down = e.DownSum / seconds;
                    double up = e.UpSum / seconds;
                    if (down <= 0 && up <= 0) continue;
                    int id = owner.GetOrAddApp(e);
                    bucket.Apps[id] = (down, up);
                }
                return bucket;
            }

            public Dictionary<long, AppBucket> BuildLookup(
                ActivityHistory owner, long start, long end)
            {
                var map = new Dictionary<long, AppBucket>();
                foreach (var bucket in Buckets)
                {
                    if (bucket.T >= start && bucket.T <= end) map[bucket.T] = bucket;
                }
                if (Current is not null && Current.Seconds > 0 && Current.Apps.Count > 0 &&
                    Current.T >= start && Current.T <= end && !map.ContainsKey(Current.T))
                {
                    var partial = BuildBucket(owner, Current);
                    if (partial.Apps.Count > 0) map[partial.T] = partial;
                }
                return map;
            }
        }

        private readonly Dictionary<string, AppMeta> _appsByKey = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, AppMeta> _appsById = new();
        private int _nextAppId = 1;

        private readonly AppLevel _app5s = new(5, 720);
        private readonly AppLevel _app1m = new(60, 1440);
        private readonly AppLevel _app10m = new(600, 1008);

        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetworkSwitcherWidget");
        private static readonly string LegacyPath = Path.Combine(Dir, "history.json");

        private readonly string _legacyPath = LegacyPath;
        private string _path = LegacyPath;
        private string _profileKey = "";
        private bool _legacyLoaded;

        public string ProfileKey => _profileKey;

        /// <summary>Returns the history file used by a network profile.</summary>
        public static string ProfileFilePath(string profileKey)
        {
            var sb = new System.Text.StringBuilder("history_");
            foreach (char c in profileKey ?? "")
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '-');
            return Path.Combine(Dir, sb + ".json");
        }

        /// <summary>
        /// Switches the in-memory history to the given network profile: the current
        /// profile's data is saved, then that profile's saved history is loaded.
        /// Before the first profile is known the legacy history.json is used and
        /// migrated into the first profile that becomes active.
        /// </summary>
        public void SetProfile(string profileKey)
        {
            profileKey ??= "";
            if (string.Equals(_profileKey, profileKey, StringComparison.OrdinalIgnoreCase)) return;

            if (string.IsNullOrEmpty(_profileKey) && _legacyLoaded)
            {
                _legacyLoaded = false;
                _profileKey = profileKey;
                _path = ProfileFilePath(profileKey);
                if (File.Exists(_path))
                {
                    ResetState();
                    LoadFrom(_path);
                }
                else
                {
                    _dirty = true;
                    SaveNow();
                    try { File.Delete(_legacyPath); } catch { }
                }
                return;
            }

            SaveNow();
            _profileKey = profileKey;
            _path = ProfileFilePath(profileKey);
            ResetState();
            LoadFrom(_path);
        }

        private void ResetState()
        {
            _seconds.Clear();
            _minutes.Clear();
            _tens.Clear();
            _curMinuteKey = -1;
            _minD = _minU = 0;
            _minN = 0;
            _curTenKey = -1;
            _tenD = _tenU = 0;
            _tenN = 0;
            _lastSaveUtc = DateTime.MinValue;
            _dirty = false;
            _appsByKey.Clear();
            _appsById.Clear();
            _nextAppId = 1;
            _app5s.Reset();
            _app1m.Reset();
            _app10m.Reset();
        }

        private sealed class AppMetaDto
        {
            public int Id { get; set; }
            public string Key { get; set; } = "";
            public string Name { get; set; } = "";
            public string AppName { get; set; } = "";
            public string FilePath { get; set; } = "";
            public bool IsSystem { get; set; }
        }

        private sealed class AppBucketDto
        {
            public long T { get; set; }
            // Each entry: [appId, downKbps, upKbps]
            public List<double[]> A { get; set; } = new();
        }

        private sealed class HistoryFile
        {
            public int Version { get; set; } = 2;
            public List<HistorySample> Seconds { get; set; } = new();
            public List<HistorySample> Minutes { get; set; } = new();
            public List<HistorySample> Tens { get; set; } = new();
            public List<AppMetaDto> Apps { get; set; } = new();
            public List<AppBucketDto> App5s { get; set; } = new();
            public List<AppBucketDto> App1m { get; set; } = new();
            public List<AppBucketDto> App10m { get; set; } = new();
        }

        public ActivityHistory()
        {
            LoadFrom(_path);
            _legacyLoaded = File.Exists(_legacyPath);
        }

        public static long ToUnix(DateTime time) =>
            new DateTimeOffset(time.ToUniversalTime()).ToUnixTimeSeconds();

        public static TimeSpan WindowOf(HistoryRange range) => range switch
        {
            HistoryRange.Last30Minutes => TimeSpan.FromMinutes(30),
            HistoryRange.LastHour => TimeSpan.FromHours(1),
            HistoryRange.Last24Hours => TimeSpan.FromHours(24),
            _ => TimeSpan.FromDays(7)
        };

        /// <summary>Maximum gap (seconds) between points before the curve breaks.</summary>
        public static double GapSecondsOf(HistoryRange range) => range switch
        {
            HistoryRange.Last30Minutes => 15,
            HistoryRange.LastHour => 15,
            HistoryRange.Last24Hours => 300,
            _ => 2400
        };

        public void AddSecond(
            DateTime utcNow, double downKbps, double upKbps,
            IReadOnlyList<ProcessNetUsage>? apps = null)
        {
            if (double.IsNaN(downKbps) || downKbps < 0) downKbps = 0;
            if (double.IsNaN(upKbps) || upKbps < 0) upKbps = 0;

            long t = ToUnix(utcNow);

            // Manual refreshes can sample twice within the same second.
            if (_seconds.Count > 0 && _seconds[^1].T == t)
            {
                _seconds[^1].D = downKbps;
                _seconds[^1].U = upKbps;
                _dirty = true;
                MaybeSave(utcNow);
                return;
            }

            _seconds.Add(new HistorySample { T = t, D = downKbps, U = upKbps });
            if (_seconds.Count > MaxSeconds)
                _seconds.RemoveRange(0, _seconds.Count - MaxSeconds);

            long minuteKey = t / 60;
            if (_curMinuteKey != minuteKey)
            {
                if (_curMinuteKey >= 0 && _minN > 0)
                {
                    _minutes.Add(new HistorySample
                    {
                        T = _curMinuteKey * 60,
                        D = _minD / _minN,
                        U = _minU / _minN
                    });
                    if (_minutes.Count > MaxMinutes)
                        _minutes.RemoveRange(0, _minutes.Count - MaxMinutes);
                }
                _curMinuteKey = minuteKey;
                _minD = 0;
                _minU = 0;
                _minN = 0;
            }
            _minD += downKbps;
            _minU += upKbps;
            _minN++;

            long tenKey = t / 600;
            if (_curTenKey != tenKey)
            {
                if (_curTenKey >= 0 && _tenN > 0)
                {
                    _tens.Add(new HistorySample
                    {
                        T = _curTenKey * 600,
                        D = _tenD / _tenN,
                        U = _tenU / _tenN
                    });
                    if (_tens.Count > MaxTens)
                        _tens.RemoveRange(0, _tens.Count - MaxTens);
                }
                _curTenKey = tenKey;
                _tenD = 0;
                _tenU = 0;
                _tenN = 0;
            }
            _tenD += downKbps;
            _tenU += upKbps;
            _tenN++;

            _app5s.Add(this, t, apps);
            _app1m.Add(this, t, apps);
            _app10m.Add(this, t, apps);

            _dirty = true;
            MaybeSave(utcNow);
        }

        private void MaybeSave(DateTime utcNow)
        {
            if ((utcNow - _lastSaveUtc).TotalSeconds < 30) return;
            _lastSaveUtc = utcNow;
            SaveNow();
        }

        private int GetOrAddApp(AppAccEntry entry)
        {
            return GetOrAddApp(entry.Key, entry.Name, entry.AppName, entry.FilePath, entry.IsSystem);
        }

        private int GetOrAddApp(string key, string name, string appName, string filePath, bool isSystem)
        {
            if (_appsByKey.TryGetValue(key, out var existing)) return existing.Id;
            var meta = new AppMeta
            {
                Id = _nextAppId++,
                Key = key,
                Name = name,
                AppName = appName,
                FilePath = filePath,
                IsSystem = isSystem
            };
            _appsByKey[key] = meta;
            _appsById[meta.Id] = meta;
            return meta.Id;
        }

        /// <summary>Returns the total-activity samples inside the requested range, oldest first.</summary>
        public IReadOnlyList<HistorySample> GetSeries(HistoryRange range, DateTime utcNow)
        {
            long now = ToUnix(utcNow);
            long window = (long)WindowOf(range).TotalSeconds;
            long start = now - window;

            var result = new List<HistorySample>();
            switch (range)
            {
                case HistoryRange.Last30Minutes:
                case HistoryRange.LastHour:
                    foreach (var s in _seconds)
                        if (s.T >= start && s.T <= now) result.Add(s);
                    break;

                case HistoryRange.Last24Hours:
                    foreach (var s in _minutes)
                        if (s.T >= start && s.T <= now) result.Add(s);
                    if (_curMinuteKey >= 0 && _minN > 0 && _curMinuteKey * 60 >= start)
                    {
                        result.Add(new HistorySample
                        {
                            T = _curMinuteKey * 60,
                            D = _minD / _minN,
                            U = _minU / _minN
                        });
                    }
                    break;

                case HistoryRange.LastWeek:
                    foreach (var s in _tens)
                        if (s.T >= start && s.T <= now) result.Add(s);
                    if (_curTenKey >= 0 && _tenN > 0 && _curTenKey * 600 >= start)
                    {
                        result.Add(new HistorySample
                        {
                            T = _curTenKey * 600,
                            D = _tenD / _tenN,
                            U = _tenU / _tenN
                        });
                    }
                    break;
            }
            return result;
        }

        /// <summary>
        /// Returns the top five applications by average download and by average
        /// upload speed over the requested range, each with its per-bucket curve.
        /// </summary>
        public AppHistoryTop GetTopApps(HistoryRange range, DateTime utcNow)
        {
            AppLevel level;
            int windowSeconds;
            switch (range)
            {
                case HistoryRange.Last30Minutes:
                    level = _app5s;
                    windowSeconds = 30 * 60;
                    break;
                case HistoryRange.LastHour:
                    level = _app5s;
                    windowSeconds = 3600;
                    break;
                case HistoryRange.Last24Hours:
                    level = _app1m;
                    windowSeconds = 24 * 3600;
                    break;
                default:
                    level = _app10m;
                    windowSeconds = 7 * 24 * 3600;
                    break;
            }

            int bucketSeconds = level.BucketSeconds;
            int bucketCount = windowSeconds / bucketSeconds;
            long now = ToUnix(utcNow);
            long endBucket = now / bucketSeconds * bucketSeconds;
            long startBucket = endBucket - (long)(bucketCount - 1) * bucketSeconds;

            var lookup = level.BuildLookup(this, startBucket, endBucket);

            var downSums = new Dictionary<int, double>();
            var upSums = new Dictionary<int, double>();
            foreach (var bucket in lookup.Values)
            {
                foreach (var pair in bucket.Apps)
                {
                    downSums.TryGetValue(pair.Key, out double d);
                    downSums[pair.Key] = d + pair.Value.Down;
                    upSums.TryGetValue(pair.Key, out double u);
                    upSums[pair.Key] = u + pair.Value.Up;
                }
            }

            List<int> TopIds(Dictionary<int, double> sums) => sums
                .Where(kv => kv.Value > 0)
                .OrderByDescending(kv => kv.Value)
                .Take(5)
                .Select(kv => kv.Key)
                .ToList();

            AppHistorySeries BuildSeries(int id, bool download, double totalKbpsSum)
            {
                _appsById.TryGetValue(id, out var meta);
                var values = new double[bucketCount];
                for (int i = 0; i < bucketCount; i++)
                {
                    long t = startBucket + (long)i * bucketSeconds;
                    if (lookup.TryGetValue(t, out var bucket) &&
                        bucket.Apps.TryGetValue(id, out var v))
                    {
                        values[i] = download ? v.Down : v.Up;
                    }
                }
                string name = meta?.Name ?? "";
                string appName = meta?.AppName ?? "";
                if (string.IsNullOrEmpty(appName)) appName = name;
                return new AppHistorySeries
                {
                    Name = name,
                    AppName = appName,
                    FilePath = meta?.FilePath ?? "",
                    IsSystem = meta?.IsSystem ?? false,
                    AverageKbps = totalKbpsSum / bucketCount,
                    Values = values
                };
            }

            var downloadTop = TopIds(downSums)
                .Select(id => BuildSeries(id, true, downSums[id]))
                .ToList();
            var uploadTop = TopIds(upSums)
                .Select(id => BuildSeries(id, false, upSums[id]))
                .ToList();

            return new AppHistoryTop
            {
                BucketCount = bucketCount,
                Download = downloadTop,
                Upload = uploadTop
            };
        }

        public void SaveNow()
        {
            if (!_dirty && File.Exists(_path)) return;
            try
            {
                Directory.CreateDirectory(Dir);
                var file = new HistoryFile
                {
                    Seconds = _seconds,
                    Minutes = _minutes,
                    Tens = _tens,
                    Apps = _appsById.Values
                        .OrderBy(a => a.Id)
                        .Select(a => new AppMetaDto
                        {
                            Id = a.Id,
                            Key = a.Key,
                            Name = a.Name,
                            AppName = a.AppName,
                            FilePath = a.FilePath,
                            IsSystem = a.IsSystem
                        })
                        .ToList(),
                    App5s = ToDto(_app5s.Buckets),
                    App1m = ToDto(_app1m.Buckets),
                    App10m = ToDto(_app10m.Buckets)
                };
                string json = JsonSerializer.Serialize(file);
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _path, true);
                _dirty = false;
            }
            catch
            {
                // History persistence is best-effort.
            }
        }

        private static List<AppBucketDto> ToDto(List<AppBucket> buckets)
        {
            var list = new List<AppBucketDto>(buckets.Count);
            foreach (var bucket in buckets)
            {
                var dto = new AppBucketDto { T = bucket.T };
                foreach (var pair in bucket.Apps)
                {
                    dto.A.Add(new[] { (double)pair.Key, pair.Value.Down, pair.Value.Up });
                }
                list.Add(dto);
            }
            return list;
        }

        private static void FromDto(List<AppBucketDto>? dtos, AppLevel level)
        {
            if (dtos is null) return;
            foreach (var dto in dtos)
            {
                var bucket = new AppBucket { T = dto.T };
                foreach (var entry in dto.A)
                {
                    if (entry.Length < 3) continue;
                    int id = (int)entry[0];
                    bucket.Apps[id] = (entry[1], entry[2]);
                }
                if (bucket.Apps.Count > 0) level.Buckets.Add(bucket);
            }
            level.Buckets.Sort((a, b) => a.T.CompareTo(b.T));
            if (level.Buckets.Count > level.MaxBuckets)
                level.Buckets.RemoveRange(0, level.Buckets.Count - level.MaxBuckets);
        }

        private void LoadFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(path));
                if (file is null) return;
                if (file.Seconds is not null)
                {
                    _seconds.AddRange(file.Seconds);
                    Trim(_seconds, MaxSeconds);
                }
                if (file.Minutes is not null)
                {
                    _minutes.AddRange(file.Minutes);
                    Trim(_minutes, MaxMinutes);
                }
                if (file.Tens is not null)
                {
                    _tens.AddRange(file.Tens);
                    Trim(_tens, MaxTens);
                }
                if (file.Apps is not null)
                {
                    foreach (var a in file.Apps)
                    {
                        if (string.IsNullOrEmpty(a.Key)) continue;
                        var meta = new AppMeta
                        {
                            Id = a.Id,
                            Key = a.Key,
                            Name = a.Name,
                            AppName = a.AppName,
                            FilePath = a.FilePath,
                            IsSystem = a.IsSystem
                        };
                        _appsByKey[meta.Key] = meta;
                        _appsById[meta.Id] = meta;
                        if (meta.Id >= _nextAppId) _nextAppId = meta.Id + 1;
                    }
                }
                FromDto(file.App5s, _app5s);
                FromDto(file.App1m, _app1m);
                FromDto(file.App10m, _app10m);
            }
            catch
            {
                // Corrupt or unreadable history: start fresh.
            }
        }

        private static void Trim(List<HistorySample> list, int max)
        {
            if (list.Count > max) list.RemoveRange(0, list.Count - max);
        }
    }
}
