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
    /// Slide-out panel listing the devices discovered on the local network.
    /// Green light = device is currently visible on the network (off when absent);
    /// MAC address and type are shown under the device name; each row has Edit
    /// and SNMP (enabled only when SNMP readings exist) buttons.
    /// </summary>
    public partial class DevicesPanelWindow : Window
    {
        private IReadOnlyList<NetworkDeviceInfo> _devices = Array.Empty<NetworkDeviceInfo>();
        private bool _scanning;

        public bool IsShown { get; private set; }
        public bool FromRight { get; private set; }

        public event Action<NetworkDeviceInfo>? EditRequested;
        public event Action<NetworkDeviceInfo>? SnmpRequested;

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
                Background = new SolidColorBrush(d.IsOnline
                    ? Color.FromRgb(0x1F, 0x22, 0x2C)
                    : Color.FromRgb(0x19, 0x1C, 0x24)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 3)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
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

            var info = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            info.Children.Add(new TextBlock
            {
                Text = displayName,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(d.IsOnline ? "TextPrimary" : "TextMuted"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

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

            var connText = new TextBlock
            {
                Text = MediumLabel(d.Medium),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10,
                Foreground = (Brush)FindResource("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(connText, 3);
            grid.Children.Add(connText);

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
            if (!string.IsNullOrEmpty(d.Vendor)) lines.Add(d.Vendor);
            lines.Add($"IP: {d.Ip}");
            lines.Add($"MAC: {macText}");
            lines.Add(Loc.Get(d.IsOnline ? "DevLightOnline" : "DevLightOffline"));
            row.ToolTip = string.Join("\n", lines);
            return row;
        }

        private static bool IsRealMac(string mac) =>
            !string.IsNullOrEmpty(mac) && mac.Length == 17 && mac.Count(c => c == ':') == 5;

        private static string TypeLabel(DeviceKind kind) => kind switch
        {
            DeviceKind.Desktop => Loc.Get("DevTypeDesktop"),
            DeviceKind.Laptop => Loc.Get("DevTypeLaptop"),
            DeviceKind.Tablet => Loc.Get("DevTypeTablet"),
            DeviceKind.Mobile => Loc.Get("DevTypeMobile"),
            DeviceKind.Router => Loc.Get("DevTypeRouter"),
            DeviceKind.Switch => Loc.Get("DevTypeSwitch"),
            DeviceKind.WirelessAp => Loc.Get("DevTypeWirelessAp"),
            DeviceKind.NetworkPrinter => Loc.Get("DevTypePrinter"),
            _ => Loc.Get("DevTypeOther")
        };

        private static string MediumLabel(string medium) => medium switch
        {
            "wifi" => Loc.Get("DevConnWifi"),
            "ethernet" => Loc.Get("DevConnEthernet"),
            "both" => Loc.Get("DevConnBoth"),
            _ => Loc.Get("DevConnLan")
        };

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
