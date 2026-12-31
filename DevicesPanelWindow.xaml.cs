using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Slide-out panel listing the devices discovered on the local network:
    /// name, type, IP and connection medium, with a green light for devices
    /// that came back after being offline.
    /// </summary>
    public partial class DevicesPanelWindow : Window
    {
        private IReadOnlyList<NetworkDeviceInfo> _devices = Array.Empty<NetworkDeviceInfo>();
        private bool _scanning;

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }

        public DevicesPanelWindow()
        {
            InitializeComponent();
            ApplyLanguage();
        }

        public void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = Loc.Get("DevPanelTitle");
            TbDevTitle.Text = Loc.Get("DevPanelTitle");
            TbColDevice.Text = Loc.Get("DevColDevice");
            TbColType.Text = Loc.Get("DevColType");
            TbColIp.Text = Loc.Get("DevColIp");
            TbColConn.Text = Loc.Get("DevColConn");
            TbReturnedLegend.Text = Loc.Get("DevReturnedLegend");
            TbDevEmpty.Text = Loc.Get("DevEmpty");
            UpdateStatusText();
            Render();
        }

        public void SetScanning(bool scanning)
        {
            _scanning = scanning;
            UpdateStatusText();
        }

        public void SetDevices(IReadOnlyList<NetworkDeviceInfo> devices)
        {
            _devices = devices ?? Array.Empty<NetworkDeviceInfo>();
            _scanning = false;
            UpdateStatusText();
            Render();
        }

        private void UpdateStatusText()
        {
            if (_scanning)
            {
                TbDevStatus.Text = Loc.Get("DevScanning");
                return;
            }
            if (_devices.Count == 0)
            {
                TbDevStatus.Text = "";
                return;
            }
            TbDevStatus.Text = Loc.Format("DevStatus", _devices.Count, DateTime.Now.ToString("HH:mm:ss"));
        }

        private void Render()
        {
            DevicesList.Children.Clear();
            TbDevEmpty.Visibility = _devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var device in _devices)
                DevicesList.Children.Add(BuildRow(device));
        }

        private UIElement BuildRow(NetworkDeviceInfo d)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x22, 0x2C)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 3)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

            // Status light: green when the device returned after an outage.
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = d.IsReturning
                    ? (Brush)FindResource("TextGood")
                    : new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x52))
            };
            if (d.IsReturning) dot.ToolTip = Loc.Get("DevReturnedTip");
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            string displayName = !string.IsNullOrEmpty(d.Name)
                ? d.Name
                : (!string.IsNullOrEmpty(d.Vendor) ? ShortVendor(d.Vendor) : Loc.Get("DevUnknownName"));

            var nameText = new TextBlock
            {
                Text = displayName,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                FontWeight = d.IsReturning ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)FindResource(d.IsReturning ? "TextGood" : "TextPrimary"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(nameText, 1);
            grid.Children.Add(nameText);

            var typeText = new TextBlock
            {
                Text = TypeLabel(d.Kind),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(typeText, 2);
            grid.Children.Add(typeText);

            var ipText = new TextBlock
            {
                Text = d.Ip,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextPrimary"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            Grid.SetColumn(ipText, 3);
            grid.Children.Add(ipText);

            var connText = new TextBlock
            {
                Text = MediumLabel(d.Medium),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10,
                Foreground = (Brush)FindResource("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(connText, 4);
            grid.Children.Add(connText);

            row.Child = grid;

            var lines = new List<string> { displayName };
            if (!string.IsNullOrEmpty(d.Name) && !string.IsNullOrEmpty(d.Vendor))
                lines.Add(d.Vendor);
            lines.Add($"IP: {d.Ip}");
            if (d.Mac.Split(':').Length == 6)
                lines.Add($"MAC: {d.Mac}");
            if (d.IsReturning) lines.Add(Loc.Get("DevReturnedTip"));
            row.ToolTip = string.Join("\n", lines);
            return row;
        }

        private static string TypeLabel(DeviceKind kind) => kind switch
        {
            DeviceKind.Computer => Loc.Get("DevTypeComputer"),
            DeviceKind.Mobile => Loc.Get("DevTypeMobile"),
            DeviceKind.Router => Loc.Get("DevTypeRouter"),
            DeviceKind.Switch => Loc.Get("DevTypeSwitch"),
            DeviceKind.WirelessAp => Loc.Get("DevTypeWirelessAp"),
            _ => Loc.Get("DevTypeOther")
        };

        private static string MediumLabel(string medium) => medium switch
        {
            "wifi" => Loc.Get("DevConnWifi"),
            "ethernet" => Loc.Get("DevConnEthernet"),
            "both" => Loc.Get("DevConnBoth"),
            _ => Loc.Get("DevConnLan")
        };

        private static string ShortVendor(string vendor)
        {
            string v = vendor.Trim();
            int comma = v.IndexOf(',');
            if (comma > 0) v = v[..comma];
            string[] suffixes =
            {
                " corporation", " corporate", " corp.", " corp", " incorporated",
                " inc.", " inc", " ltd.", " ltd", " limited", " llc", " co.", " co"
            };
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (string suffix in suffixes)
                {
                    if (v.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        v = v[..^suffix.Length].TrimEnd(' ', ',', '.');
                        changed = true;
                    }
                }
            }
            if (v.Length > 22) v = v[..21] + "…";
            return v;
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
