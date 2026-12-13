using System.Net;
using System.Windows;

namespace NetworkSwitcherWidget
{
    public partial class IpDialog : Window
    {
        private readonly string _ifName;
        public string? ResultText { get; private set; }
        public bool Applied { get; private set; }

        public IpDialog(string ifName, NetworkSnapshot current)
        {
            InitializeComponent();
            _ifName = ifName;
            TxtIp.Text = current.LocalIp;
            if (current.LocalMask.Length > 3) TxtMask.Text = current.LocalMask;
            TxtGateway.Text = current.GatewayInUse.Length > 0 ? current.GatewayInUse : current.Gateway;
            ApplyLanguage();
            TxtHint.Text = Loc.Format("IAdapter", ifName);
        }

        private void ApplyLanguage()
        {
            Title = Loc.Get("ITitle");
            TbHeader.Text = Loc.Get("ISetHeader");
            TbIpLabel.Text = Loc.Get("IIp");
            TbMaskLabel.Text = Loc.Get("IMask");
            TbGatewayLabel.Text = Loc.Get("IGateway");
            BtnApply.Content = Loc.Get("IApply");
            BtnDhcp.Content = Loc.Get("IDhcp");
        }

        private static bool IsValidIp(string ip)
        {
            return IPAddress.TryParse(ip, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            string ip = TxtIp.Text.Trim();
            string mask = TxtMask.Text.Trim();
            string gw = TxtGateway.Text.Trim();

            if (!IsValidIp(ip) || !IsValidIp(mask))
            {
                TxtHint.Foreground = (System.Windows.Media.Brush)TryFindResource("TextWarn");
                TxtHint.Text = Loc.Get("IInvalid");
                return;
            }

            var result = GatewayManager.SetStaticIp(_ifName, ip, mask, IsValidIp(gw) ? gw : "");
            ResultText = result == SwitchResult.Success
                ? Loc.Format("StatusIpSet", ip)
                : Loc.Get("StatusIpFailed");
            Applied = result == SwitchResult.Success;
            DialogResult = true;
            Close();
        }

        private void Dhcp_Click(object sender, RoutedEventArgs e)
        {
            var result = GatewayManager.SwitchToAutomatic(_ifName);
            ResultText = result == SwitchResult.Success
                ? Loc.Get("StatusDhcpRestored")
                : Loc.Get("StatusDhcpFailed");
            Applied = result == SwitchResult.Success;
            DialogResult = true;
            Close();
        }
    }
}