using System;
using System.Collections.Generic;
using System.IO;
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

    /// <summary>
    /// Rolling multi-resolution history of total network activity, persisted to
    /// %APPDATA%\NetworkSwitcherWidget\history.json:
    ///   - 1-second samples for the last hour (covers the 30-minute and 1-hour views)
    ///   - 1-minute averages for the last 24 hours
    ///   - 10-minute averages for the last 7 days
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

        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NetworkSwitcherWidget");
        private static readonly string FilePath = Path.Combine(Dir, "history.json");

        private sealed class HistoryFile
        {
            public int Version { get; set; } = 1;
            public List<HistorySample> Seconds { get; set; } = new();
            public List<HistorySample> Minutes { get; set; } = new();
            public List<HistorySample> Tens { get; set; } = new();
        }

        public ActivityHistory()
        {
            Load();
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

        public void AddSecond(DateTime utcNow, double downKbps, double upKbps)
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

            _dirty = true;
            MaybeSave(utcNow);
        }

        private void MaybeSave(DateTime utcNow)
        {
            if ((utcNow - _lastSaveUtc).TotalSeconds < 30) return;
            _lastSaveUtc = utcNow;
            SaveNow();
        }

        /// <summary>Returns the samples inside the requested range, oldest first.</summary>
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

        public void SaveNow()
        {
            if (!_dirty && File.Exists(FilePath)) return;
            try
            {
                Directory.CreateDirectory(Dir);
                var file = new HistoryFile
                {
                    Seconds = _seconds,
                    Minutes = _minutes,
                    Tens = _tens
                };
                string json = JsonSerializer.Serialize(file);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, FilePath, true);
                _dirty = false;
            }
            catch
            {
                // History persistence is best-effort.
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(FilePath));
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
