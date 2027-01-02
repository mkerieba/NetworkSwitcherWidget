using System;
using System.Windows;
using System.Windows.Threading;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Asks the user to restart the widget to install a downloaded update.
    /// If the user does not decline, the restart happens automatically after
    /// a 10-second countdown.
    /// </summary>
    public partial class UpdateReadyDialog : Window
    {
        private const int CountdownSeconds = 10;
        private readonly DispatcherTimer _timer;
        private readonly string _version;
        private int _remaining = CountdownSeconds;
        private bool _finished;

        public UpdateReadyDialog(string version)
        {
            InitializeComponent();
            _version = string.IsNullOrWhiteSpace(version) ? "" : version.Trim();
            ApplyLanguage();
            UpdateCountdownText();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) =>
            {
                _remaining--;
                if (_remaining <= 0)
                {
                    Accept();
                    return;
                }
                UpdateCountdownText();
            };
            Loaded += (_, _) =>
            {
                _timer.Start();
                try { Activate(); } catch { }
            };
        }

        private void ApplyLanguage()
        {
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = Loc.Get("UpdateReadyTitle");
            TbHeading.Text = Loc.Format("UpdateReadyHeading", _version);
            TbBody.Text = Loc.Get("UpdateReadyBody");
            BtnRestart.Content = Loc.Get("UpdateReadyNow");
            BtnLater.Content = Loc.Get("UpdateReadyLater");
        }

        private void UpdateCountdownText()
        {
            TbCountdown.Text = Loc.Format("UpdateReadyCountdown", _remaining);
        }

        private void Accept()
        {
            if (_finished) return;
            _finished = true;
            _timer.Stop();
            try { DialogResult = true; } catch { Close(); }
        }

        private void Restart_Click(object sender, RoutedEventArgs e) => Accept();

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            if (_finished) return;
            _finished = true;
            _timer.Stop();
            DialogResult = false;
        }

        protected override void OnClosed(EventArgs e)
        {
            _timer.Stop();
            base.OnClosed(e);
        }
    }
}
