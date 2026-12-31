using System.Windows;
using StatMonitor.Services;

namespace StatMonitor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Apply(false);
    }
}
