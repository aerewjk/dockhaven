using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class SettingsWindow
{
    internal Func<IEnumerable<DockApp>>? DockApps { get; init; }
    private IReadOnlyDictionary<string, string>? _pendingIcons;

    private static void PopulateEffectPicker(System.Windows.Controls.WrapPanel panel, string? value, Action<string> changed)
    {
        panel.Children.Clear();
        var active = EffectsLayer.ReadKinds(value);
        foreach (var kind in EffectsLayer.Kinds)
        {
            var toggle = new System.Windows.Controls.CheckBox
            {
                Tag = kind, IsChecked = active.Contains(kind), Margin = new Thickness(0, 5, 14, 5)
            };
            var key = "DockEffect" + char.ToUpperInvariant(kind[0]) + kind[1..];
            toggle.SetBinding(System.Windows.Controls.ContentControl.ContentProperty, new System.Windows.Data.Binding($"[{key}]") { Source = UiText.Current });
            toggle.Checked += (_, _) => changed(ReadEffects(panel));
            toggle.Unchecked += (_, _) => changed(ReadEffects(panel));
            panel.Children.Add(toggle);
        }
    }

    private static string ReadEffects(System.Windows.Controls.WrapPanel panel) => EffectsLayer.SaveKinds(panel.Children
        .OfType<System.Windows.Controls.CheckBox>().Where(toggle => toggle.IsChecked == true).Select(toggle => (string)toggle.Tag));

    private void InitTimeFormat()
    {
        var app = (App)Application.Current;
        TimeFormatBox.SelectedIndex = app.Prefs.Hour12 ? 1 : 0;
        TimeFormatBox.SelectionChanged += (_, _) => { if (TimeFormatBox.SelectedIndex >= 0) app.Change(() => app.Prefs.Hour12 = TimeFormatBox.SelectedIndex == 1); };
    }

    private void DockMode_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowSettings();

    private void About_Click(object sender, RoutedEventArgs e) => AboutWindow.Show((App)Application.Current);

    private void IconTarget_Opened(object? sender, EventArgs e)
    {
        var selected = IconTarget.SelectedValue;
        IconTarget.ItemsSource = (DockApps?.Invoke() ?? []).DistinctBy(app => app.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        IconTarget.SelectedValue = selected;
    }

    private void CustomIcons_Click(object sender, RoutedEventArgs e)
    {
        if (IconTarget.SelectedValue is not string target) return;
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiText.Get("ChooseDockIcon"),
            Filter = UiText.Get("DockIconFiles") + "|*.png;*.jpg;*.jpeg;*.ico;*.bmp",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        if (CustomDockIcons.Read(picker.FileName) is null)
        {
            ShowResult(UiText.Get("InvalidDockIcon"), error: true);
            return;
        }
        SetCustomIcon(target, picker.FileName);
    }

    private void ResetDockIcon_Click(object sender, RoutedEventArgs e)
    {
        if (IconTarget.SelectedValue is string target) SetCustomIcon(target, null);
    }

    private void SetCustomIcon(string target, string? path)
    {
        var previous = _pendingIcons ?? _preferences.Current.CustomIcons;
        if (CustomDockIcons.PathFor(previous, target) == path) return;
        var updated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in previous ?? new Dictionary<string, string>()) updated[item.Key] = item.Value;
        if (path is null) updated.Remove(target);
        else updated[target] = path;
        _pendingIcons = updated;
        PreferenceEdited(this, new RoutedEventArgs());
    }
}
