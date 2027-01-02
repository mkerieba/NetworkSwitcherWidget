using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Slide-out panel listing the devices of the currently connected network
    /// profile. Green light = device is visible now (off when absent); the PC
    /// running the widget is highlighted as "(You)" and the gateway as
    /// "(Your Gateway)"; devices that also exist in other saved networks show
    /// those profile names; each row has Switch (add to the gateway list),
    /// Edit and SNMP (enabled only when SNMP readings exist) buttons.
    /// </summary>
    public partial class DevicesPanelWindow : Window
    {
        private IReadOnlyList<NetworkDeviceInfo> _devices = Array.Empty<NetworkDeviceInfo>();
        private readonly HashSet<string> _gatewayIps = new(StringComparer.OrdinalIgnoreCase);
        private string _profileName = "";
        private string _gatewayLabel = "";
        private bool _scanning;

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }

        public event Action<NetworkDeviceInfo>? EditRequested;
        public event Action<NetworkDeviceInfo>? SnmpRequested;
        public event Action<NetworkDeviceInfo>? SwitchRequested;
        public event Action? ResetRequested;

        private static readonly Color SelfColor = Color.FromRgb(0x38, 0xBD, 0xF8);
        private static readonly Color GatewayColor = Color.FromRgb(0xF5, 0x9E, 0x0B);

        /// <summary>The 5 colours a device can be tagged with from the Edit dialog.</summary>
        public static readonly Color[] DevicePalette =
        {
            Color.FromRgb(0x5A, 0xA0, 0xFF), // blue
            Color.FromRgb(0x4A, 0xDE, 0x80), // green
            Color.FromRgb(0xE6, 0xA2, 0x3C), // amber
            Color.FromRgb(0xC0, 0x84, 0xFC), // purple
            Color.FromRgb(0xF8, 0x71, 0x71)  // red
        };

        private static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * amount),
            (byte)Math.Round(a.G + (b.G - a.G) * amount),
            (byte)Math.Round(a.B + (b.B - a.B) * amount));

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
            TbColIp.Text = Loc.Get("DevColIp");
            TbReturnedLegend.Text = Loc.Get("DevReturnedLegend");
            BtnReset.Content = Loc.Get("DevReset");
            BtnReset.ToolTip = Loc.Get("DevResetTip");
            TbDevEmpty.Text = Loc.Get("DevEmpty");
            UpdateProfileText();
            UpdateStatusText();
            Render();
        }

        /// <summary>Sets the name of the currently connected network profile.</summary>
        public void SetProfileName(string name, string gatewayLabel = "")
        {
            _profileName = name ?? "";
            _gatewayLabel = gatewayLabel ?? "";
            UpdateProfileText();
        }

        /// <summary>Sets which device IPs are currently in the widget's gateway list.</summary>
        public void SetGateways(IEnumerable<string> ips)
        {
            _gatewayIps.Clear();
            foreach (string ip in ips ?? Array.Empty<string>())
                if (!string.IsNullOrWhiteSpace(ip)) _gatewayIps.Add(ip.Trim());
            Render();
        }

        private void UpdateProfileText()
        {
            string label = string.IsNullOrWhiteSpace(_profileName) ? Loc.Get("DevProfileUnnamed") : _profileName;
            TbProfileName.Text = label;
            ProfileChip.ToolTip = string.IsNullOrWhiteSpace(_gatewayLabel)
                ? label
                : Loc.Format("DevProfileTip", label, _gatewayLabel);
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
            bool self = d.IsSelf;
            bool gateway = d.IsGateway;
            Color? customColor = d.Color >= 1 && d.Color <= DevicePalette.Length
                ? DevicePalette[d.Color - 1]
                : null;

            Color rowColor = self ? Color.FromRgb(0x15, 0x2B, 0x40)
                : gateway ? Color.FromRgb(0x2C, 0x24, 0x14)
                : d.IsOnline ? Color.FromRgb(0x1F, 0x22, 0x2C)
                : Color.FromRgb(0x19, 0x1C, 0x24);
            if (customColor.HasValue && !self && !gateway)
                rowColor = Blend(rowColor, customColor.Value, d.IsOnline ? 0.16 : 0.08);

            var row = new Border
            {
                Background = new SolidColorBrush(rowColor),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 3)
            };
            if (self || gateway)
                row.BorderBrush = new SolidColorBrush(self ? SelfColor : GatewayColor);
            if (self || gateway)
                row.BorderThickness = new Thickness(0, 0, 0, 1);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Light: green only while the device is currently visible on the network.
            var dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = d.IsOnline
                    ? (Brush)FindResource("TextGood")
                    : new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x52))
            };
            dot.ToolTip = Loc.Get(d.IsOnline ? "DevLightOnline" : "DevLightOffline");
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            string displayName = !string.IsNullOrEmpty(d.DisplayName)
                ? d.DisplayName
                : Loc.Get("DevUnknownName");

            Color nameColor;
            if (self) nameColor = SelfColor;
            else if (gateway) nameColor = GatewayColor;
            else if (customColor.HasValue)
                nameColor = d.IsOnline
                    ? customColor.Value
                    : Blend(Color.FromRgb(0x8B, 0x93, 0xA7), customColor.Value, 0.55);
            else
                nameColor = d.IsOnline
                    ? Color.FromRgb(0xE8, 0xEC, 0xF4)
                    : Color.FromRgb(0x8B, 0x93, 0xA7);

            var info = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            nameRow.Children.Add(new TextBlock
            {
                Text = displayName,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(nameColor),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 175
            });
            if (self || gateway)
            {
                nameRow.Children.Add(new TextBlock
                {
                    Text = Loc.Get(self ? "DevBadgeYou" : "DevBadgeGateway"),
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(self ? SelfColor : GatewayColor),
                    Margin = new Thickness(6, 1, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            info.Children.Add(nameRow);

            string macText = IsRealMac(d.Mac) ? d.Mac : "—";
            info.Children.Add(new TextBlock
            {
                Text = Loc.Format("DevSubline", macText, TypeLabel(d.Kind)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 9.5,
                Foreground = (Brush)FindResource("TextMuted"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            });

            if (d.OtherProfiles is { Count: > 0 })
            {
                var also = new TextBlock
                {
                    Text = Loc.Format("DevAlsoIn", string.Join(" · ", d.OtherProfiles)),
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Accent"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0),
                    ToolTip = Loc.Get("DevAlsoInTip")
                };
                info.Children.Add(also);
            }

            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            var ipText = new TextBlock
            {
                Text = string.IsNullOrEmpty(d.Ip) ? "—" : d.Ip,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextPrimary"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            Grid.SetColumn(ipText, 2);
            grid.Children.Add(ipText);

            bool hasIp = IPAddress.TryParse(d.Ip, out _);
            bool inGateways = hasIp && _gatewayIps.Contains(d.Ip);
            var switchButton = new Button
            {
                Content = Loc.Get("DevSwitch"),
                Style = (Style)FindResource("PanelBtn"),
                FontSize = 9.5,
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = hasIp,
                ToolTip = Loc.Get(inGateways ? "DevSwitchRemoveTip" : "DevSwitchAddTip")
            };
            if (inGateways)
            {
                switchButton.Background = (Brush)FindResource("Accent");
                switchButton.Foreground = Brushes.White;
                switchButton.BorderBrush = (Brush)FindResource("Accent");
            }
            switchButton.Click += (_, _) => SwitchRequested?.Invoke(d);
            Grid.SetColumn(switchButton, 3);
            grid.Children.Add(switchButton);

            var editButton = new Button
            {
                Content = Loc.Get("DevEdit"),
                Style = (Style)FindResource("PanelBtn"),
                FontSize = 9.5,
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = Loc.Get("DevEditTip")
            };
            editButton.Click += (_, _) => EditRequested?.Invoke(d);
            Grid.SetColumn(editButton, 4);
            grid.Children.Add(editButton);

            var snmpButton = new Button
            {
                Content = Loc.Get("DevSnmp"),
                Style = (Style)FindResource("PanelBtn"),
                FontSize = 9.5,
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = d.HasSnmpData,
                ToolTip = Loc.Get(d.HasSnmpData ? "DevSnmpTip" : "DevSnmpNoData")
            };
            snmpButton.Click += (_, _) => SnmpRequested?.Invoke(d);
            Grid.SetColumn(snmpButton, 5);
            grid.Children.Add(snmpButton);

            row.Child = grid;

            var lines = new List<string> { displayName };
            if (self) lines.Add(Loc.Get("DevBadgeYou"));
            if (gateway) lines.Add(Loc.Get("DevBadgeGateway"));
            if (!string.IsNullOrEmpty(d.Vendor)) lines.Add(d.Vendor);
            lines.Add($"IP: {d.Ip}");
            lines.Add($"MAC: {macText}");
            lines.Add(Loc.Get(d.IsOnline ? "DevLightOnline" : "DevLightOffline"));
            if (d.OtherProfiles is { Count: > 0 })
                lines.Add(Loc.Format("DevAlsoIn", string.Join(" · ", d.OtherProfiles)));
            row.ToolTip = string.Join("\n", lines);
            return row;
        }

        private static bool IsRealMac(string mac) =>
            !string.IsNullOrEmpty(mac) && mac.Length == 17 && mac.Count(c => c == ':') == 5;

        private static string TypeLabel(DeviceKind kind) => kind switch
        {
            DeviceKind.Desktop => Loc.Get("DevTypeDesktop"),
            DeviceKind.Laptop => Loc.Get("DevTypeLaptop"),
            DeviceKind.MiniPc => Loc.Get("DevTypeMiniPc"),
            DeviceKind.Tablet => Loc.Get("DevTypeTablet"),
            DeviceKind.Mobile => Loc.Get("DevTypeMobile"),
            DeviceKind.Tv => Loc.Get("DevTypeTv"),
            DeviceKind.Router => Loc.Get("DevTypeRouter"),
            DeviceKind.Switch => Loc.Get("DevTypeSwitch"),
            DeviceKind.WirelessAp => Loc.Get("DevTypeWirelessAp"),
            DeviceKind.NetworkPrinter => Loc.Get("DevTypePrinter"),
            _ => Loc.Get("DevTypeOther")
        };

        private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke();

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
