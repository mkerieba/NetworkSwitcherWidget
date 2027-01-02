using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
        private readonly System.Windows.Threading.DispatcherTimer _hoverTimer;
        private readonly SidePanelWindow _panel;
        private readonly ProcessNetworkMonitor _processMonitor;
        private readonly ActivityHistory _history;
        private readonly DevicesPanelWindow _devicesPanel;
        private readonly NetworkDeviceScanner _deviceScanner;

        // null = not resolved yet, "" = resolution failed, otherwise the address
        private string? _publicIp;
        private bool _publicIpBusy;
        private string? _publicIsp;
        private string _publicIspDomain = "";
        private string _ispForIp = "";
        private DateTime _ispLastAttemptUtc = DateTime.MinValue;
        private ImageSource? _publicIspLogo;
        private string _logoForDomain = "";

        private DateTime _lastPanelHoverUtc = DateTime.MinValue;
        private DateTime _lastDevicesHoverUtc = DateTime.MinValue;
        private bool _modalDialogOpen;
        private bool _qualityTestRunning;
        private volatile IReadOnlyList<ProcessNetUsage> _latestApps = Array.Empty<ProcessNetUsage>();
        private volatile IReadOnlyList<NetworkDeviceInfo> _latestDevices = Array.Empty<NetworkDeviceInfo>();

        private UpdateInfo? _availableUpdate;
        private bool _updateCheckBusy;
        private bool _updating;
        private int _updateProgress;
        private string _dismissedUpdateTag = "";
        private string _updateDownloadPath = "";
        private string _updateReadyShownFor = "";
        private readonly Queue<NewProfileDetectedEventArgs> _profileNameQueue = new();
        private bool _profileNameDialogOpen;
        private System.Windows.Forms.NotifyIcon? _trayIcon;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        public MainWindow()
        {
            InitializeComponent();
            _config = ConfigStore.Load();

            _history = new ActivityHistory();
            _panel = new SidePanelWindow();
            _panel.SetHistory(_history);
            _panel.ApplyLanguage();

            _processMonitor = new ProcessNetworkMonitor();
            _processMonitor.Updated += OnProcessNetUpdated;
            _processMonitor.Start();

            _devicesPanel = new DevicesPanelWindow();
            _devicesPanel.ApplyLanguage();
            _devicesPanel.EditRequested += OnDeviceEditRequested;
            _devicesPanel.SnmpRequested += OnDeviceSnmpRequested;
            _devicesPanel.SwitchRequested += OnDeviceSwitchRequested;
            _devicesPanel.ResetRequested += OnDeviceResetRequested;
            _deviceScanner = new NetworkDeviceScanner();
            _deviceScanner.ScanStarted += OnDeviceScanStarted;
            _deviceScanner.Updated += OnDevicesUpdated;
            _deviceScanner.ProfileChanged += OnProfileChanged;
            _deviceScanner.NewProfileDetected += OnNewProfileDetected;
            _deviceScanner.DeviceStatusChanged += OnDeviceStatusChanged;
            _deviceScanner.Start();
            var initialProfile = _deviceScanner.CurrentProfile;
            if (initialProfile is not null)
                _devicesPanel.SetProfileName(initialProfile.Name, BuildGatewayLabel(initialProfile));

            ApplyLanguage();
            RefreshStatus(Loc.Get("StatusReady"), true);
            RebuildGatewayCombo();
            _devicesPanel.SetGateways(_config.Gateways.Select(g => g.Ip));
            RefreshAdapterList();

            UpdateBanner.SizeChanged += (_, _) => SetUpdateProgress(_updateProgress);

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

            // Follow the cursor near the drawer edge: the side panel slides out
            // as soon as the pointer approaches it and hides when it leaves.
            _hoverTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _hoverTimer.Tick += HoverTimer_Tick;
            _hoverTimer.Start();

            LocationChanged += (_, _) => FollowPanel();
            SizeChanged += (_, _) => FollowPanel();
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(ShowWhatsNewIfNeeded));
        }

        private void ApplyLanguage()
        {
            Title = Loc.Get("Title");
            TbTitle.Text = Loc.Get("Title");
            TbLabelCard.Text = Loc.Get("NetCard");
            TbLabelGateway.Text = Loc.Get("Gateway");
            TbLabelIp.Text = Loc.Get("PcIp");
            TbLabelPublicIp.Text = Loc.Get("PublicIp");
            TbLabelQuality.Text = Loc.Get("Quality");
            BtnChangeIp.Content = Loc.Get("Change");
            BtnQualityTest.Content = Loc.Get("QualityTest");
            TbCredit.Text = Loc.Get("Credit");
            BtnRefresh.ToolTip = Loc.Get("TooltipRefresh");
            BtnAbout.ToolTip = Loc.Get("TooltipAbout");
            BtnClose.ToolTip = Loc.Get("TooltipClose");
            ActivityHandle.ToolTip = Loc.Get("TooltipActivity");
            TbActivityGlyph.Text = Loc.IsRtl ? "›" : "‹";
            ActivityHandle.CornerRadius = Loc.IsRtl
                ? new CornerRadius(12, 0, 0, 12)
                : new CornerRadius(0, 12, 12, 0);
            DeviceHandle.ToolTip = Loc.Get("TooltipDevices");
            DeviceHandle.CornerRadius = Loc.IsRtl
                ? new CornerRadius(0, 12, 12, 0)
                : new CornerRadius(12, 0, 0, 12);
            RenderUpdateBannerText();
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            _panel.ApplyLanguage();
            _devicesPanel.ApplyLanguage();
            RenderPublicIp();
            RenderQuality();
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
                if (string.Equals(info.LatestTag, _updateReadyShownFor,
                        StringComparison.OrdinalIgnoreCase))
                    return;
                BeginUpdateFlow(info);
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

        /// <summary>
        /// Shows the update notification and starts downloading the installer
        /// automatically; the banner shows a completion line while downloading.
        /// </summary>
        private void BeginUpdateFlow(UpdateInfo info)
        {
            if (info is null || _updating) return;
            if (string.Equals(info.LatestTag, _dismissedUpdateTag, StringComparison.OrdinalIgnoreCase))
                return;
            _availableUpdate = info;
            _updateDownloadPath = "";
            _updateProgress = 0;
            UpdateBanner.Visibility = Visibility.Visible;
            SetUpdateProgress(0);
            RenderUpdateBannerText();
            if (string.IsNullOrWhiteSpace(info.DownloadUrl))
                return; // nothing to download: keep the notification only
            _ = DownloadUpdateAsync(info);
        }

        private void SetUpdateProgress(int percent)
        {
            _updateProgress = Math.Max(0, Math.Min(100, percent));
            double full = UpdateBanner.ActualWidth;
            if (full <= 0) full = Width;
            UpdateProgressFill.Width = Math.Max(0, full * _updateProgress / 100.0);
        }

        private void RenderUpdateBannerText()
        {
            if (_availableUpdate is null) return;
            if (_updating)
                TbUpdateText.Text = Loc.Format("UpdateDownloading", _updateProgress);
            else if (!string.IsNullOrEmpty(_updateDownloadPath))
                TbUpdateText.Text = Loc.Format("UpdateReady", _availableUpdate.LatestTag);
            else
                TbUpdateText.Text = Loc.Format("UpdateAvailable", _availableUpdate.LatestTag);
        }

        /// <summary>
        /// Downloads the release installer in the background, then asks the user
        /// (with a 10-second auto-accept countdown) to restart the widget. When
        /// accepted the installer runs silently and relaunches the new build.
        /// </summary>
        private async Task DownloadUpdateAsync(UpdateInfo info)
        {
            if (_updating) return;
            _updating = true;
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

                SetUpdateProgress(0);
                RenderUpdateBannerText();
                var progress = new Progress<int>(percent =>
                {
                    SetUpdateProgress(percent);
                    RenderUpdateBannerText();
                });
                await UpdateService.DownloadAsync(info.DownloadUrl, target, progress);

                SetUpdateProgress(100);
                _updateDownloadPath = target;
                _updateReadyShownFor = info.LatestTag;
                _updating = false;
                RenderUpdateBannerText();

                _modalDialogOpen = true;
                bool accepted;
                try
                {
                    var dlg = new UpdateReadyDialog(info.LatestTag) { Owner = this };
                    accepted = dlg.ShowDialog() == true;
                }
                finally
                {
                    _modalDialogOpen = false;
                    _lastDevicesHoverUtc = DateTime.UtcNow;
                }

                if (accepted)
                {
                    await LaunchInstallerAsync(target);
                }
                else
                {
                    _dismissedUpdateTag = info.LatestTag;
                    UpdateBanner.Visibility = Visibility.Collapsed;
                    RefreshStatus(Loc.Get("UpdatePostponed"), true);
                }
            }
            catch
            {
                _updating = false;
                _updateDownloadPath = "";
                _updateReadyShownFor = "";
                SetUpdateProgress(0);
                TbUpdateText.Text = Loc.Get("UpdateDownloadFailed");
                RefreshStatus(Loc.Get("UpdateDownloadFailed"), false);
            }
        }

        private async Task LaunchInstallerAsync(string installerPath)
        {
            try
            {
                RefreshStatus(Loc.Get("UpdateStarting"), true);
                Process.Start(new ProcessStartInfo
                {
                    FileName = installerPath,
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
                RefreshStatus(Loc.Get("UpdateLaunchFailed"), false);
                MessageBox.Show(this, ex.Message, Loc.Get("Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AboutDialog { Owner = this };
            dlg.UpdateRequested += info => BeginUpdateFlow(info);
            dlg.ShowDialog();
            _config = ConfigStore.Load();
            ApplyLanguage();
            RebuildGatewayCombo();
            RefreshNow();
        }

        private void RenderPublicIp()
        {
            if (_publicIp is null)
                TbPublicIp.Text = Loc.Get("PublicIpChecking");
            else if (_publicIp.Length == 0)
                TbPublicIp.Text = Loc.Get("PublicIpUnavailable");
            else
                TbPublicIp.Text = _publicIp;
            RenderIsp();
        }

        private void RenderIsp()
        {
            if (!string.IsNullOrEmpty(_publicIsp))
            {
                TbIsp.Text = _publicIsp;
                if (_publicIspLogo is not null)
                {
                    ImgIspLogo.Source = _publicIspLogo;
                    ImgIspLogo.Visibility = Visibility.Visible;
                }
                else
                {
                    ImgIspLogo.Source = null;
                    ImgIspLogo.Visibility = Visibility.Collapsed;
                }
                IspRow.Visibility = Visibility.Visible;
                IspRow.ToolTip = string.IsNullOrEmpty(_publicIspDomain)
                    ? _publicIsp
                    : $"{_publicIsp} · {_publicIspDomain}";
            }
            else
            {
                IspRow.Visibility = Visibility.Collapsed;
                ImgIspLogo.Source = null;
            }
        }

        private static ImageSource? TryCreateImage(byte[]? data)
        {
            if (data is null || data.Length == 0) return null;
            try
            {
                var image = new BitmapImage();
                using (var stream = new MemoryStream(data))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                }
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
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
                    if (previous != ip)
                    {
                        _publicIsp = null;
                        _publicIspDomain = "";
                        _publicIspLogo = null;
                        _logoForDomain = "";
                    }

                    // Look up the ISP that owns this public IP; retry if it failed.
                    bool needIsp = _publicIsp is null || _publicIsp.Length == 0 || _ispForIp != ip;
                    if (needIsp && (DateTime.UtcNow - _ispLastAttemptUtc).TotalSeconds >= 5)
                    {
                        _ispLastAttemptUtc = DateTime.UtcNow;
                        IspInfo info = await PublicIpService.GetIspInfoAsync(ip);
                        if (_publicIp == ip)
                        {
                            _publicIsp = info.Name;
                            _publicIspDomain = info.Domain;
                            _ispForIp = ip;

                            if (!string.IsNullOrEmpty(info.Domain) && _logoForDomain != info.Domain)
                            {
                                byte[]? logoBytes = await PublicIpService.GetIspLogoAsync(info.Domain);
                                if (_publicIp == ip)
                                {
                                    _publicIspLogo = TryCreateImage(logoBytes);
                                    _logoForDomain = info.Domain;
                                }
                            }
                            else if (string.IsNullOrEmpty(info.Domain))
                            {
                                _publicIspLogo = null;
                                _logoForDomain = "";
                            }
                            RenderIsp();
                        }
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

            _history.AddSecond(DateTime.UtcNow, snap.DownloadKbps, snap.UploadKbps, _latestApps);
            _panel.PushTotal(snap.DownloadKbps, snap.UploadKbps);

            // current gateway line: find which configured gateway matches the in-use route
            var match = _config.Gateways.FirstOrDefault(g => g.Ip == snap.GatewayInUse);
            if (match is not null)
            {
                TbCurrentLine.Text = Loc.Format("CurrentLine", GatewayDisplayName(match), match.Ip);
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
                CboGateway.Items.Add(new ComboBoxItem { Content = $"{GatewayDisplayName(g)} · {g.Ip}", Tag = g.Ip });
            }
            CboGateway.SelectedIndex = 0;
            _suppressGatewaySelect = false;
        }

        /// <summary>
        /// When a configured gateway line's IP matches a discovered network device,
        /// display the device's name instead of the configured line name.
        /// </summary>
        private string DiscoveredNameForIp(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return "";
            foreach (var device in _latestDevices)
            {
                if (!string.Equals(device.Ip, ip, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(device.DisplayName)) return device.DisplayName;
            }
            return "";
        }

        private string GatewayDisplayName(GatewayEntry gateway)
        {
            string discovered = DiscoveredNameForIp(gateway.Ip);
            return string.IsNullOrEmpty(discovered) ? gateway.Name : discovered;
        }

        private void RefreshGatewayDisplayNames()
        {
            if (CboGateway.Items.Count == _config.Gateways.Count + 1)
            {
                for (int i = 0; i < _config.Gateways.Count; i++)
                {
                    if (CboGateway.Items[i + 1] is ComboBoxItem item)
                    {
                        GatewayEntry g = _config.Gateways[i];
                        string label = $"{GatewayDisplayName(g)} · {g.Ip}";
                        if (!Equals(item.Content, label)) item.Content = label;
                    }
                }
            }
            if (_current is not null)
            {
                var match = _config.Gateways.FirstOrDefault(g => g.Ip == _current.GatewayInUse);
                if (match is not null)
                    TbCurrentLine.Text = Loc.Format("CurrentLine", GatewayDisplayName(match), match.Ip);
            }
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
            // Open on the card that actually carries the internet connection.
            var target = NetworkMonitor.FindInternetInterface() ?? NetworkMonitor.FindActiveInterface();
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
                _panel.ResetTotal();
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

        // ---------- connection quality ----------

        private void QualityTest_Click(object sender, RoutedEventArgs e)
        {
            if (_qualityTestRunning) return;
            _ = RunQualityTestAsync();
        }

        private async Task RunQualityTestAsync()
        {
            _qualityTestRunning = true;
            BtnQualityTest.IsEnabled = false;
            BtnQualityTest.Content = Loc.Get("QualityTesting");
            TbQualityLevel.Text = Loc.Get("QualityTesting");
            TbQualityLevel.Foreground = (Brush)TryFindResource("TextMuted");
            TbQualityDetail.Text = "";
            RefreshStatus(Loc.Get("StatusQualityLatency"), true);

            try
            {
                var result = await QualityTestService.RunAsync(stage =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        switch (stage)
                        {
                            case QualityStage.Latency:
                                RefreshStatus(Loc.Get("StatusQualityLatency"), true);
                                break;
                            case QualityStage.Download:
                                RefreshStatus(Loc.Get("StatusQualityDownload"), true);
                                break;
                            case QualityStage.Upload:
                                RefreshStatus(Loc.Get("StatusQualityUpload"), true);
                                break;
                            case QualityStage.Analyzing:
                                RefreshStatus(Loc.Get("StatusQualityAnalyzing"), true);
                                break;
                        }
                    }));
                });

                var cfg = ConfigStore.Load();
                cfg.Quality = result;
                ConfigStore.Save(cfg);
                _config.Quality = result;

                RenderQuality();
                RefreshStatus(Loc.Format("StatusQualityDone", Loc.Get("Grade" + result.Grade)), true);
            }
            catch
            {
                RenderQuality();
                RefreshStatus(Loc.Get("StatusQualityFailed"), false);
            }
            finally
            {
                _qualityTestRunning = false;
                BtnQualityTest.IsEnabled = true;
                BtnQualityTest.Content = Loc.Get("QualityTest");
            }
        }

        private void RenderQuality()
        {
            var q = _config.Quality;
            if (q is null)
            {
                TbQualityLevel.Text = Loc.Get("QualityNotTested");
                TbQualityLevel.Foreground = (Brush)TryFindResource("TextMuted");
                TbQualityLevel.ToolTip = null;
                TbQualityDetail.Text = "";
                TbQualityDetail.ToolTip = null;
                return;
            }

            string grade = Loc.Get("Grade" + q.Grade);
            TbQualityLevel.Text = Loc.Format("QualitySummary", grade,
                q.DownloadMbps.ToString("0.#"), q.UploadMbps.ToString("0.#"));
            TbQualityLevel.Foreground = (Brush)TryFindResource(
                q.Grade is "Excellent" or "Good" ? "TextGood" :
                q.Grade == "Fair" ? "TextWarn" : "TextBad");

            string bottleneck = Loc.Get("Bottleneck" + q.Bottleneck);
            string ping = q.PingMs > 0 ? q.PingMs.ToString("0") : "—";
            string detail = q.LoadedPingMs > 0
                ? Loc.Format("QualityDetail", bottleneck, ping, q.LoadedPingMs.ToString("0"))
                : Loc.Format("QualityDetailNoLoad", bottleneck, ping);
            TbQualityDetail.Text = detail;

            string tooltip = detail + "\n" + Loc.Format("QualityScoreTooltip", q.Score);
            TbQualityLevel.ToolTip = tooltip;
            TbQualityDetail.ToolTip = tooltip;
        }

        // ---------- side panel ----------

        private void OnProcessNetUpdated(IReadOnlyList<ProcessNetUsage> list)
        {
            _latestApps = list;
            Dispatcher.BeginInvoke(new Action(() => _panel.PushApps(list)));
        }

        private void ActivityHandle_MouseEnter(object sender, MouseEventArgs e)
        {
            _lastPanelHoverUtc = DateTime.UtcNow;
            if (!_panel.IsShown) ShowSidePanel();
        }

        private void ActivityHandle_Click(object sender, MouseButtonEventArgs e)
        {
            _lastPanelHoverUtc = DateTime.UtcNow;
            if (_panel.IsShown) _panel.HidePanel();
            else ShowSidePanel();
        }

        private void ShowSidePanel()
        {
            if (_devicesPanel.IsShown) _devicesPanel.HidePanel();
            ComputePanelPosition(out double left, out double top, out bool fromRight);
            _panel.ShowPanel(fromRight, left, top);
        }

        private void ShowDevicesPanel()
        {
            if (_panel.IsShown) _panel.HidePanel();
            _devicesPanel.SetDevices(_latestDevices);
            ComputeDevicesPanelPosition(out double left, out double top, out bool fromRight);
            _devicesPanel.ShowPanel(fromRight, left, top);
            _deviceScanner.RequestScan();
        }

        private void DeviceHandle_MouseEnter(object sender, MouseEventArgs e)
        {
            _lastDevicesHoverUtc = DateTime.UtcNow;
            if (!_devicesPanel.IsShown) ShowDevicesPanel();
        }

        private void DeviceHandle_Click(object sender, MouseButtonEventArgs e)
        {
            _lastDevicesHoverUtc = DateTime.UtcNow;
            if (_devicesPanel.IsShown) _devicesPanel.HidePanel();
            else ShowDevicesPanel();
        }

        private void FollowPanel()
        {
            if (_panel.IsShown)
            {
                ComputePanelPosition(out double left, out double top, out _);
                _panel.SetPosition(left, top);
            }
            if (_devicesPanel.IsShown)
            {
                ComputeDevicesPanelPosition(out double left, out double top, out _);
                _devicesPanel.SetPosition(left, top);
            }
        }

        private void ComputeDevicesPanelPosition(out double left, out double top, out bool fromRight)
        {
            Rect wa = SystemParameters.WorkArea;
            double w = _devicesPanel.Width;
            bool preferRight = _devicesPanel.IsShown ? _devicesPanel.FromRight : !Loc.IsRtl;

            double rightSide = Left + ActualWidth - 6;
            double leftSide = Left - w + 6;

            bool rightFits = rightSide + w <= wa.Right + 1;
            bool leftFits = leftSide >= wa.Left - 1;

            if (preferRight && rightFits)
            {
                fromRight = true;
                left = rightSide;
            }
            else if (!preferRight && leftFits)
            {
                fromRight = false;
                left = leftSide;
            }
            else if (rightFits)
            {
                fromRight = true;
                left = rightSide;
            }
            else if (leftFits)
            {
                fromRight = false;
                left = leftSide;
            }
            else
            {
                fromRight = preferRight;
                left = Math.Max(wa.Left, Math.Min(preferRight ? rightSide : leftSide, wa.Right - w));
            }

            top = Top;
            double maxTop = wa.Bottom - _devicesPanel.Height;
            if (top > maxTop) top = Math.Max(wa.Top, maxTop);
            if (top < wa.Top) top = wa.Top;
        }

        private void ComputePanelPosition(out double left, out double top, out bool fromRight)
        {
            Rect wa = SystemParameters.WorkArea;
            double w = _panel.Width;
            bool preferRight = _panel.IsShown ? _panel.FromRight : Loc.IsRtl;

            double rightSide = Left + ActualWidth - 6;
            double leftSide = Left - w + 6;

            bool rightFits = rightSide + w <= wa.Right + 1;
            bool leftFits = leftSide >= wa.Left - 1;

            if (preferRight && rightFits)
            {
                fromRight = true;
                left = rightSide;
            }
            else if (!preferRight && leftFits)
            {
                fromRight = false;
                left = leftSide;
            }
            else if (leftFits)
            {
                fromRight = false;
                left = leftSide;
            }
            else if (rightFits)
            {
                fromRight = true;
                left = rightSide;
            }
            else
            {
                fromRight = preferRight;
                left = Math.Max(wa.Left, Math.Min(preferRight ? rightSide : leftSide, wa.Right - w));
            }

            top = Top;
            double maxTop = wa.Bottom - _panel.Height;
            if (top > maxTop) top = Math.Max(wa.Top, maxTop);
            if (top < wa.Top) top = wa.Top;
        }

        private static bool IsOver(Window window, Point cursor)
        {
            if (!window.IsVisible) return false;
            try
            {
                Point topLeft = window.PointToScreen(new Point(0, 0));
                Point bottomRight = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
                return cursor.X >= topLeft.X && cursor.X <= bottomRight.X &&
                       cursor.Y >= topLeft.Y && cursor.Y <= bottomRight.Y;
            }
            catch
            {
                return false;
            }
        }

        private void OnDeviceScanStarted()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_devicesPanel.IsShown) _devicesPanel.SetScanning(true);
            }));
        }

        private void OnDevicesUpdated(IReadOnlyList<NetworkDeviceInfo> list)
        {
            _latestDevices = list;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_devicesPanel.IsShown) _devicesPanel.SetDevices(list);
                RefreshGatewayDisplayNames();
            }));
        }

        private void OnProfileChanged(NetworkProfileInfo profile)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _history.SetProfile(profile.Id);
                _panel.ResetTotal();
                _devicesPanel.SetProfileName(profile.Name, BuildGatewayLabel(profile));
                if (!string.IsNullOrWhiteSpace(profile.Name))
                    RefreshStatus(Loc.Format("StatusProfileActive", profile.Name), true);
            }));
        }

        private static string BuildGatewayLabel(NetworkProfileInfo p)
        {
            string gw = !string.IsNullOrEmpty(p.GatewayName) ? p.GatewayName
                : (!string.IsNullOrEmpty(p.GatewayIp) ? p.GatewayIp : p.GatewayMac);
            string id = !string.IsNullOrEmpty(p.GatewayMac) ? p.GatewayMac : p.GatewayFingerprint;
            return string.IsNullOrEmpty(id) ? gw : $"{gw} · {id}";
        }

        private void OnNewProfileDetected(NewProfileDetectedEventArgs args)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _profileNameQueue.Enqueue(args);
                if (!_profileNameDialogOpen) ShowNextProfileNamePrompt();
            }));
        }

        private void ShowNextProfileNamePrompt()
        {
            if (_profileNameQueue.Count == 0)
            {
                _profileNameDialogOpen = false;
                return;
            }
            _profileNameDialogOpen = true;
            var args = _profileNameQueue.Dequeue();
            string name = args.SuggestedName;
            _modalDialogOpen = true;
            try
            {
                var dlg = new NetworkNameDialog(args.Profile, args.SuggestedName) { Owner = this };
                dlg.ShowDialog();
                if (!string.IsNullOrWhiteSpace(dlg.ResultName)) name = dlg.ResultName;
                if (string.IsNullOrWhiteSpace(name)) name = Loc.Get("ProfileNameDefault");
                _deviceScanner.SetProfileName(args.Profile.Id, name);
            }
            finally
            {
                _modalDialogOpen = false;
                _lastDevicesHoverUtc = DateTime.UtcNow;
            }
            ShowNextProfileNamePrompt();
        }

        private void EnsureTrayIcon()
        {
            if (_trayIcon is not null) return;
            try
            {
                System.Drawing.Icon? icon = null;
                try
                {
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                }
                catch { }
                _trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Icon = icon ?? System.Drawing.SystemIcons.Application,
                    Text = "Network Switcher",
                    Visible = true
                };
                _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!IsVisible) Show();
                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                        Activate();
                    }
                    catch { }
                }));
            }
            catch
            {
                _trayIcon = null;
            }
        }

        private void OnDeviceStatusChanged(DeviceStatusNotification n)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                EnsureTrayIcon();
                string title = Loc.Format(n.Online ? "NotifyOnlineTitle" : "NotifyOfflineTitle", n.Name);
                string body = Loc.Format(n.Online ? "NotifyOnlineBody" : "NotifyOfflineBody",
                    n.Name, n.ProfileName);
                try
                {
                    if (_trayIcon is not null)
                    {
                        _trayIcon.BalloonTipTitle = title;
                        _trayIcon.BalloonTipText = body;
                        _trayIcon.BalloonTipIcon = n.Online
                            ? System.Windows.Forms.ToolTipIcon.Info
                            : System.Windows.Forms.ToolTipIcon.Warning;
                        _trayIcon.ShowBalloonTip(6000);
                    }
                }
                catch { }
                try
                {
                    // Distinct sound for each state: friendly chime for online, warning for offline.
                    if (n.Online) System.Media.SystemSounds.Asterisk.Play();
                    else System.Media.SystemSounds.Exclamation.Play();
                }
                catch { }
                RefreshStatus((n.Online ? "▲ " : "▼ ") + title, n.Online);
            }));
        }

        private void OnDeviceSwitchRequested(NetworkDeviceInfo device)
        {
            if (!IPAddress.TryParse(device.Ip, out _)) return;
            _config = ConfigStore.Load();
            var existing = _config.Gateways.FirstOrDefault(g =>
                string.Equals(g.Ip, device.Ip, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                _config.Gateways.Remove(existing);
                RefreshStatus(Loc.Format("StatusGatewayRemoved", device.DisplayName), true);
            }
            else
            {
                string name = string.IsNullOrWhiteSpace(device.DisplayName) ? device.Ip : device.DisplayName;
                _config.Gateways.Add(new GatewayEntry { Name = name, Ip = device.Ip });
                RefreshStatus(Loc.Format("StatusGatewayAdded", name), true);
            }
            ConfigStore.Save(_config);
            RebuildGatewayCombo();
            _devicesPanel.SetGateways(_config.Gateways.Select(g => g.Ip));
            RefreshNow();
        }

        private void OnDeviceEditRequested(NetworkDeviceInfo device)
        {
            _modalDialogOpen = true;
            try
            {
                var dlg = new DeviceEditDialog(device) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    _deviceScanner.UpdateDevice(
                        device.Mac, dlg.ResultCustomName, dlg.ResultKindOverride, dlg.ResultSnmp,
                        dlg.ResultColor, dlg.ResultNotifyOnline, dlg.ResultNotifyOffline);
                }
            }
            finally
            {
                _modalDialogOpen = false;
                _lastDevicesHoverUtc = DateTime.UtcNow;
            }
        }

        private void OnDeviceResetRequested()
        {
            _modalDialogOpen = true;
            try
            {
                var result = MessageBox.Show(
                    this,
                    Loc.Get("DevResetConfirm"),
                    Loc.Get("DevResetTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    _deviceScanner.ResetCurrentNetwork();
                    _devicesPanel.SetProfileName("", "");
                }
            }
            finally
            {
                _modalDialogOpen = false;
                _lastDevicesHoverUtc = DateTime.UtcNow;
            }
        }

        private void OnDeviceSnmpRequested(NetworkDeviceInfo device)
        {
            IReadOnlyList<SnmpReading> history = _deviceScanner.GetSnmpHistory(device.Mac);
            if (history.Count == 0) return;
            _modalDialogOpen = true;
            try
            {
                var dlg = new SnmpWindow(device, history) { Owner = this };
                dlg.ShowDialog();
            }
            finally
            {
                _modalDialogOpen = false;
                _lastDevicesHoverUtc = DateTime.UtcNow;
            }
        }

        private void HoverTimer_Tick(object? sender, EventArgs e)
        {
            if (_modalDialogOpen) return;
            if (!IsLoaded || !IsVisible || WindowState == WindowState.Minimized) return;
            if (!GetCursorPos(out POINT point)) return;
            var cursor = new Point(point.X, point.Y);
            var now = DateTime.UtcNow;

            Point topLeft = PointToScreen(new Point(0, 0));
            Point bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));

            bool nearLeft = cursor.X >= topLeft.X - 28 && cursor.X <= topLeft.X + 34 &&
                            cursor.Y >= topLeft.Y - 8 && cursor.Y <= bottomRight.Y + 8;
            bool nearRight = cursor.X >= bottomRight.X - 34 && cursor.X <= bottomRight.X + 28 &&
                             cursor.Y >= topLeft.Y - 8 && cursor.Y <= bottomRight.Y + 8;
            bool nearActivity = Loc.IsRtl ? nearRight : nearLeft;
            bool nearDevices = Loc.IsRtl ? nearLeft : nearRight;

            bool overActivity = IsOver(_panel, cursor);
            bool overDevices = IsOver(_devicesPanel, cursor);

            if (nearActivity || overActivity)
            {
                _lastPanelHoverUtc = now;
                if (!_panel.IsShown) ShowSidePanel();
                else FollowPanel();
            }
            else if (_panel.IsShown && (now - _lastPanelHoverUtc).TotalMilliseconds > 450)
            {
                _panel.HidePanel();
            }

            if (nearDevices || overDevices)
            {
                _lastDevicesHoverUtc = now;
                if (!_devicesPanel.IsShown) ShowDevicesPanel();
                else FollowPanel();
            }
            else if (_devicesPanel.IsShown && (now - _lastDevicesHoverUtc).TotalMilliseconds > 450)
            {
                _devicesPanel.HidePanel();
            }
        }

        // ---------- what's new ----------

        private void ShowWhatsNewIfNeeded()
        {
            try
            {
                var cfg = ConfigStore.Load();
                string current = UpdateService.CurrentVersion.ToString();
                if (string.Equals(cfg.LastSeenVersion, current, StringComparison.OrdinalIgnoreCase))
                    return;
                if (Loc.Get("WhatsNewVersion") != current)
                    return;

                var dlg = new WhatsNewDialog { Owner = this };
                dlg.ShowDialog();

                cfg.LastSeenVersion = current;
                ConfigStore.Save(cfg);
                _config.LastSeenVersion = current;
            }
            catch { }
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
            _hoverTimer.Stop();
            _processMonitor.Updated -= OnProcessNetUpdated;
            _processMonitor.Dispose();
            _deviceScanner.ScanStarted -= OnDeviceScanStarted;
            _deviceScanner.Updated -= OnDevicesUpdated;
            _deviceScanner.ProfileChanged -= OnProfileChanged;
            _deviceScanner.NewProfileDetected -= OnNewProfileDetected;
            _deviceScanner.DeviceStatusChanged -= OnDeviceStatusChanged;
            _deviceScanner.Dispose();
            try
            {
                if (_trayIcon is not null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            }
            catch { }
            _devicesPanel.EditRequested -= OnDeviceEditRequested;
            _devicesPanel.SnmpRequested -= OnDeviceSnmpRequested;
            _devicesPanel.SwitchRequested -= OnDeviceSwitchRequested;
            _devicesPanel.ResetRequested -= OnDeviceResetRequested;
            try { _panel.Close(); } catch { }
            try { _devicesPanel.Close(); } catch { }
            try { _history.SaveNow(); } catch { }
            _monitor.Dispose();
            base.OnClosed(e);
        }
    }
}