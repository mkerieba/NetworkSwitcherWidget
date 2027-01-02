using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    public partial class AboutDialog : Window
    {
        private UpdateInfo? _available;
        private bool _initializing = true;

        /// <summary>Raised when "Check for updates" finds a new release; the main window starts the automatic download flow.</summary>
        public event Action<UpdateInfo>? UpdateRequested;

        public AboutDialog()
        {
            InitializeComponent();
            var cfg = ConfigStore.Load();
            foreach (var lang in Loc.Available)
            {
                CboLanguage.Items.Add(new ComboBoxItem { Content = lang.NativeName, Tag = lang.Code });
            }
            var current = Loc.ByCode(cfg.Language);
            foreach (var item in CboLanguage.Items)
            {
                if (item is ComboBoxItem cbi && (string)cbi.Tag == current.Code)
                {
                    CboLanguage.SelectedItem = cbi;
                    break;
                }
            }
            ChkStartup.IsChecked = cfg.RunAtStartup;
            ApplyLanguage();
            _initializing = false;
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
            TbLangLabel.Text = Loc.Get("SLanguage");
            ChkStartup.Content = Loc.Get("SStartup");
            BtnCheck.Content = Loc.Get("AboutCheckUpdates");
            BtnWhatsNew.Content = Loc.Get("AboutWhatsNew");
            BtnClose.Content = Loc.Get("AboutClose");

            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            // Keep the URL readable in right-to-left layouts.
            TbRepo.FlowDirection = FlowDirection.LeftToRight;
            TbUpdateStatus.Text = "";
        }

        private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing) return;
            if (CboLanguage.SelectedItem is ComboBoxItem cbi && cbi.Tag is string code)
            {
                Loc.Set(code);
                ApplyLanguage();
                var cfg = ConfigStore.Load();
                cfg.Language = code;
                ConfigStore.Save(cfg);
            }
        }

        private void Startup_Changed(object sender, RoutedEventArgs e)
        {
            if (_initializing) return;
            bool enable = ChkStartup.IsChecked == true;
            if (enable) StartupManager.Enable();
            else StartupManager.Disable();
            var cfg = ConfigStore.Load();
            cfg.RunAtStartup = enable;
            ConfigStore.Save(cfg);
        }

        private async void Check_Click(object sender, RoutedEventArgs e)
        {
            BtnCheck.IsEnabled = false;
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
                    TbUpdateStatus.Text = Loc.Format("AboutUpdateFoundAuto", info.LatestTag);
                    UpdateRequested?.Invoke(info);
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
