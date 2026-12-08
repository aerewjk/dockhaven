using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// The options that only the compact settings had (display, Windows key, taskbar replacement, Hijri and prayer
/// reminders, running apps, latency, tools). One panel, shown in the full Settings window and in the compact
/// window used when the full dock is off, so there is a single place for them.
/// </summary>
internal sealed class AppOptionsPanel : StackPanel
{
    private readonly App _app;
    private readonly ComboBox _screens = new() { MinWidth = 235 };
    private string[] _choices = [];
    private bool _building;
    private Preferences Prefs => _app.Prefs;

    internal AppOptionsPanel(App app)
    {
        _app = app;
        Build();
    }

    private string T(string english, string arabic) => _app.T(english, arabic);

    internal void Rebuild() => Build();

    private void Build()
    {
        _building = true;
        Children.Clear();
        _screens.SelectionChanged -= SelectDisplay;
        _choices = [];
        RefreshDisplays(Displays.Read());
        _screens.SelectionChanged += SelectDisplay;
        Row(T("Display", "الشاشة"), _screens);
        var displays = Displays.Read();
        var destinations = new[] { "active", "primary" }.Concat(displays.Select(d => d.Key)).ToArray();
        var startDisplay = new ComboBox { ItemsSource = new[] { T("Active window", "النافذة النشطة"), T("Primary display", "الشاشة الرئيسية") }
            .Concat(displays.Select(d => d.Id)).ToArray(), SelectedIndex = Array.IndexOf(destinations, Prefs.KeyboardStartDisplay) };
        startDisplay.SelectionChanged += (_, _) =>
        {
            if (startDisplay.SelectedIndex >= 0) _app.Change(() => Prefs.KeyboardStartDisplay = destinations[startDisplay.SelectedIndex]);
        };
        Row(T("Windows key opens Start on", "يفتح مفتاح ويندوز القائمة على"), startDisplay);
        // Turning it on starts the full dock and replaces the taskbar in one step.
        Children.Add(Check(T("Replace the Windows taskbar", "استبدال شريط مهام Windows"), Prefs.ReplaceTaskbar, on =>
        {
            if (!on && _app.FeatureDock?.RestoreWindowsTaskbar() is { } error)
            {
                MessageBox.Show(Owner, UiText.LocalizeError(error), "Dockhaven");
                Dispatcher.BeginInvoke(Build);
                return;
            }
            _app.Change(() => { Prefs.ReplaceTaskbar = on; if (on) Prefs.AdvancedDock = true; });
            if (on) _app.FeatureDock?.StartReplacementMode();
            Dispatcher.BeginInvoke(Build);
        }));
        Row(T("Date style", "نمط التاريخ"), Choices([T("Widget default", "الافتراضي"), "02/12/2026", "2026-12-02", T("Long, with year", "طويل مع السنة")],
            Prefs.DateStyle, i => _app.Change(() => Prefs.DateStyle = i)));
        Row(T("Hijri date adjustment (moon sighting)", "تعديل التاريخ الهجري (رؤية الهلال)"), Choices(["-2", "-1", "0", "+1", "+2"],
            Math.Clamp(Prefs.HijriAdjust, -2, 2) + 2, i => _app.Change(() => Prefs.HijriAdjust = i - 2)));
        Children.Add(Check(T("Prayer reminders", "تنبيهات الصلاة"), Prefs.PrayerReminder, v => _app.Change(() => Prefs.PrayerReminder = v)));
        int[] reminderMinutes = [0, 5, 10, 15, 30];
        Row(T("Remind me before the prayer", "التنبيه قبل الصلاة"), Choices(
            [T("At the time only", "عند الوقت فقط"), T("5 minutes", "5 دقائق"), T("10 minutes", "10 دقائق"), T("15 minutes", "15 دقيقة"), T("30 minutes", "30 دقيقة")],
            Math.Max(0, Array.IndexOf(reminderMinutes, Prefs.PrayerReminderMinutes)), i => _app.Change(() => Prefs.PrayerReminderMinutes = reminderMinutes[i])));
        Children.Add(Check(T("Reminder sound", "صوت التنبيه"), Prefs.PrayerSound, v => _app.Change(() => Prefs.PrayerSound = v)));
        Children.Add(Check(T("Show running apps", "إظهار التطبيقات قيد التشغيل"), Prefs.RunningApps, v => _app.Change(() => Prefs.RunningApps = v)));
        Children.Add(Check(T("Internet latency", "زمن استجابة الإنترنت"), Prefs.Internet, v => _app.Change(() => Prefs.Internet = v)));
        var tools = new WrapPanel { Margin = new(0, 12, 0, 0) };
        foreach (var (label, action) in new (string, Action)[]
        {
            ("أوقات الصلاة", () => Prayer.Show(_app)),
            (T("Pin a workspace shortcut…", "تثبيت اختصار مساحة عمل…"), PickWorkspace),
            (T("Measure for 60 seconds", "قياس الأداء لمدة ٦٠ ثانية"), () => ResourceSample.Show(_app)),
            (T("Taskbar recovery and rollback", "استعادة شريط المهام والإصدار السابق"), OpenRecovery)
        })
        {
            var button = new Button { Content = label, Margin = new(0, 0, 8, 8), Padding = new(12, 5, 12, 5) };
            button.Click += (_, _) => action();
            tools.Children.Add(button);
        }
        Children.Add(tools);
        _building = false;
    }

    private Window? Owner => Window.GetWindow(this);

    private void OpenRecovery()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Dockhaven Recovery.exe");
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show(Owner, T("Extract Dockhaven Recovery.exe beside Dockhaven.exe from the portable archive.", "استخرج أداة الاستعادة بجانب ملف الشريط من الحزمة المحمولة."), "Dockhaven"); }
    }

    private void PickWorkspace()
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = T("Choose a workspace shortcut", "اختر اختصار مساحة العمل"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), DereferenceLinks = false,
            Filter = T("Workspace shortcuts", "اختصارات مساحات العمل") + "|*.lnk" };
        if (picker.ShowDialog(Owner) != true) return;
        if (_app.FeatureDock is { } dock) dock.PinWorkspace(picker.FileName);
        else _app.PinFiles([picker.FileName]);
    }

    internal void RefreshDisplays(Display[] displays)
    {
        string[] keys = ["primary", "all", .. displays.Select(d => d.Key)];
        if (keys.SequenceEqual(_choices)) return;
        _screens.SelectionChanged -= SelectDisplay;
        _choices = keys;
        _screens.ItemsSource = new[] { T("Primary display", "الشاشة الرئيسية"), T("All displays", "كل الشاشات") }
            .Concat(displays.Select(d => $"{d.Id.Replace(@"\\.\DISPLAY", T("Display ", "الشاشة "))} · {d.Work.Width} × {d.Work.Height}"))
            .ToArray();
        var selectedKey = displays.FirstOrDefault(d => d.Id == Prefs.Screen).Key ?? Prefs.Screen;
        _screens.SelectedIndex = Array.IndexOf(_choices, selectedKey) is var i && i >= 0 ? i : 0;
        if (!_building) Dispatcher.BeginInvoke(Build);
    }

    private void SelectDisplay(object sender, SelectionChangedEventArgs e)
    {
        if (_screens.SelectedIndex >= 0)
            _app.Change(() => Prefs.Screen = _choices[_screens.SelectedIndex]);
    }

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
        Children.Add(caption);
        AutomationProperties.SetLabeledBy(element, caption);
        Children.Add(element);
    }
}
