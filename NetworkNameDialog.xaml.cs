using System.Windows;

namespace NetworkSwitcherWidget
{
    /// <summary>Asks the user to name a newly detected network profile.</summary>
    public partial class NetworkNameDialog : Window
    {
        private readonly string _suggested;

        public string ResultName { get; private set; }

        public NetworkNameDialog(NetworkProfileInfo profile, string suggestedName)
        {
            InitializeComponent();
            _suggested = string.IsNullOrWhiteSpace(suggestedName) ? "Network" : suggestedName.Trim();
            ResultName = _suggested;
            ApplyLanguage(profile);
            TbName.Text = _suggested;
            Loaded += (_, _) =>
            {
                TbName.Focus();
                TbName.SelectAll();
            };
        }

        private void ApplyLanguage(NetworkProfileInfo profile)
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = Loc.Get("ProfileNameTitle");
            TbHeader.Text = Loc.Get("ProfileNameTitle");
            string gateway = !string.IsNullOrEmpty(profile.GatewayName)
                ? profile.GatewayName
                : (!string.IsNullOrEmpty(profile.GatewayIp) ? profile.GatewayIp : profile.GatewayMac);
            TbMessage.Text = Loc.Format("ProfileNameMessage", gateway);
            TbNameLabel.Text = Loc.Get("ProfileNameLabel");
            TbNameHint.Text = Loc.Get("ProfileNameHint");
            BtnSave.Content = Loc.Get("ProfileNameSave");
            BtnSkip.Content = Loc.Get("ProfileNameSkip");
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string name = TbName.Text.Trim();
            ResultName = name.Length > 0 ? name : _suggested;
            DialogResult = true;
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            // Keep the suggested name: the profile is still saved, just not renamed.
            ResultName = _suggested;
            DialogResult = false;
        }
    }
}
