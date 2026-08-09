using System.Windows;

namespace STOAzerothStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        StudioThemeManager.Apply(
            StudioThemeSettingsStore.Load(),
            persist: false);

        base.OnStartup(e);
    }
}
