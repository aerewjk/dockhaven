using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// A pop-up (and an optional sound) a few minutes before each of the five prayers and again when its time comes.
/// It checks every 15 seconds and never repeats a reminder.
/// </summary>
internal sealed class PrayerReminder : IDisposable
{
    public static readonly string[] Prayers = ["Fajr", "Dhuhr", "Asr", "Maghrib", "Isha"];

    private static readonly Dictionary<string, (string Arabic, string English)> Names = new()
    {
        ["Fajr"] = ("الفجر", "Fajr"),
        ["Dhuhr"] = ("الظهر", "Dhuhr"),
        ["Asr"] = ("العصر", "Asr"),
        ["Maghrib"] = ("المغرب", "Maghrib"),
        ["Isha"] = ("العشاء", "Isha")
    };

    private readonly App _app;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
    private Dictionary<string, TimeSpan>? _times;
    private DateTime _day;
    private DateTime _last = DateTime.Now;
    private bool _loading;
    private string _place = "";

    public PrayerReminder(App app)
    {
        _app = app;
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>
    /// The reminders that fall in the time since the last check: "before" ones <paramref name="minutesBefore"/> minutes ahead of each
    /// prayer and "at" ones at its time. A moment more than two minutes old (the PC was asleep) is not announced late.
    /// </summary>
    internal static List<(string Prayer, bool AtTime)> Due(IReadOnlyDictionary<string, TimeSpan> times, DateTime day, DateTime last, DateTime now, int minutesBefore, ISet<string>? skip = null)
    {
        var lower = last > now.AddMinutes(-2) ? last : now.AddMinutes(-2);
        var due = new List<(string, bool)>();
        foreach (var prayer in Prayers)
        {
            if (skip?.Contains(prayer) == true || !times.TryGetValue(prayer, out var span)) continue;
            var at = day.Date + span;
            if (minutesBefore > 0 && InWindow(at.AddMinutes(-minutesBefore), lower, now)) due.Add((prayer, false));
            if (InWindow(at, lower, now)) due.Add((prayer, true));
        }
        return due;
    }

    /// <summary>The prayers the user left out of reminders and the dock countdown ("Fajr,Dhuhr"). Never all five: then nothing is skipped.</summary>
    internal static HashSet<string> Skipped(string? list)
    {
        var skipped = (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Prayers.Contains).ToHashSet();
        return skipped.Count >= Prayers.Length ? [] : skipped;
    }

    private static bool InWindow(DateTime moment, DateTime lower, DateTime now) => moment > lower && moment <= now;

    private void Check()
    {
        var prefs = _app.Prefs;
        var now = DateTime.Now;
        var last = _last;
        _last = now;
        if (!prefs.PrayerReminder) return;
        var place = prefs.PrayerCity + "|" + prefs.PrayerCountry + "|" + PrayerTimes.Method + "|" + PrayerTimes.Hanafi;
        if ((_times is null || _day != now.Date || _place != place) && !_loading)
        {
            _ = LoadAsync(now.Date, place, prefs.PrayerCity, prefs.PrayerCountry);
            return;
        }
        if (_times is null) return;
        foreach (var (prayer, atTime) in Due(_times, _day, last, now, prefs.PrayerReminderMinutes, Skipped(_app.FeaturePreferences.Current.PrayerSkip)))
            Announce(prayer, atTime, prefs.PrayerReminderMinutes, prefs.PrayerSound);
    }

    private async Task LoadAsync(DateTime day, string place, string city, string country)
    {
        _loading = true;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            _times = await PrayerTimes.FetchAsync(city, country, day, cancel.Token);
            _day = day;
            _place = place;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            or KeyNotFoundException or FormatException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            // Offline: try again in a minute (the timer asks again after this flag clears).
            await Task.Delay(TimeSpan.FromSeconds(45));
        }
        finally { _loading = false; }
    }

    private void Announce(string prayer, bool atTime, int minutes, bool sound)
    {
        var arabic = TimeFormat.Arabic;
        var name = arabic ? Names[prayer].Arabic : Names[prayer].English;
        var when = _times is { } times ? TimeFormat.Short(times[prayer]) : "";
        var text = atTime
            ? arabic ? $"حان الآن وقت صلاة {name}" : $"It is time for {name}"
            : arabic ? TimeFormat.Digits($"صلاة {name} بعد {minutes} دقيقة") : $"{name} in {minutes} minutes";
        var azan = atTime && sound && _app.FeaturePreferences.Current.PrayerAzan && PrayerAzan.Prayers.Contains(prayer);
        PrayerToast.Show(arabic ? "أوقات الصلاة" : "Prayer times", text, when, sound && !azan, arabic, azan);
    }
}

/// <summary>A small pop-up at the top centre of the screen that never takes focus and closes itself.</summary>
internal static class PrayerToast
{
    private static Window? _open;

    internal static bool IsOpen => _open is not null;
    internal static void CloseOpen() => _open?.Close();

    public static void Show(string title, string text, string time, bool sound, bool arabic, bool azan = false)
    {
        _open?.Close();
        if (!azan) PrayerAzan.Stop();
        var panel = new StackPanel { Margin = new Thickness(18, 12, 18, 12), FlowDirection = arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6)) });
        panel.Children.Add(new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 2, 0, 0) });
        if (time.Length > 0)
            panel.Children.Add(new TextBlock { Text = time, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), FlowDirection = FlowDirection.LeftToRight,
                HorizontalAlignment = arabic ? HorizontalAlignment.Right : HorizontalAlignment.Left });
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Focusable = false,
            FontFamily = arabic ? DockWindow.Arabic : new FontFamily("Segoe UI"), Cursor = Cursors.Hand,
            Content = new Border
            {
                CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x1E)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), MinWidth = 260, Child = panel
            }
        };
        window.MouseLeftButtonUp += (_, _) => window.Close();
        window.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            window.Left = area.Left + (area.Width - window.ActualWidth) / 2;
            window.Top = area.Top + 16;
        };
        // While the azan plays the pop-up stays (a click on it stops the azan and closes it); otherwise it leaves after 14 seconds.
        var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(azan ? 400 : 14) };
        close.Tick += (_, _) => { close.Stop(); window.Close(); };
        window.Closed += (_, _) => { close.Stop(); if (azan) PrayerAzan.Stop(); if (_open == window) _open = null; };
        if (azan) PrayerAzan.Play(() => window.Dispatcher.BeginInvoke(() => { if (window.IsLoaded) window.Close(); }));
        _open = window;
        window.Show();
        close.Start();
        if (sound) System.Media.SystemSounds.Asterisk.Play();
    }
}
