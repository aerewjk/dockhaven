using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class Settings : Window
{
    private readonly App _app;
    private readonly StackPanel _form = new() { Margin = new(20) };
    private AppOptionsPanel? _options;
    private Preferences Prefs => _app.Prefs;

    internal Settings(App app)
    {
        _app = app;
        Width = 480;
        Height = 650;
        MinWidth = 315;
        MinHeight = 270;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        // The same frosted look as the full Settings window.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SourceInitialized += (_, _) =>
        {
            // Dark title bar and the blurred glass backdrop of Windows 11, as in the full Settings window.
            if (SettingsBackdrop.TryEnable(this, Models.AppTheme.Dark) && Application.Current.Resources.Contains("SettingsGlassMaterial"))
                SetResourceReference(BackgroundProperty, "SettingsGlassMaterial");
        };
        Content = new ScrollViewer { Content = _form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Build();
    }

    internal void RefreshLanguage() => Build();

    internal void RefreshDisplays(Display[] displays) => _options?.RefreshDisplays(displays);

    private void Build()
    {
        _form.Children.Clear();
        Title = T("Dockhaven Settings", "إعدادات Dockhaven");
        FontFamily = Prefs.Arabic ? DockWindow.Arabic : new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Inter");
        FlowDirection = Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = XmlLanguage.GetLanguage(Prefs.Arabic ? "ar-IQ" : "en-US");
        FontSize = 14;
        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 14) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        _form.Children.Add(heading);
        var arabic = Check(T("Arabic interface (العربية)", "واجهة عربية (العربية)"), Prefs.Arabic, on =>
        {
            _app.Change(() => Prefs.Arabic = on);
            Dispatcher.BeginInvoke(Build);
        });
        _form.Children.Add(arabic);
        _form.Children.Add(_options = new AppOptionsPanel(_app));
        _form.Children.Add(Check(T("Full-feature dock on the primary display", "الشريط الكامل على الشاشة الرئيسية"), Prefs.AdvancedDock, on =>
        {
            if (!on && _app.FeatureDock?.RestoreWindowsTaskbar() is { } error)
            {
                MessageBox.Show(this, UiText.LocalizeError(error), Title);
                Dispatcher.BeginInvoke(Build);
                return;
            }
            // Without the full dock there is nothing to replace the taskbar with, so turning it off turns replacement off too.
            _app.Change(() => { Prefs.AdvancedDock = on; if (!on) Prefs.ReplaceTaskbar = false; });
            Dispatcher.BeginInvoke(Build);
        }));
        if (Prefs.AdvancedDock)
        {
            var customize = new Button { Content = T("Customize full-feature dock", "تخصيص الشريط الكامل"), Margin = new(0, 6, 0, 4) };
            customize.Click += (_, _) => _app.FeatureDock?.OpenFeatureSettings();
            _form.Children.Add(customize);
        }
        Row(T("Dock edge", "موضع الشريط"), Choices(
            [T("Bottom", "أسفل"), T("Top", "أعلى"), T("Left", "يسار"), T("Right", "يمين")],
            (int)Prefs.Edge, i => _app.Change(() => Prefs.Edge = (Edge)i)));
        var size = new Slider { Minimum = 26, Maximum = 70, TickFrequency = 2, IsSnapToTickEnabled = true,
            AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft, Value = Prefs.Size, MinWidth = 235 };
        size.ValueChanged += (_, _) => _app.Change(() => Prefs.Size = (int)size.Value);
        Row(T("Icon size", "حجم الأيقونات"), size);
        Row(T("Time format", "نظام الوقت"), Choices([T("24-hour", "24 ساعة"), T("12-hour", "12 ساعة")], Prefs.Hour12 ? 1 : 0, i => _app.Change(() => Prefs.Hour12 = i == 1)));
        _form.Children.Add(Check(T("Auto-hide", "إخفاء تلقائي"), Prefs.AutoHide, v => _app.Change(() => Prefs.AutoHide = v)));
        AddStartup();
        var start = _app.FeaturePreferences;
        var startChoice = Choices(["Dockhaven", "Windows"], start.Current.UseWindowsStart ? 1 : 0,
            index => SaveStart(start.Current with { UseWindowsStart = index == 1 }));
        var startLabel = T("Start menu", "قائمة ابدأ");
        AutomationProperties.SetName(startChoice, startLabel);
        _form.Children.Add(new TextBlock { Text = startLabel, Margin = new(0, 5, 0, 3) });
        _form.Children.Add(startChoice);
        _form.Children.Add(Check(T("Show recently opened apps", "إظهار التطبيقات المفتوحة مؤخرًا"), start.Current.ShowRecentStartApps,
            value => SaveStart(start.Current with { ShowRecentStartApps = value })));
        _form.Children.Add(Check(T("Live glass", "زجاج شفاف حي"), Prefs.Glass, v => _app.Change(() => Prefs.Glass = v)));
        _form.Children.Add(Check(T("Genie animation", "حركة جيني"), Prefs.Genie, v => _app.Change(() => Prefs.Genie = v)));
        _form.Children.Add(new TextBlock { Text = T("Dock effects", "مؤثرات الشريط"), FontWeight = FontWeights.SemiBold, Margin = new(0, 15, 0, 5) });
        var effects = new WrapPanel();
        string[] translated = [T("Snow", "ثلج"), T("Fireworks", "ألعاب نارية"), T("Rays", "أشعة"), T("Rain", "مطر"),
            T("Confetti", "قصاصات احتفالية"), T("Fireflies", "يراعات"), T("Stars", "نجوم"), T("Pet", "حيوان أليف")];
        for (var i = 0; i < EffectsLayer.Kinds.Length; i++)
        {
            var name = EffectsLayer.Kinds[i];
            var check = Check(translated[i], EffectsLayer.ReadKinds(Prefs.Effects).Contains(name), on => _app.Change(() =>
            {
                var active = EffectsLayer.ReadKinds(Prefs.Effects).ToHashSet();
                if (on) active.Add(name);
                else active.Remove(name);
                Prefs.Effects = EffectsLayer.SaveKinds(active);
            }));
            check.Margin = new(0, 4, 14, 4);
            effects.Children.Add(check);
        }
        _form.Children.Add(effects);
        var tools = new WrapPanel { Margin = new(0, 12, 0, 0) };
        foreach (var (label, action) in new (string, Action)[]
        {
            (T("Save settings to a file", "حفظ الإعدادات في ملف"), SaveBackup),
            (T("Restore settings from a file", "استعادة الإعدادات من ملف"), RestoreBackup),
            (T("About Dockhaven", "عن Dockhaven"), () => AboutWindow.Show(_app))
        })
        {
            var button = new Button { Content = label, Margin = new(0, 0, 8, 8), Padding = new(12, 5, 12, 5) };
            button.Click += (_, _) => action();
            tools.Children.Add(button);
        }
        _form.Children.Add(tools);
        _form.Children.Add(new TextBlock { Text = "© 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder", FontSize = 12, Opacity = .6, FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 18, 0, 0) });
    }

    private void SaveBackup()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Dockhaven settings (*.zip)|*.zip", FileName = $"Dockhaven settings {DateTime.Now:yyyy-MM-dd}.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var count = SettingsBackup.Export(App.DataDirectory, dialog.FileName);
            MessageBox.Show(this, T($"Saved {count} settings files.", $"تم حفظ {count} ملفات إعدادات."), Title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, T("Could not save the file.", "تعذّر حفظ الملف."), Title);
        }
    }

    private void RestoreBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Dockhaven settings (*.zip)|*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, T("Restore these settings and restart Dockhaven? Your current settings are kept in a backup folder.",
                "استعادة هذه الإعدادات وإعادة تشغيل Dockhaven؟ ستُحفظ إعداداتك الحالية في مجلد نسخ احتياطي."), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            SettingsBackup.Import(App.DataDirectory, dialog.FileName);
            _app.Restart();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, T("This file is not a valid Dockhaven settings backup.", "هذا الملف ليس نسخة إعدادات صالحة لـ Dockhaven."), Title);
        }
    }

    private void SaveStart(Models.DockSettings settings)
    {
        if (_app.FeaturePreferences.Save(settings) is { } error)
        {
            MessageBox.Show(this, UiText.LocalizeError(error), Title);
            Build();
        }
    }

    private void AddStartup()
    {
        try
        {
            var check = Check(T("Start with Windows", "التشغيل مع Windows"), Preferences.StartsAtLogin(), on =>
            {
                try { Preferences.SetStartup(on); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                {
                    MessageBox.Show(this, T("Windows could not update startup.", "تعذّر تحديث إعدادات بدء التشغيل."), Title);
                    Dispatcher.BeginInvoke(Build);
                }
            });
            if (_app.Smoke) check.IsEnabled = false;
            _form.Children.Add(check);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _form.Children.Add(new TextBlock { Text = T("Startup settings are unavailable.", "إعدادات بدء التشغيل غير متاحة.") });
        }
    }

    private string T(string english, string arabic) => _app.T(english, arabic);

    private static ComboBox Choices(string[] labels, int index, Action<int> changed)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = index, MinWidth = 235 };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex); };
        return combo;
    }

    private static CheckBox Check(string label, bool enabled, Action<bool> changed)
    {
        var check = new CheckBox { Content = label, IsChecked = enabled, Margin = new(0, 5, 0, 5) };
        check.Checked += (_, _) => changed(true);
        check.Unchecked += (_, _) => changed(false);
        return check;
    }

    private void Row(string label, FrameworkElement element)
    {
        var caption = new Label { Content = label, Target = element, Padding = new(0), Margin = new(0, 8, 0, 3) };
        _form.Children.Add(caption);
        AutomationProperties.SetLabeledBy(element, caption);
        _form.Children.Add(element);
    }
}
