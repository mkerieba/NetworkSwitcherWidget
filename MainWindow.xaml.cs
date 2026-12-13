using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    public partial class MainWindow : Window
    {
        private readonly NetworkMonitor _monitor = new();
        private GatewayConfig _config = new();
        private NetworkSnapshot _current = new();
        private bool _suppressGatewaySelect;
        private bool _suppressAdapterSelect;
        private readonly System.Windows.Threading.DispatcherTimer _deviceRefreshTimer;
        private readonly System.Windows.Threading.DispatcherTimer _publicIpTimer;
        private readonly System.Windows.Threading.DispatcherTimer _updateTimer;

        // null = not resolved yet, "" = resolution failed, otherwise the address
        private string? _publicIp;
        private bool _publicIpBusy;

        private UpdateInfo? _availableUpdate;
        private bool _updateCheckBusy;
        private bool _updating;
        private string _dismissedUpdateTag = "";

        public MainWindow()
        {
            InitializeComponent();
            _config = ConfigStore.Load();
            ApplyLanguage();
            RefreshStatus(Loc.Get("StatusReady"), true);
            RebuildGatewayCombo();
            RefreshAdapterList();

            _monitor.SnapshotUpdated += OnSnapshot;
            _monitor.Start();
            SelectBestAdapter();

            _deviceRefreshTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _deviceRefreshTimer.Tick += (_, _) => RefreshAdapterList();
            _deviceRefreshTimer.Start();

            // Public IP is resolved via HTTP, so it is polled on its own (slower) cadence.
            _publicIpTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30)
            };
            _publicIpTimer.Tick += async (_, _) => await RefreshPublicIpAsync();
            _publicIpTimer.Start();
            _ = RefreshPublicIpAsync();

            // First update check a few seconds after launch, then every 6 hours.
            _updateTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _updateTimer.Tick += UpdateTimer_Tick;
            _updateTimer.Start();
        }

        private void ApplyLanguage()
        {
            Title = Loc.Get("Title");
            TbTitle.Text = Loc.Get("Title");
            TbLabelCard.Text = Loc.Get("NetCard");
            TbLabelGateway.Text = Loc.Get("Gateway");
            TbLabelIp.Text = Loc.Get("PcIp");
            TbLabelPublicIp.Text = Loc.Get("PublicIp");
            TbLabelActivity.Text = Loc.Get("Activity");
            BtnChangeIp.Content = Loc.Get("Change");
            TbCredit.Text = Loc.Get("Credit");
            BtnRefresh.ToolTip = Loc.Get("TooltipRefresh");
            BtnAbout.ToolTip = Loc.Get("TooltipAbout");
            BtnSettings.ToolTip = Loc.Get("TooltipSettings");
            BtnClose.ToolTip = Loc.Get("TooltipClose");
            BtnUpdateNow.Content = Loc.Get("UpdateNow");
            BtnUpdateLater.ToolTip = Loc.Get("UpdateLater");
            if (_availableUpdate is not null)
                TbUpdateText.Text = Loc.Format("UpdateAvailable", _availableUpdate.LatestTag);
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            RenderPublicIp();
        }

        private async void UpdateTimer_Tick(object? sender, EventArgs e)
        {
            // The first tick is the initial 5-second launch check; afterwards 6 hours.
            _updateTimer.Interval = TimeSpan.FromHours(6);
            await CheckForUpdatesAsync();
        }

        private async Task CheckForUpdatesAsync()
        {
            if (_updateCheckBusy || _updating) return;
            _updateCheckBusy = true;
            try
            {
                var info = await UpdateService.CheckAsync();
                if (!info.IsAvailable) return;
                if (string.Equals(info.LatestTag, _dismissedUpdateTag,
                        StringComparison.OrdinalIgnoreCase))
                    return;

                _availableUpdate = info;
                TbUpdateText.Text = Loc.Format("UpdateAvailable", info.LatestTag);
                UpdateBanner.Visibility = Visibility.Visible;
            }
            catch
            {
                // Offline, rate-limited or the repository is unavailable: stay quiet.
            }
            finally
            {
                _updateCheckBusy = false;
            }
        }

        private void UpdateNow_Click(object sender, RoutedEventArgs e)
        {
            if (_availableUpdate is not null)
                _ = StartUpdateAsync(_availableUpdate);
        }

        /// <summary>
        /// Downloads the release installer, starts it silently and closes this
        /// instance so the installer can replace the executable. The installer
        /// relaunches the new build when it finishes (see installer.iss).
        /// </summary>
        private async Task StartUpdateAsync(UpdateInfo info)
        {
            if (_updating) return;

            // No installer asset attached to the release: open the release page.
            if (string.IsNullOrEmpty(info.DownloadUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(info.ReleaseUrl) { UseShellExecute = true });
                }
                catch
                {
                    RefreshStatus(Loc.Get("UpdateLaunchFailed"), false);
                }
                return;
            }

            _availableUpdate = info;
            _updating = true;
            BtnUpdateNow.IsEnabled = false;
            BtnUpdateLater.IsEnabled = false;

            try
            {
                string folder = Path.Combine(Path.GetTempPath(), "NetworkSwitcherWidget", "Update");
                Directory.CreateDirectory(folder);
                foreach (string old in Directory.GetFiles(folder, "NetworkSwitcherWidget-Setup-*.exe"))
                {
                    try { File.Delete(old); } catch { /* in use — leave it */ }
                }

                string version = string.IsNullOrWhiteSpace(info.LatestTag)
                    ? info.LatestVersion?.ToString() ?? "latest"
                    : info.LatestTag.TrimStart('v', 'V');
                string fileName = string.IsNullOrWhiteSpace(info.AssetName)
                    ? $"NetworkSwitcherWidget-Setup-{version}.exe"
                    : Path.GetFileName(info.AssetName);
                string target = Path.Combine(folder, fileName);

                RefreshStatus(Loc.Get("UpdateDownloadingGeneric"), true);
                var progress = new Progress<int>(percent =>
                    RefreshStatus(Loc.Format("UpdateDownloading", percent), true));
                await UpdateService.DownloadAsync(info.DownloadUrl, target, progress);

                RefreshStatus(Loc.Get("UpdateStarting"), true);
                Process.Start(new ProcessStartInfo
                {
                    FileName = target,
                    // AUTOLAUNCH tells the installer to start the upgraded widget
                    // itself (elevated, without a UAC prompt) after installing.
                    Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /AUTOLAUNCH=1",
                    UseShellExecute = true
                });
                RefreshStatus(Loc.Get("UpdateStarted"), true);

                // Release the executable so the installer can replace it while
                // the installer continues running independently.
                await Task.Delay(800);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                RefreshStatus(Loc.Get("UpdateDownloadFailed"), false);
                BtnUpdateNow.IsEnabled = true;
                BtnUpdateLater.IsEnabled = true;
                _updating = false;
                MessageBox.Show(this, ex.Message, Loc.Get("Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AboutDialog { Owner = this };
            dlg.ShowDialog();
            if (dlg.UpdateRequested is not null)
                _ = StartUpdateAsync(dlg.UpdateRequested);
        }

        private void UpdateLater_Click(object sender, RoutedEventArgs e)
        {
            _dismissedUpdateTag = _availableUpdate?.LatestTag ?? "";
            UpdateBanner.Visibility = Visibility.Collapsed;
            RefreshStatus(Loc.Get("UpdatePostponed"), true);
        }

        private void RenderPublicIp()
        {
            if (_publicIp is null)
                TbPublicIp.Text = Loc.Get("PublicIpChecking");
            else if (_publicIp.Length == 0)
                TbPublicIp.Text = Loc.Get("PublicIpUnavailable");
            else
                TbPublicIp.Text = _publicIp;
        }

        private async Task RefreshPublicIpAsync()
        {
            if (_publicIpBusy) return;
            _publicIpBusy = true;
            if (_publicIp is null) RenderPublicIp();
            try
            {
                string ip = await PublicIpService.GetPublicIpAsync();
                if (!string.IsNullOrEmpty(ip))
                {
                    string? previous = _publicIp;
                    _publicIp = ip;

                    // Warn (audible + status) only on a real change of a previously
                    // known address — not on the first resolution or a failed lookup.
                    if (!string.IsNullOrEmpty(previous) && previous != ip)
                    {
                        System.Media.SystemSounds.Exclamation.Play();
                        RefreshStatus(Loc.Format("StatusPublicIpChanged", previous, ip), false);
                    }
                }
                else
                {
                    _publicIp ??= "";
                }
                RenderPublicIp();
            }
            finally
            {
                _publicIpBusy = false;
            }
        }

        private void OnSnapshot(NetworkSnapshot snap)
        {
            _current = snap;
            Dispatcher.Invoke(() => Render(snap));
        }

        private void Render(NetworkSnapshot snap)
        {
            TbMachine.Text = Environment.MachineName;

            if (string.IsNullOrEmpty(snap.LocalIp))
            {
                TbIp.Text = "—";
            }
            else
            {
                TbIp.Text = snap.LocalIp;
            }

            TbDown.Text = $"↓ {FormatSpeed(snap.DownloadKbps)}";
            TbUp.Text = $"↑ {FormatSpeed(snap.UploadKbps)}";
            Chart.AddSample(snap.DownloadKbps, snap.UploadKbps);

            // current gateway line: find which configured gateway matches the in-use route
            var match = _config.Gateways.FirstOrDefault(g => g.Ip == snap.GatewayInUse);
            if (match is not null)
            {
                TbCurrentLine.Text = Loc.Format("CurrentLine", match.Name, match.Ip);
            }
            else if (!string.IsNullOrEmpty(snap.GatewayInUse))
            {
                TbCurrentLine.Text = Loc.Format("CurrentAuto", snap.GatewayInUse);
            }
            else
            {
                TbCurrentLine.Text = Loc.Get("CurrentNone");
            }

            // update gateway dropdown selection to reflect actual state (suppressed to avoid re-trigger)
            if (!CboGateway.IsDropDownOpen)
            {
                int index = _config.Gateways.FindIndex(g => g.Ip == snap.GatewayInUse);
                int target = index >= 0 ? index + 1 : 0;
                if (CboGateway.SelectedIndex != target)
                {
                    _suppressGatewaySelect = true;
                    CboGateway.SelectedIndex = target;
                    _suppressGatewaySelect = false;
                }
            }
        }

        private void RebuildGatewayCombo()
        {
            _suppressGatewaySelect = true;
            CboGateway.Items.Clear();
            CboGateway.Items.Add(new ComboBoxItem { Content = Loc.Get("AutoDhcp"), Tag = "" });
            foreach (var g in _config.Gateways)
            {
                CboGateway.Items.Add(new ComboBoxItem { Content = $"{g.Name} · {g.Ip}", Tag = g.Ip });
            }
            CboGateway.SelectedIndex = 0;
            _suppressGatewaySelect = false;
        }

        private void RefreshAdapterList()
        {
            var devices = NetworkMonitor.GetAllDevices();
            string current = (CboAdapter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

            // Only rebuild if the device set actually changed (avoids resetting an open dropdown)
            var existing = CboAdapter.Items
                .Cast<ComboBoxItem>()
                .Select(i => (string)i.Tag)
                .OrderBy(n => n)
                .ToList();
            var fresh = devices.Select(d => d.Name).OrderBy(n => n).ToList();
            bool same = existing.Count == fresh.Count && existing.SequenceEqual(fresh);

            if (same)
            {
                if (string.IsNullOrEmpty(current)) SelectBestAdapter();
                return;
            }

            _suppressAdapterSelect = true;
            CboAdapter.Items.Clear();
            foreach (var d in devices)
            {
                string label = d.IsOnline ? $"{d.Name}  ({d.Type})" : $"{d.Name}  [{d.Type}]";
                CboAdapter.Items.Add(new ComboBoxItem { Content = label, Tag = d.Name, IsEnabled = d.IsOnline });
            }
            _suppressAdapterSelect = false;

            if (!string.IsNullOrEmpty(current))
            {
                SelectAdapterByName(current);
            }
            else
            {
                SelectBestAdapter();
            }
        }

        private void SelectBestAdapter()
        {
            // Prefer an online WiFi adapter, otherwise the best active interface.
            var devices = NetworkMonitor.GetAllDevices();
            var wifi = devices.FirstOrDefault(d => d.IsOnline && d.Type == "Wireless80211");
            NetworkInterface? target = null;
            if (wifi is not null)
            {
                target = NetworkMonitor.FindByName(wifi.Name);
            }
            target ??= NetworkMonitor.FindActiveInterface();

            if (target is not null)
            {
                _monitor.SelectInterface(target);
                SelectAdapterByName(target.Name);
            }
        }

        private void SelectAdapterByName(string name)
        {
            foreach (var item in CboAdapter.Items)
            {
                if (item is ComboBoxItem cbi && (string)cbi.Tag == name)
                {
                    _suppressAdapterSelect = true;
                    CboAdapter.SelectedItem = cbi;
                    _suppressAdapterSelect = false;
                    return;
                }
            }
        }

        private void Adapter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAdapterSelect) return;
            if (CboAdapter.SelectedItem is ComboBoxItem cbi && cbi.Tag is string name)
            {
                var ni = NetworkMonitor.FindByName(name);
                _monitor.SelectInterface(ni);
                Chart.Reset();
                RefreshStatus(Loc.Format("StatusAdapterSelected", name), true);
                _ = RefreshPublicIpAsync();
            }
        }

        private async void Gateway_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressGatewaySelect) return;
            if (CboGateway.SelectedItem is not ComboBoxItem cbi) return;

            string gateway = (string)cbi.Tag;
            string ifName = _current.DeviceName;
            if (string.IsNullOrEmpty(ifName))
            {
                RefreshStatus(Loc.Get("StatusNoInterface"), false);
                return;
            }

            CboGateway.IsEnabled = false;
            try
            {
                if (string.IsNullOrEmpty(gateway))
                {
                    RefreshStatus(Loc.Get("StatusRestoringDhcp"), true);
                    var result = await System.Threading.Tasks.Task.Run(() => GatewayManager.SwitchToAutomatic(ifName));
                    RefreshStatus(StatusText(result, Loc.Get("StatusDhcpRestored")), result == SwitchResult.Success);
                }
                else
                {
                    var line = _config.Gateways.FirstOrDefault(g => g.Ip == gateway);
                    string label = line?.Name ?? gateway;
                    RefreshStatus(Loc.Format("StatusSwitching", label), true);
                    var result = await System.Threading.Tasks.Task.Run(() => GatewayManager.SwitchToLine(ifName, gateway));
                    RefreshStatus(StatusText(result, Loc.Format("StatusGatewaySet", label, gateway)), result == SwitchResult.Success);
                }
            }
            finally
            {
                CboGateway.IsEnabled = true;
            }

            await System.Threading.Tasks.Task.Delay(400);
            RefreshNow();
        }

        private void ChangeIp_Click(object sender, RoutedEventArgs e)
        {
            string ifName = _current.DeviceName;
            if (string.IsNullOrEmpty(ifName))
            {
                RefreshStatus(Loc.Get("StatusNoInterface"), false);
                return;
            }

            var dlg = new IpDialog(ifName, _current) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                RefreshStatus(dlg.ResultText ?? Loc.Get("StatusReady"), dlg.Applied);
                RefreshNow();
            }
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SettingsDialog(_config) { Owner = this };
            dlg.ShowDialog();

            _config = ConfigStore.Load();
            ApplyLanguage();
            RebuildGatewayCombo();
            RefreshNow();
            if (dlg.Saved)
            {
                RefreshStatus(Loc.Format("StatusSettingsSaved", _config.Gateways.Count), true);
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshNow();
        }

        private void RefreshNow()
        {
            var snap = _monitor.Sample();
            Render(snap);
            _ = RefreshPublicIpAsync();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }

        private static string StatusText(SwitchResult result, string okText)
        {
            return result switch
            {
                SwitchResult.Success => okText,
                SwitchResult.NoInterface => Loc.Get("StatusNoInterface"),
                _ => Loc.Get("StatusFailed")
            };
        }

        private void RefreshStatus(string text, bool good)
        {
            TbStatus.Text = good ? "●" : "◌";
            TbStatus.Foreground = good
                ? (Brush)TryFindResource("TextGood")
                : (Brush)TryFindResource("TextWarn");
            TbStatusText.Text = text;
        }

        private static string FormatSpeed(double kbps)
        {
            return kbps >= 1000 ? $"{kbps / 1000:0.0} Mbps" : $"{kbps:0} Kbps";
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _deviceRefreshTimer.Stop();
            _publicIpTimer.Stop();
            _updateTimer.Stop();
            _monitor.Dispose();
            base.OnClosed(e);
        }
    }
}