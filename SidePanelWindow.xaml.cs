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
    /// Slide-out side panel holding the network activity chart and the top five
    /// applications by download and by upload throughput.
    /// </summary>
    public partial class SidePanelWindow : Window
    {
        private sealed class Slot
        {
            public int Pid = -1;
            public string Name = "";
            public double Speed;
        }

        private readonly Slot[] _downSlots = new Slot[5];
        private readonly Slot[] _upSlots = new Slot[5];
        private readonly TextBlock[] _downNames = new TextBlock[5];
        private readonly TextBlock[] _downValues = new TextBlock[5];
        private readonly TextBlock[] _upNames = new TextBlock[5];
        private readonly TextBlock[] _upValues = new TextBlock[5];

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }

        public SidePanelWindow()
        {
            InitializeComponent();
            for (int i = 0; i < 5; i++)
            {
                _downSlots[i] = new Slot();
                _upSlots[i] = new Slot();
            }
            BuildLegend(LegendDown, _downNames, _downValues);
            BuildLegend(LegendUp, _upNames, _upValues);
            ApplyLanguage();
        }

        private void BuildLegend(StackPanel container, TextBlock[] names, TextBlock[] values)
        {
            var nameBrush = (Brush)FindResource("TextPrimary");
            var valueBrush = (Brush)FindResource("TextMuted");
            for (int i = 0; i < 5; i++)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 0) };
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

                var name = new TextBlock
                {
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 10.5,
                    Foreground = nameBrush,
                    Margin = new Thickness(6, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(name, 1);

                var value = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    Foreground = valueBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(value, 2);

                row.Children.Add(dot);
                row.Children.Add(name);
                row.Children.Add(value);
                container.Children.Add(row);

                names[i] = name;
                values[i] = value;
            }
        }

        public void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            TbPanelTitle.Text = Loc.Get("SideActivityTitle");
            TbTopDownTitle.Text = Loc.Get("SideTopDownload");
            TbTopUpTitle.Text = Loc.Get("SideTopUpload");
            FillLegend(_downSlots, _downNames, _downValues);
            FillLegend(_upSlots, _upNames, _upValues);
        }

        public void PushTotal(double downKbps, double upKbps)
        {
            TotalChart.AddSample(downKbps, upKbps);
            TbTotalDown.Text = "↓ " + FormatSpeed(downKbps);
            TbTotalUp.Text = "↑ " + FormatSpeed(upKbps);
        }

        public void ResetTotal()
        {
            TotalChart.Reset();
            TbTotalDown.Text = "↓ 0 Kbps";
            TbTotalUp.Text = "↑ 0 Kbps";
        }

        public void PushApps(IReadOnlyList<ProcessNetUsage> apps)
        {
            UpdateAppChart(apps, download: true, _downSlots, TopDownChart, _downNames, _downValues);
            UpdateAppChart(apps, download: false, _upSlots, TopUpChart, _upNames, _upValues);
        }

        private void UpdateAppChart(
            IReadOnlyList<ProcessNetUsage> apps, bool download,
            Slot[] slots, MultiLineChart chart, TextBlock[] names, TextBlock[] values)
        {
            // Rank the active applications for this direction.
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
            }

            // Fill free slots with the new entries.
            foreach (var app in top)
            {
                if (assigned.Contains(app.Pid)) continue;
                int free = Array.FindIndex(slots, s => s.Pid < 0);
                if (free < 0) break;
                slots[free].Pid = app.Pid;
                slots[free].Name = app.Name;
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
            FillLegend(slots, names, values);
        }

        private static void FillLegend(Slot[] slots, TextBlock[] names, TextBlock[] values)
        {
            for (int i = 0; i < 5; i++)
            {
                bool has = slots[i].Pid >= 0;
                names[i].Text = has ? slots[i].Name : Loc.Get("SideNoApp");
                values[i].Text = has && slots[i].Speed > 0 ? FormatSpeed(slots[i].Speed) : "";
            }
        }

        private static string FormatSpeed(double kbps)
        {
            if (kbps >= 1_000_000) return $"{kbps / 1_000_000:0.0} Gbps";
            if (kbps >= 1000) return $"{kbps / 1000:0.0} Mbps";
            return $"{kbps:0} Kbps";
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
