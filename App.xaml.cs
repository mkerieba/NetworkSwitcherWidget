using System.Windows;

namespace NetworkSwitcherWidget;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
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