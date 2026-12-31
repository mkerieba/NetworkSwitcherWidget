using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Slide-out side panel: total network activity plus the top five applications
    /// by download/upload, shown either live (10-second window) or for a historical
    /// range selected from the header dropdown (30 min / 1 h / 24 h / 1 week).
    /// </summary>
    public partial class SidePanelWindow : Window
    {
        private sealed class Slot
        {
            public string Key = "";
            public string Name = "";
            public string AppName = "";
            public string FilePath = "";
            public bool IsSystem;
            public ImageSource? Icon;
            public double Speed;
            public bool Active => !string.IsNullOrEmpty(Key);
        }

        private readonly Slot[] _downSlots = NewSlots();
        private readonly Slot[] _upSlots = NewSlots();
        private readonly Slot[] _histDownSlots = NewSlots();
        private readonly Slot[] _histUpSlots = NewSlots();

        private readonly TextBlock[] _downNames = new TextBlock[5];
        private readonly TextBlock[] _downValues = new TextBlock[5];
        private readonly TextBlock[] _upNames = new TextBlock[5];
        private readonly TextBlock[] _upValues = new TextBlock[5];
        private readonly TextBlock[] _histDownNames = new TextBlock[5];
        private readonly TextBlock[] _histDownValues = new TextBlock[5];
        private readonly TextBlock[] _histUpNames = new TextBlock[5];
        private readonly TextBlock[] _histUpValues = new TextBlock[5];

        private readonly Image[] _downIcons = new Image[5];
        private readonly Image[] _upIcons = new Image[5];
        private readonly Image[] _histDownIcons = new Image[5];
        private readonly Image[] _histUpIcons = new Image[5];

        private ActivityHistory? _history;
        private HistoryRange _range = HistoryRange.Last30Minutes;
        private bool _liveMode = true;
        private bool _historySeriesEmpty = true;

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }

        private static Slot[] NewSlots()
        {
            var slots = new Slot[5];
            for (int i = 0; i < 5; i++) slots[i] = new Slot();
            return slots;
        }

        public SidePanelWindow()
        {
            InitializeComponent();
            BuildLegend(LegendDown, _downNames, _downValues, _downIcons);
            BuildLegend(LegendUp, _upNames, _upValues, _upIcons);
            BuildLegend(HistDownLegend, _histDownNames, _histDownValues, _histDownIcons);
            BuildLegend(HistUpLegend, _histUpNames, _histUpValues, _histUpIcons);
            ApplyLanguage();
            ApplyMode();
        }

        public void SetHistory(ActivityHistory history)
        {
            _history = history;
        }

        private void BuildLegend(
            StackPanel container, TextBlock[] names, TextBlock[] values, Image[] icons)
        {
            var nameBrush = (Brush)FindResource("TextPrimary");
            var valueBrush = (Brush)FindResource("TextMuted");
            for (int i = 0; i < 5; i++)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = new SolidColorBrush(MultiLineChart.PaletteColors[i])
                };
                Grid.SetColumn(dot, 0);

                var icon = new Image
                {
                    Width = 15,
                    Height = 15,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 4, 0),
                    Visibility = Visibility.Collapsed
                };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                Grid.SetColumn(icon, 1);

                var name = new TextBlock
                {
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 10.5,
                    Foreground = nameBrush,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(name, 2);

                var value = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    Foreground = valueBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(value, 3);

                row.Children.Add(dot);
                row.Children.Add(icon);
                row.Children.Add(name);
                row.Children.Add(value);
                container.Children.Add(row);

                names[i] = name;
                values[i] = value;
                icons[i] = icon;
            }
        }

        public void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            TbPanelTitle.Text = Loc.Get("SideActivityTitle");
            TbTopDownTitle.Text = Loc.Get("SideTopDownload");
            TbTopUpTitle.Text = Loc.Get("SideTopUpload");
            TbLegendDownload.Text = Loc.Get("HistoryDownload");
            TbLegendUpload.Text = Loc.Get("HistoryUpload");
            TbHistEmpty.Text = Loc.Get("HistoryEmpty");

            RangeOptLive.Content = Loc.Get("RangeLive");
            RangeOpt30m.Content = Loc.Get("HistoryRange30m");
            RangeOpt1h.Content = Loc.Get("HistoryRange1h");
            RangeOpt24h.Content = Loc.Get("HistoryRange24h");
            RangeOpt1w.Content = Loc.Get("HistoryRange1w");

            FillLegend(_downSlots, _downNames, _downValues, _downIcons);
            FillLegend(_upSlots, _upNames, _upValues, _upIcons);
            FillLegend(_histDownSlots, _histDownNames, _histDownValues, _histDownIcons);
            FillLegend(_histUpSlots, _histUpNames, _histUpValues, _histUpIcons);
            UpdateRangeButton();
            if (!_liveMode) RefreshHistory();
        }

        public void PushTotal(double downKbps, double upKbps)
        {
            TotalChart.AddSample(downKbps, upKbps);
            TbTotalDown.Text = "↓ " + FormatSpeed(downKbps);
            TbTotalUp.Text = "↑ " + FormatSpeed(upKbps);
            if (!_liveMode) RefreshHistory();
        }

        public void ResetTotal()
        {
            TotalChart.Reset();
            TbTotalDown.Text = "↓ 0 Kbps";
            TbTotalUp.Text = "↑ 0 Kbps";
        }

        private static string AppKey(ProcessNetUsage app)
        {
            return string.IsNullOrEmpty(app.FilePath)
                ? "n:" + app.Name
                : app.FilePath.ToLowerInvariant();
        }

        public void PushApps(IReadOnlyList<ProcessNetUsage> apps)
        {
            // Combine all processes that belong to the same application.
            var first = new Dictionary<string, ProcessNetUsage>(StringComparer.OrdinalIgnoreCase);
            var sums = new Dictionary<string, (double Down, double Up)>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps)
            {
                string key = AppKey(app);
                if (!sums.TryGetValue(key, out var sum))
                {
                    first[key] = app;
                    sums[key] = (app.DownloadKbps, app.UploadKbps);
                }
                else
                {
                    sums[key] = (sum.Down + app.DownloadKbps, sum.Up + app.UploadKbps);
                }
            }

            var combined = new List<ProcessNetUsage>(first.Count);
            foreach (var pair in first)
            {
                var app = pair.Value;
                var sum = sums[pair.Key];
                combined.Add(new ProcessNetUsage
                {
                    Pid = app.Pid,
                    Name = app.Name,
                    AppName = app.AppName,
                    FileName = app.FileName,
                    FilePath = app.FilePath,
                    IsSystem = app.IsSystem,
                    DownloadKbps = sum.Down,
                    UploadKbps = sum.Up
                });
            }

            UpdateLiveChart(combined, download: true, _downSlots, TopDownChart, _downNames, _downValues, _downIcons);
            UpdateLiveChart(combined, download: false, _upSlots, TopUpChart, _upNames, _upValues, _upIcons);
        }

        private void UpdateLiveChart(
            IReadOnlyList<ProcessNetUsage> apps, bool download,
            Slot[] slots, MultiLineChart chart, TextBlock[] names, TextBlock[] values, Image[] icons)
        {
            var top = new List<ProcessNetUsage>();
            foreach (var app in apps.OrderByDescending(a => download ? a.DownloadKbps : a.UploadKbps))
            {
                double speed = download ? app.DownloadKbps : app.UploadKbps;
                if (speed <= 0) continue;
                top.Add(app);
                if (top.Count == 5) break;
            }

            var topKeys = new HashSet<string>(top.Select(AppKey), StringComparer.OrdinalIgnoreCase);
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool[] reset = new bool[5];

            for (int i = 0; i < 5; i++)
            {
                if (slots[i].Active && topKeys.Contains(slots[i].Key) && assigned.Add(slots[i].Key))
                    continue;
                if (slots[i].Active) reset[i] = true;
                ClearSlot(slots[i]);
            }

            foreach (var app in top)
            {
                string key = AppKey(app);
                if (assigned.Contains(key)) continue;
                int free = Array.FindIndex(slots, s => !s.Active);
                if (free < 0) break;
                slots[free].Key = key;
                slots[free].Name = app.Name;
                slots[free].AppName = DisplayNameOf(app.Name, app.AppName);
                slots[free].FilePath = app.FilePath;
                slots[free].IsSystem = app.IsSystem;
                slots[free].Icon = AppIconProvider.GetIcon(app.Name, app.FilePath, app.IsSystem);
                reset[free] = true;
                assigned.Add(key);
            }

            double[] sample = new double[5];
            for (int i = 0; i < 5; i++)
            {
                double speed = 0;
                if (slots[i].Active)
                {
                    foreach (var app in top)
                    {
                        if (!string.Equals(AppKey(app), slots[i].Key, StringComparison.OrdinalIgnoreCase))
                            continue;
                        speed = download ? app.DownloadKbps : app.UploadKbps;
                        break;
                    }
                }
                slots[i].Speed = speed;
                sample[i] = speed;
            }

            chart.Push(sample, reset);
            FillLegend(slots, names, values, icons);
        }

        private static void ClearSlot(Slot slot)
        {
            slot.Key = "";
            slot.Name = "";
            slot.AppName = "";
            slot.FilePath = "";
            slot.IsSystem = false;
            slot.Icon = null;
            slot.Speed = 0;
        }

        private static string DisplayNameOf(string processName, string appName)
        {
            if (!string.IsNullOrEmpty(processName) &&
                processName.StartsWith("PID ", StringComparison.Ordinal))
                return Loc.Get("UnknownApp");
            return string.IsNullOrEmpty(appName) ? processName : appName;
        }

        private static void FillLegend(
            Slot[] slots, TextBlock[] names, TextBlock[] values, Image[] icons)
        {
            for (int i = 0; i < 5; i++)
            {
                bool has = slots[i].Active;
                names[i].Text = has ? slots[i].AppName : Loc.Get("SideNoApp");
                names[i].ToolTip = has && !string.IsNullOrEmpty(slots[i].FilePath)
                    ? slots[i].FilePath
                    : null;
                values[i].Text = has && slots[i].Speed > 0 ? FormatSpeed(slots[i].Speed) : "";
                if (has && slots[i].Icon is not null)
                {
                    icons[i].Source = slots[i].Icon;
                    icons[i].Visibility = Visibility.Visible;
                }
                else
                {
                    icons[i].Source = null;
                    icons[i].Visibility = Visibility.Collapsed;
                }
            }
        }

        private static string FormatSpeed(double kbps)
        {
            if (kbps >= 1_000_000) return $"{kbps / 1_000_000:0.0} Gbps";
            if (kbps >= 1000) return $"{kbps / 1000:0.0} Mbps";
            if (kbps >= 10) return $"{kbps:0} Kbps";
            if (kbps >= 0.1) return $"{kbps:0.0} Kbps";
            if (kbps > 0) return "<0.1 Kbps";
            return "0 Kbps";
        }

        // ---------- range / history ----------

        private void Range_Click(object sender, RoutedEventArgs e)
        {
            RangePopup.IsOpen = !RangePopup.IsOpen;
        }

        private void RangeOption_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string tag)
            {
                if (tag == "Live")
                {
                    _liveMode = true;
                }
                else if (Enum.TryParse(tag, out HistoryRange range))
                {
                    _range = range;
                    _liveMode = false;
                }
            }
            RangePopup.IsOpen = false;
            ApplyMode();
            if (!_liveMode) RefreshHistory();
        }

        private static string RangeLabelKey(HistoryRange range) => range switch
        {
            HistoryRange.Last30Minutes => "HistoryRange30m",
            HistoryRange.LastHour => "HistoryRange1h",
            HistoryRange.Last24Hours => "HistoryRange24h",
            _ => "HistoryRange1w"
        };

        private string CurrentRangeLabel() =>
            _liveMode ? Loc.Get("RangeLive") : Loc.Get(RangeLabelKey(_range));

        private void UpdateRangeButton()
        {
            BtnRange.Content = CurrentRangeLabel() + "  ▾";
        }

        private void ApplyMode()
        {
            bool live = _liveMode;
            TotalChart.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            HistoryChartView.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            TbHistEmpty.Visibility = (!live && _historySeriesEmpty) ? Visibility.Visible : Visibility.Collapsed;

            LiveTotals.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            TbHistStats.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            LegendTotal.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            HistAxis.Visibility = live ? Visibility.Collapsed : Visibility.Visible;

            TopDownChart.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            HistDownChart.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            TopUpChart.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            HistUpChart.Visibility = live ? Visibility.Collapsed : Visibility.Visible;

            LegendDown.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            LegendUp.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            HistDownLegend.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            HistUpLegend.Visibility = live ? Visibility.Collapsed : Visibility.Visible;

            UpdateRangeButton();
        }

        private void RefreshHistory()
        {
            if (_liveMode) return;
            UpdateRangeButton();

            var now = DateTime.UtcNow;
            var window = ActivityHistory.WindowOf(_range);
            var start = now - window;

            IReadOnlyList<HistorySample> series = _history?.GetSeries(_range, now)
                                                  ?? Array.Empty<HistorySample>();
            HistoryChartView.SetSeries(series, start, now, ActivityHistory.GapSecondsOf(_range));

            double peakDown = 0, peakUp = 0;
            foreach (var sample in series)
            {
                if (sample.D > peakDown) peakDown = sample.D;
                if (sample.U > peakUp) peakUp = sample.U;
            }
            TbHistStats.Text = Loc.Format("HistoryPeak", FormatSpeed(peakDown), FormatSpeed(peakUp));

            bool empty = series.Count == 0;
            _historySeriesEmpty = empty;
            TbHistEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            TbHistEmpty.Text = Loc.Get("HistoryEmpty");
            TbHistStart.Text = FormatAxisTime(start);
            TbHistEnd.Text = FormatAxisTime(now);

            AppHistoryTop top = _history?.GetTopApps(_range, now) ?? new AppHistoryTop();
            FillHistoryApps(top, download: true);
            FillHistoryApps(top, download: false);
        }

        private void FillHistoryApps(AppHistoryTop top, bool download)
        {
            IReadOnlyList<AppHistorySeries> items = download ? top.Download : top.Upload;
            Slot[] slots = download ? _histDownSlots : _histUpSlots;
            TextBlock[] names = download ? _histDownNames : _histUpNames;
            TextBlock[] values = download ? _histDownValues : _histUpValues;
            Image[] icons = download ? _histDownIcons : _histUpIcons;
            HistoryMultiChart chart = download ? HistDownChart : HistUpChart;

            var series = new List<double[]>();
            for (int i = 0; i < 5; i++)
            {
                ClearSlot(slots[i]);
                if (i >= items.Count) continue;
                AppHistorySeries item = items[i];
                slots[i].Key = string.IsNullOrEmpty(item.FilePath)
                    ? "n:" + item.Name
                    : item.FilePath.ToLowerInvariant();
                slots[i].Name = item.Name;
                slots[i].AppName = DisplayNameOf(item.Name, item.AppName);
                slots[i].FilePath = item.FilePath;
                slots[i].IsSystem = item.IsSystem;
                slots[i].Icon = AppIconProvider.GetIcon(item.Name, item.FilePath, item.IsSystem);
                slots[i].Speed = item.AverageKbps;
                series.Add(item.Values);
            }

            chart.SetSeries(series, top.BucketCount);
            FillLegend(slots, names, values, icons);
        }

        private string FormatAxisTime(DateTime utc)
        {
            var local = utc.ToLocalTime();
            return _range switch
            {
                HistoryRange.Last30Minutes or HistoryRange.LastHour => local.ToString("HH:mm"),
                HistoryRange.Last24Hours => local.ToString("MM/dd HH:mm"),
                _ => local.ToString("MM/dd")
            };
        }

        // ---------- sliding animation ----------

        public void ShowPanel(bool fromRight, double left, double top)
        {
            bool sameSide = IsVisible && FromRight == fromRight;
            FromRight = fromRight;
            Left = left;
            Top = top;

            if (!IsVisible)
            {
                SlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
                SlideTransform.X = fromRight ? Width : -Width;
                Show();
            }
            else if (!sameSide)
            {
                SlideTransform.X = fromRight ? Width : -Width;
            }

            IsShown = true;
            var anim = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(170),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            SlideTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        public void SetPosition(double left, double top)
        {
            Left = left;
            Top = top;
        }

        public void HidePanel()
        {
            if (!IsVisible) return;
            IsShown = false;
            RangePopup.IsOpen = false;
            _liveMode = true;
            ApplyMode();

            double target = FromRight ? Width : -Width;
            var anim = new DoubleAnimation
            {
                To = target,
                Duration = TimeSpan.FromMilliseconds(140),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            anim.Completed += (_, _) =>
            {
                if (!IsShown) Hide();
            };
            SlideTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }
    }
}
