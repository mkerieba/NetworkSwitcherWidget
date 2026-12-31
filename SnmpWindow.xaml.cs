using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NetworkSwitcherWidget
{
    /// <summary>Shows the latest SNMP reading of a device and the history of readings.</summary>
    public partial class SnmpWindow : Window
    {
        private readonly NetworkDeviceInfo _device;
        private readonly IReadOnlyList<SnmpReading> _history;

        public SnmpWindow(NetworkDeviceInfo device, IReadOnlyList<SnmpReading> history)
        {
            _device = device;
            _history = history ?? Array.Empty<SnmpReading>();
            InitializeComponent();
            ApplyLanguage();
            Populate();
        }

        private void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            string name = !string.IsNullOrEmpty(_device.DisplayName)
                ? _device.DisplayName
                : Loc.Get("DevUnknownName");
            Title = Loc.Format("SnmpTitle", name);
            TbHeader.Text = name;
            string mac = !string.IsNullOrEmpty(_device.Mac) && _device.Mac.Length == 17
                ? _device.Mac
                : "—";
            TbSubHeader.Text = $"IP: {_device.Ip}    MAC: {mac}";

            TbLatestTitle.Text = Loc.Get("SnmpLatest");
            LblSysName.Text = Loc.Get("SnmpSysName");
            LblSysDescr.Text = Loc.Get("SnmpSysDescr");
            LblSysObjectId.Text = Loc.Get("SnmpSysObjectId");
            LblSysUpTime.Text = Loc.Get("SnmpSysUpTime");
            LblSysContact.Text = Loc.Get("SnmpSysContact");
            LblSysLocation.Text = Loc.Get("SnmpSysLocation");
            LblSysServices.Text = Loc.Get("SnmpSysServices");
            LblIfNumber.Text = Loc.Get("SnmpIfNumber");
            TbIfHeader.Text = Loc.Get("SnmpInterfaces");
            LblIfIndex.Text = "#";
            LblIfDescr.Text = Loc.Get("SnmpColInterface");
            LblIfMac.Text = "MAC";
            LblIfStatus.Text = Loc.Get("SnmpColStatus");
            LblIfSpeed.Text = Loc.Get("SnmpColSpeed");
            TbHistoryTitle.Text = Loc.Get("SnmpHistory");
            BtnClose.Content = Loc.Get("AboutClose");
        }

        private void Populate()
        {
            IfacePanel.Children.Clear();
            HistoryPanel.Children.Clear();
            if (_history.Count == 0)
            {
                HistoryPanel.Children.Add(new TextBlock
                {
                    Text = Loc.Get("SnmpEmptyHistory"),
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextMuted")
                });
                return;
            }

            var latest = _history[^1];
            TbSysName.Text = Fallback(latest.SysName);
            TbSysDescr.Text = Fallback(latest.SysDescr);
            TbSysObjectId.Text = Fallback(latest.SysObjectId);
            TbSysUpTime.Text = Fallback(latest.SysUpTime);
            TbSysContact.Text = Fallback(latest.SysContact);
            TbSysLocation.Text = Fallback(latest.SysLocation);
            TbSysServices.Text = Fallback(latest.SysServices);
            TbIfNumber.Text = latest.IfNumber.ToString();

            if (latest.Interfaces.Count == 0)
            {
                IfacePanel.Children.Add(new TextBlock
                {
                    Text = "—",
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("TextMuted")
                });
            }
            else
            {
                foreach (var iface in latest.Interfaces)
                    IfacePanel.Children.Add(BuildInterfaceRow(iface));
            }

            for (int i = _history.Count - 1; i >= 0; i--)
                HistoryPanel.Children.Add(BuildHistoryRow(_history[i]));
        }

        private static string Fallback(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

        private UIElement BuildInterfaceRow(SnmpInterfaceInfo iface)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });

            AddCell(grid, 0, iface.Index.ToString(), "Consolas", 10, "TextMuted");
            AddCell(grid, 1, string.IsNullOrWhiteSpace(iface.Descr) ? "—" : iface.Descr, "Segoe UI", 10.5, "TextPrimary");
            AddCell(grid, 2, string.IsNullOrWhiteSpace(iface.Mac) ? "—" : iface.Mac, "Consolas", 9.5, "TextMuted");
            AddCell(grid, 3, string.IsNullOrWhiteSpace(iface.Status) ? "—" : iface.Status, "Segoe UI", 10, "TextPrimary");
            AddCell(grid, 4, FormatBitRate(iface.SpeedBps), "Consolas", 9.5, "TextMuted");
            return grid;
        }

        private static void AddCell(Grid grid, int column, string text, string font, double size, string brushKey)
        {
            var block = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily(font),
                FontSize = size,
                Foreground = (Brush)Application.Current.TryFindResource(brushKey) ??
                             new SolidColorBrush(Colors.White),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(block, column);
            grid.Children.Add(block);
        }

        private UIElement BuildHistoryRow(SnmpReading reading)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x31)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var panel = new StackPanel();
            string time = DateTimeOffset.FromUnixTimeSeconds(reading.TimestampUnix)
                .ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            int up = reading.Interfaces.Count(i => i.Status == "up");
            int total = reading.Interfaces.Count;
            string summary = total > 0 ? $"up: {up}/{total}" : "";

            var top = new DockPanel();
            var timeBlock = new TextBlock
            {
                Text = time,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Foreground = (Brush)FindResource("TextMuted")
            };
            DockPanel.SetDock(timeBlock, Dock.Left);
            top.Children.Add(timeBlock);
            var rightBlock = new TextBlock
            {
                Text = $"{(string.IsNullOrWhiteSpace(reading.SysUpTime) ? "—" : reading.SysUpTime)}   {summary}",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = (Brush)FindResource("Accent")
            };
            top.Children.Add(rightBlock);
            panel.Children.Add(top);

            string namePart = string.IsNullOrWhiteSpace(reading.SysName) ? "" : reading.SysName + " · ";
            string descr = reading.SysDescr ?? "";
            if (descr.Length > 140) descr = descr[..139] + "…";
            panel.Children.Add(new TextBlock
            {
                Text = namePart + descr,
                FontSize = 10.5,
                Foreground = (Brush)FindResource("TextPrimary"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            });

            border.Child = panel;
            return border;
        }

        private static string FormatBitRate(long bps)
        {
            if (bps <= 0) return "—";
            if (bps >= 1_000_000_000) return $"{bps / 1_000_000_000.0:0.#} Gbps";
            if (bps >= 1_000_000) return $"{bps / 1_000_000.0:0.#} Mbps";
            if (bps >= 1_000) return $"{bps / 1000.0:0.#} Kbps";
            return $"{bps} bps";
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
