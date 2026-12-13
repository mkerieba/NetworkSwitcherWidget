using System.Threading;
using System.Windows;

namespace NetworkSwitcherWidget;

public partial class App : Application
{
    private static Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Keep a single widget instance per session. The installer relaunches
        // the app after an update, and this also avoids duplicates if the user
        // starts it twice.
        _singleInstance = new Mutex(true, "NetworkSwitcherWidget.SingleInstance", out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        var cfg = ConfigStore.Load();
        Loc.Set(cfg.Language);

        // Re-ensure the startup task matches the saved preference (in case the
        // scheduled task was removed or this is a fresh install).
        if (cfg.RunAtStartup && !StartupManager.IsEnabled())
        {
            StartupManager.Enable();
        }
        else if (!cfg.RunAtStartup && StartupManager.IsEnabled())
        {
            StartupManager.Disable();
        }

        base.OnStartup(e);
    }
}