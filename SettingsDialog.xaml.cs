using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NetworkSwitcherWidget
{
    public partial class SettingsDialog : Window
    {
        private readonly GatewayConfig _config;
        private bool _initializing = true;

        public ObservableCollection<GatewayEntry> Gateways { get; } = new();
        public bool Saved { get; private set; }

        public SettingsDialog(GatewayConfig config)
        {
            _config = config;
            InitializeComponent();
            foreach (var g in config.Gateways)
                Gateways.Add(new GatewayEntry { Name = g.Name, Ip = g.Ip });

            foreach (var lang in Loc.Available)
            {
                CboLanguage.Items.Add(new ComboBoxItem { Content = lang.NativeName, Tag = lang.Code });
            }
            var current = Loc.ByCode(config.Language);
            foreach (var item in CboLanguage.Items)
            {
                if (item is ComboBoxItem cbi && (string)cbi.Tag == current.Code)
                {
                    CboLanguage.SelectedItem = cbi;
                    break;
                }
            }

            ChkStartup.IsChecked = config.RunAtStartup;

            GridGateways.ItemsSource = Gateways;
            ApplyLanguage();
            _initializing = false;
        }

        private void ApplyLanguage()
        {
            Title = Loc.Get("STitle");
            TbHeading.Text = Loc.Get("SGatewayLines");
            TbLangLabel.Text = Loc.Get("SLanguage");
            ChkStartup.Content = Loc.Get("SStartup");
            ColName.Header = Loc.Get("SColName");
            ColIp.Header = Loc.Get("SColIp");
            BtnAdd.Content = Loc.Get("SAdd");
            BtnRemove.Content = Loc.Get("SRemove");
            BtnSave.Content = Loc.Get("SSave");
            BtnCancel.Content = Loc.Get("SCancel");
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
            bool ok = enable ? StartupManager.Enable() : StartupManager.Disable();
            RefreshStatus($"Windows startup {(enable ? "enabled" : "disabled")}",
                ok ? "✓" : "✗");

            var cfg = ConfigStore.Load();
            cfg.RunAtStartup = enable;
            ConfigStore.Save(cfg);
        }

        private void RefreshStatus(string text, string icon)
        {
            TbStartupStatus.Text = $"{icon}  {text}";
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            int n = Gateways.Count + 1;
            Gateways.Add(new GatewayEntry { Name = $"Line {n}", Ip = "" });
            GridGateways.SelectedItem = Gateways.Last();
            GridGateways.ScrollIntoView(Gateways.Last());
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (GridGateways.SelectedItem is GatewayEntry entry)
                Gateways.Remove(entry);
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var clean = Gateways
                .Where(g => !string.IsNullOrWhiteSpace(g.Name) || !string.IsNullOrWhiteSpace(g.Ip))
                .Select(g => new GatewayEntry { Name = g.Name.Trim(), Ip = g.Ip.Trim() })
                .ToList();

            var cfg = ConfigStore.Load();
            cfg.Gateways = clean;
            cfg.Language = (CboLanguage.SelectedItem as ComboBoxItem)?.Tag as string ?? Loc.Code;
            cfg.RunAtStartup = ChkStartup.IsChecked == true;
            ConfigStore.Save(cfg);

            Saved = true;
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}