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
    /// Slide-out side panel: total network activity, top five applications by
    /// download/upload over the last 10 seconds, and a history view with
    /// 30-minute / 1-hour / 24-hour / 1-week curves.
    /// </summary>
    public partial class SidePanelWindow : Window
    {
        private sealed class Slot
        {
            public int Pid = -1;
            public string Name = "";
            public string AppName = "";
            public string FilePath = "";
            public bool IsSystem;
            public ImageSource? Icon;
            public double Speed;
        }

        private readonly Slot[] _downSlots = new Slot[5];
        private readonly Slot[] _upSlots = new Slot[5];
        private readonly TextBlock[] _downNames = new TextBlock[5];
        private readonly TextBlock[] _downValues = new TextBlock[5];
        private readonly TextBlock[] _upNames = new TextBlock[5];
        private readonly TextBlock[] _upValues = new TextBlock[5];
        private readonly Image[] _downIcons = new Image[5];
        private readonly Image[] _upIcons = new Image[5];

        private ActivityHistory? _history;
        private HistoryRange _range = HistoryRange.Last30Minutes;

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }
        public bool IsHistoryOpen => HistoryView.Visibility == Visibility.Visible;

        public SidePanelWindow()
        {
            InitializeComponent();
            for (int i = 0; i < 5; i++)
            {
                _downSlots[i] = new Slot();
                _upSlots[i] = new Slot();
            }
            BuildLegend(LegendDown, _downNames, _downValues, _downIcons);
            BuildLegend(LegendUp, _upNames, _upValues, _upIcons);
            ApplyLanguage();
        }

        public void SetHistory(ActivityHistory history)
        {
            _history = history;
        }

        private void BuildLegend(StackPanel container, TextBlock[] names, TextBlock[] values, Image[] icons)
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
            BtnHistory.Content = Loc.Get("SideHistory");
            TbHistTitle.Text = Loc.Get("HistoryTitle");
            BtnHistClose.Content = Loc.Get("AboutClose");
            TbHistLegendDown.Text = Loc.Get("HistoryDownload");
            TbHistLegendUp.Text = Loc.Get("HistoryUpload");
            TbHistEmpty.Text = Loc.Get("HistoryEmpty");
            RangeOpt30m.Content = Loc.Get("HistoryRange30m");
            RangeOpt1h.Content = Loc.Get("HistoryRange1h");
            RangeOpt24h.Content = Loc.Get("HistoryRange24h");
            RangeOpt1w.Content = Loc.Get("HistoryRange1w");
            UpdateRangeButton();
            FillLegend(_downSlots, _downNames, _downValues, _downIcons);
            FillLegend(_upSlots, _upNames, _upValues, _upIcons);
            if (IsHistoryOpen) RefreshHistory();
        }

        public void PushTotal(double downKbps, double upKbps)
        {
            TotalChart.AddSample(downKbps, upKbps);
            TbTotalDown.Text = "↓ " + FormatSpeed(downKbps);
            TbTotalUp.Text = "↑ " + FormatSpeed(upKbps);
            if (IsHistoryOpen) RefreshHistory();
        }

        public void ResetTotal()
        {
            TotalChart.Reset();
            TbTotalDown.Text = "↓ 0 Kbps";
            TbTotalUp.Text = "↑ 0 Kbps";
        }

        public void PushApps(IReadOnlyList<ProcessNetUsage> apps)
        {
            UpdateAppChart(apps, download: true, _downSlots, TopDownChart, _downNames, _downValues, _downIcons);
            UpdateAppChart(apps, download: false, _upSlots, TopUpChart, _upNames, _upValues, _upIcons);
        }

        private void UpdateAppChart(
            IReadOnlyList<ProcessNetUsage> apps, bool download,
            Slot[] slots, MultiLineChart chart, TextBlock[] names, TextBlock[] values, Image[] icons)
        {
            // Rank the applications by their average speed over the last 10 seconds.
            var top = new List<ProcessNetUsage>();
            foreach (var app in apps.OrderByDescending(a => download ? a.DownloadKbps : a.UploadKbps))
            {
                double speed = download ? app.DownloadKbps : app.UploadKbps;
                if (speed <= 0) continue;
                top.Add(app);
                if (top.Count == 5) break;
            }

            var topPids = new HashSet<int>(top.Select(t => t.Pid));
            var assigned = new HashSet<int>();
            bool[] reset = new bool[5];

            // Keep slots whose application is still in the top five.
            for (int i = 0; i < 5; i++)
            {
                if (slots[i].Pid >= 0 && topPids.Contains(slots[i].Pid) && assigned.Add(slots[i].Pid))
                    continue;
                if (slots[i].Pid >= 0) reset[i] = true;
                slots[i].Pid = -1;
                slots[i].Name = "";
                slots[i].AppName = "";
                slots[i].FilePath = "";
                slots[i].IsSystem = false;
                slots[i].Icon = null;
            }

            // Fill free slots with the new entries.
            foreach (var app in top)
            {
                if (assigned.Contains(app.Pid)) continue;
                int free = Array.FindIndex(slots, s => s.Pid < 0);
                if (free < 0) break;
                slots[free].Pid = app.Pid;
                slots[free].Name = app.Name;
                slots[free].AppName = string.IsNullOrEmpty(app.AppName) ? app.Name : app.AppName;
                slots[free].FilePath = app.FilePath;
                slots[free].IsSystem = app.IsSystem;
                slots[free].Icon = AppIconProvider.GetIcon(app.Name, app.FilePath, app.IsSystem);
                reset[free] = true;
                assigned.Add(app.Pid);
            }

            double[] sample = new double[5];
            for (int i = 0; i < 5; i++)
            {
                double speed = 0;
                if (slots[i].Pid >= 0)
                {
                    foreach (var app in top)
                    {
                        if (app.Pid != slots[i].Pid) continue;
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

        private static void FillLegend(Slot[] slots, TextBlock[] names, TextBlock[] values, Image[] icons)
        {
            for (int i = 0; i < 5; i++)
            {
                bool has = slots[i].Pid >= 0;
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
            return $"{kbps:0} Kbps";
        }

        // ---------- activity history ----------

        private void History_Click(object sender, RoutedEventArgs e)
        {
            RangePopup.IsOpen = false;
            HistoryView.Visibility = Visibility.Visible;
            RefreshHistory();
        }

        private void HistoryClose_Click(object sender, RoutedEventArgs e)
        {
            RangePopup.IsOpen = false;
            HistoryView.Visibility = Visibility.Collapsed;
        }

        private void Range_Click(object sender, RoutedEventArgs e)
        {
            RangePopup.IsOpen = !RangePopup.IsOpen;
        }

        private void RangeOption_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string tag &&
                Enum.TryParse(tag, out HistoryRange range))
            {
                _range = range;
            }
            RangePopup.IsOpen = false;
            RefreshHistory();
        }

        private static string RangeLabelKey(HistoryRange range) => range switch
        {
            HistoryRange.Last30Minutes => "HistoryRange30m",
            HistoryRange.LastHour => "HistoryRange1h",
            HistoryRange.Last24Hours => "HistoryRange24h",
            _ => "HistoryRange1w"
        };

        private void UpdateRangeButton()
        {
            BtnRange.Content = Loc.Get(RangeLabelKey(_range)) + "  ▾";
        }

        private void RefreshHistory()
        {
            if (!IsHistoryOpen) return;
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
            TbHistEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            TbHistEmpty.Text = Loc.Get("HistoryEmpty");
            TbHistStart.Text = FormatAxisTime(start);
            TbHistEnd.Text = FormatAxisTime(now);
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
            HistoryView.Visibility = Visibility.Collapsed;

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
