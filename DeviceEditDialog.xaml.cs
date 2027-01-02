using System;
using System.Windows;
using System.Windows.Controls;

namespace NetworkSwitcherWidget
{
    public partial class DeviceEditDialog : Window
    {
        private readonly NetworkDeviceInfo _device;

        public string ResultCustomName { get; private set; } = "";
        public int ResultKindOverride { get; private set; } = -1;
        public int ResultColor { get; private set; }
        public bool ResultNotifyOnline { get; private set; }
        public bool ResultNotifyOffline { get; private set; }
        public SnmpSettings ResultSnmp { get; private set; } = new();

        private static readonly DeviceKind[] KindChoices =
        {
            DeviceKind.Desktop,
            DeviceKind.Laptop,
            DeviceKind.MiniPc,
            DeviceKind.Tablet,
            DeviceKind.Mobile,
            DeviceKind.Tv,
            DeviceKind.Router,
            DeviceKind.Switch,
            DeviceKind.WirelessAp,
            DeviceKind.NetworkPrinter
        };

        public DeviceEditDialog(NetworkDeviceInfo device)
        {
            _device = device;
            InitializeComponent();

            CboKind.Items.Add(new ComboBoxItem { Content = "", Tag = -1 });
            foreach (var kind in KindChoices)
                CboKind.Items.Add(new ComboBoxItem { Content = "", Tag = (int)kind });

            CboSnmpVersion.Items.Add(new ComboBoxItem { Content = "v2c", Tag = "2c" });
            CboSnmpVersion.Items.Add(new ComboBoxItem { Content = "v1", Tag = "1" });

            ApplyLanguage();

            string name = !string.IsNullOrEmpty(device.CustomName) ? device.CustomName : device.DisplayName;
            TbName.Text = name;
            int selectedIndex = 0;
            for (int i = 0; i < CboKind.Items.Count; i++)
            {
                if (CboKind.Items[i] is ComboBoxItem item && item.Tag is int tag &&
                    tag == device.KindOverride)
                {
                    selectedIndex = i;
                    break;
                }
            }
            CboKind.SelectedIndex = selectedIndex;

            var snmp = device.Snmp ?? new SnmpSettings();
            ChkSnmp.IsChecked = snmp.Enabled;
            CboSnmpVersion.SelectedIndex = snmp.Version == "1" ? 1 : 0;
            TbCommunity.Text = string.IsNullOrEmpty(snmp.Community) ? "public" : snmp.Community;
            TbPort.Text = (snmp.Port > 0 ? snmp.Port : 161).ToString();
            SnmpFields.IsEnabled = snmp.Enabled;

            var swatches = ColorSwatches();
            int colorIndex = device.Color >= 0 && device.Color < swatches.Length ? device.Color : 0;
            swatches[colorIndex].IsChecked = true;
            ChkNotifyOnline.IsChecked = device.NotifyOnline;
            ChkNotifyOffline.IsChecked = device.NotifyOffline;
        }

        private RadioButton[] ColorSwatches() => new[]
        {
            Color0, Color1, Color2, Color3, Color4, Color5
        };

        private void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = Loc.Get("DevEditTitle");
            TbHeader.Text = !string.IsNullOrEmpty(_device.DisplayName)
                ? _device.DisplayName
                : Loc.Get("DevUnknownName");
            string mac = !string.IsNullOrEmpty(_device.Mac) && _device.Mac.Length == 17
                ? _device.Mac
                : "—";
            TbSubHeader.Text = $"IP: {_device.Ip}    MAC: {mac}";
            TbNameLabel.Text = Loc.Get("DevNameLabel");
            TbNameHint.Text = Loc.Get("DevNameHint");
            TbTypeLabel.Text = Loc.Get("DevTypeLabel");
            TbSnmpTitle.Text = Loc.Get("DevSnmpSection");
            ChkSnmp.Content = Loc.Get("DevSnmpEnable");
            TbSnmpVerLabel.Text = Loc.Get("DevSnmpVersion");
            TbSnmpCommunityLabel.Text = Loc.Get("DevSnmpCommunity");
            TbSnmpPortLabel.Text = Loc.Get("DevSnmpPort");
            TbColorLabel.Text = Loc.Get("DevColorLabel");
            Color0.ToolTip = Loc.Get("DevColorDefault");
            Color1.ToolTip = Loc.Get("DevColorBlue");
            Color2.ToolTip = Loc.Get("DevColorGreen");
            Color3.ToolTip = Loc.Get("DevColorAmber");
            Color4.ToolTip = Loc.Get("DevColorPurple");
            Color5.ToolTip = Loc.Get("DevColorRed");
            TbNotifyTitle.Text = Loc.Get("DevNotifySection");
            ChkNotifyOnline.Content = Loc.Get("DevNotifyOnline");
            ChkNotifyOffline.Content = Loc.Get("DevNotifyOffline");
            TbNotifyHint.Text = Loc.Get("DevNotifyHint");
            BtnSave.Content = Loc.Get("DevSave");
            BtnCancel.Content = Loc.Get("DevCancel");

            if (CboKind.Items.Count > 0 && CboKind.Items[0] is ComboBoxItem auto)
                auto.Content = Loc.Get("DevTypeAuto");
            int i = 1;
            foreach (var kind in KindChoices)
            {
                if (i < CboKind.Items.Count && CboKind.Items[i] is ComboBoxItem item)
                    item.Content = TypeLabel(kind);
                i++;
            }
        }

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

        private void Snmp_Changed(object sender, RoutedEventArgs e)
        {
            if (SnmpFields is null) return;
            SnmpFields.IsEnabled = ChkSnmp.IsChecked == true;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            ResultCustomName = TbName.Text.Trim();
            ResultKindOverride = CboKind.SelectedItem is ComboBoxItem kindItem &&
                                 kindItem.Tag is int kind
                ? kind
                : -1;
            int.TryParse(TbPort.Text.Trim(), out int port);
            if (port <= 0 || port > 65535) port = 161;
            string version = (CboSnmpVersion.SelectedItem as ComboBoxItem)?.Tag as string ?? "2c";
            string community = string.IsNullOrWhiteSpace(TbCommunity.Text)
                ? "public"
                : TbCommunity.Text.Trim();
            ResultSnmp = new SnmpSettings
            {
                Enabled = ChkSnmp.IsChecked == true,
                Version = version,
                Community = community,
                Port = port
            };
            var swatches = ColorSwatches();
            ResultColor = 0;
            for (int i = 0; i < swatches.Length; i++)
            {
                if (swatches[i].IsChecked == true) { ResultColor = i; break; }
            }
            ResultNotifyOnline = ChkNotifyOnline.IsChecked == true;
            ResultNotifyOffline = ChkNotifyOffline.IsChecked == true;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
