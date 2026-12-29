using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    public partial class AboutDialog : Window
    {
        private UpdateInfo? _available;

        /// <summary>
        /// Set when the user asks to install the update found by this dialog,
        /// so the main window can start the download/install flow.
        /// </summary>
        public UpdateInfo? UpdateRequested { get; private set; }

        public AboutDialog()
        {
            InitializeComponent();
            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            Title = Loc.Get("AboutTitle");
            TbAppName.Text = Loc.Get("Title");
            TbVersion.Text = Loc.Format("AboutVersion", UpdateService.CurrentVersion);
            TbDescription.Text = Loc.Get("AboutDescription");
            TbAuthorLabel.Text = Loc.Get("AboutAuthorLabel");
            TbAuthor.Text = Loc.Get("AboutAuthor");
            TbRepoLabel.Text = Loc.Get("AboutRepoLabel");
            TbRepo.Text = UpdateService.RepositoryUrl;
            BtnCheck.Content = Loc.Get("AboutCheckUpdates");
            BtnWhatsNew.Content = Loc.Get("AboutWhatsNew");
            BtnUpdate.Content = Loc.Get("UpdateNow");
            BtnClose.Content = Loc.Get("AboutClose");

            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            // Keep the URL readable in right-to-left layouts.
            TbRepo.FlowDirection = FlowDirection.LeftToRight;
            TbUpdateStatus.Text = "";
        }

        private async void Check_Click(object sender, RoutedEventArgs e)
        {
            BtnCheck.IsEnabled = false;
            BtnUpdate.Visibility = Visibility.Collapsed;
            _available = null;
            TbUpdateStatus.Foreground = (Brush)TryFindResource("TextMuted");
            TbUpdateStatus.Text = Loc.Get("AboutChecking");

            try
            {
                var info = await UpdateService.CheckAsync();
                if (info.IsAvailable)
                {
                    _available = info;
                    TbUpdateStatus.Foreground = (Brush)TryFindResource("TextGood");
                    TbUpdateStatus.Text = Loc.Format("AboutUpdateFound", info.LatestTag);
                    BtnUpdate.Visibility = Visibility.Visible;
                }
                else
                {
                    TbUpdateStatus.Foreground = (Brush)TryFindResource("TextGood");
                    TbUpdateStatus.Text = Loc.Format("AboutUpToDate", info.CurrentVersion);
                }
            }
            catch
            {
                TbUpdateStatus.Foreground = (Brush)TryFindResource("TextWarn");
                TbUpdateStatus.Text = Loc.Get("AboutCheckFailed");
            }
            finally
            {
                BtnCheck.IsEnabled = true;
            }
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            if (_available is null) return;
            UpdateRequested = _available;
            DialogResult = true;
        }

        private void WhatsNew_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new WhatsNewDialog { Owner = this };
            dlg.ShowDialog();
        }

        private void Repo_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(UpdateService.RepositoryUrl)
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Opening the browser is best-effort.
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
