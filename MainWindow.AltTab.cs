namespace Dockhaven;

public partial class MainWindow
{
    private AltTabSwitcher? _altTab;

    /// <summary>Starts or stops the 3D Alt+Tab switcher to match the setting, and applies its style.</summary>
    private void ApplyAltTab()
    {
        var on = _source is not null && _preferences.Current.AltTabSwitcher
            && (!((App)System.Windows.Application.Current).Smoke || AltTabSwitcher.TestOnlyOwn);
        if (on && _altTab is null) _altTab = new AltTabSwitcher(_preferences.Current.AltTabStyle);
        else if (!on && _altTab is not null) { _altTab.Dispose(); _altTab = null; }
        if (_altTab is not null) _altTab.Style = _preferences.Current.AltTabStyle;
    }
}
