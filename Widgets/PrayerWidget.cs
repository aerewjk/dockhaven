using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Widgets;

/// <summary>
/// Prayer times: the tile shows the next prayer and the time left; the card lists the day's times and lets you set
/// the city and the calculation method (Sunni: Muslim World League, Shia: Jafari). Times come from the Aladhan service.
/// </summary>
public sealed class PrayerWidget : DockWidget
{
    // Ja'fari (Shia) times only; see PrayerTimes.
    private static readonly string[] Names = ["Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha", "Midnight"];

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _next;
    private readonly TextBlock _left;
    private readonly StackPanel _card = new() { FlowDirection = FlowDirection.RightToLeft, Language = System.Windows.Markup.XmlLanguage.GetLanguage("ar-IQ") };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    private WidgetSettings _settings = new();
    private Dictionary<string, TimeSpan>? _times;
    private DateTime _day;
    private string _key = "";
    private bool _failed;
    private CancellationTokenSource? _load;

    public PrayerWidget()
    {
        var icon = Ui.Icon("IconMoon", 12);
        icon.Margin = new Thickness(0, 0, 6, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _next = Ui.Text(UiText.ArabicText("PrayTitle"), 11.5, FontWeights.SemiBold);
        _left = Ui.Text("", 10, brushKey: "TextSecondary"); // not shown in the tile; its text is the tooltip
        text.Children.Add(_next);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle(), 8);
        row.FlowDirection = FlowDirection.RightToLeft;
        row.Language = _card.Language;
        row.SetResourceReference(TextBlock.FontFamilyProperty, "ArabicFont");
        _card.SetResourceReference(TextBlock.FontFamilyProperty, "ArabicFont");
        _popup = new WidgetPopup(_tile);
        _timer.Tick += (_, _) => Tick();
        UiText.Current.PropertyChanged += (_, _) => Tick();
    }

    public override string Id => WidgetIds.Prayer;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        Tick();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        _load?.Cancel();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (!live)
        {
            _timer.Stop();
            return;
        }
        Tick();
        _timer.Start();
    }

    public override void ApplySettings(WidgetSettings settings)
    {
        _settings = settings;
        Tick();
    }

    private static string Name(string key) => UiText.ArabicText("Pray" + key);

    private string CurrentKey() => $"{DateTime.Today:yyyyMMdd}|{_settings.PrayerCity.Trim()}|{_settings.PrayerCountry.Trim()}|{PrayerTimes.Method}|{PrayerTimes.Hanafi}";

    private void Tick()
    {
        // A new day, a new city or a new method means fetching again.
        if (_key != CurrentKey())
        {
            _key = CurrentKey();
            _times = null;
            _failed = false;
            _ = LoadAsync();
        }
        Render();
    }

    private async Task LoadAsync()
    {
        _load?.Cancel();
        var load = _load = new CancellationTokenSource();
        var day = DateTime.Today;
        try
        {
            _times = await PrayerTimes.FetchAsync(_settings.PrayerCity, _settings.PrayerCountry, day, load.Token);
            _day = day;
            _failed = false;
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or FormatException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            _failed = true;
        }
        Render();
    }

    /// <summary>The next of the five prayers (sunrise is shown in the card but is not a prayer) and when it starts.</summary>
    private (string Name, DateTime At)? Next()
    {
        if (_times is null) return null;
        var now = DateTime.Now;
        var skipped = Dockhaven.Services.PrayerReminder.Skipped(((App)Application.Current).FeaturePreferences.Current.PrayerSkip);
        var shown = Names.Where(n => n is not ("Sunrise" or "Midnight") && !skipped.Contains(n)).ToArray();
        foreach (var name in shown)
        {
            var at = _day + _times[name];
            if (at > now) return (name, at);
        }
        // After the last one of the day: tomorrow's first is close enough to today's time for a countdown.
        return (shown[0], _day.AddDays(1) + _times[shown[0]]);
    }

    private static string Left(TimeSpan span) => Dockhaven.Services.TimeFormat.Digits(span.TotalHours >= 1
        ? UiText.ArabicFormat("PrayLeftHours", (int)span.TotalHours, span.Minutes)
        : UiText.ArabicFormat("PrayLeftMinutes", Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))));

    private void Render()
    {
        if (Next() is { } next)
        {
            _next.Text = Name(next.Name) + "  " + Dockhaven.Services.TimeFormat.Short(next.At);
            _left.Text = Left(next.At - DateTime.Now);
        }
        else
        {
            _next.Text = UiText.ArabicText("PrayTitle");
            _left.Text = UiText.ArabicText(_failed ? "PrayOffline" : "PrayLoading");
        }
        _tile.ToolTip = _left.Text;
        if (_popup.IsOpen) Build();
    }

    private void Build()
    {
        _card.Children.Clear();
        _card.Children.Add(Ui.Header(UiText.ArabicText("PrayTitle"), () => _popup.Close()));
        var next = Next();
        if (_times is null)
        {
            var message = Ui.Text(UiText.ArabicText(_failed ? "PrayOffline" : "PrayLoading"), 11.5, brushKey: "TextSecondary");
            message.Margin = new Thickness(0, 0, 0, 8);
            _card.Children.Add(message);
        }
        else
        {
            foreach (var name in Names)
            {
                var current = next?.Name == name;
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var time = Ui.Text(Dockhaven.Services.TimeFormat.Short(_times[name]), 13, current ? FontWeights.Bold : FontWeights.SemiBold);
                time.FlowDirection = FlowDirection.LeftToRight;
                DockPanel.SetDock(time, Dock.Right);
                row.Children.Add(time);
                row.Children.Add(Ui.Text(Name(name), 13, current ? FontWeights.Bold : FontWeights.Normal, current ? "TextPrimary" : "TextSecondary"));
                if (current) row.Children[1].SetValue(TextBlock.ForegroundProperty, Ui.Solid("#FF30D158"));
                _card.Children.Add(row);
            }
        }

        AddCalendarLines();
        var place = new TextBox { Text = _settings.PrayerCity, Margin = new Thickness(0, 10, 0, 0) };
        place.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        place.Tag = UiText.ArabicText("PrayCity");
        place.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || place.Text.Trim() is not { Length: > 0 } city) return;
            UpdateSettings(s => s with { PrayerCity = city });
        };
        _card.Children.Add(place);

        var method = Ui.Text("الطريقة: " + PrayerTimes.MethodName(PrayerTimes.Method, true) + "  ⇄", 11, brushKey: "TextSecondary");
        method.Margin = new Thickness(0, 8, 0, 0);
        method.Cursor = Cursors.Hand;
        method.ToolTip = "اضغط لتغيير طريقة الحساب";
        method.MouseLeftButtonUp += (_, _) => { PrayerTimes.ToggleMethod(); _key = ""; Tick(); };
        _card.Children.Add(method);
        if (!PrayerTimes.IsShia)
        {
            var asr = Ui.Text("العصر: " + (PrayerTimes.Hanafi ? "الحنفي" : "الجمهور") + "  ⇄", 11, brushKey: "TextSecondary");
            asr.Margin = new Thickness(0, 4, 0, 0);
            asr.Cursor = Cursors.Hand;
            asr.MouseLeftButtonUp += (_, _) => { PrayerTimes.ToggleHanafi(); _key = ""; Tick(); };
            _card.Children.Add(asr);
        }

        var source = Ui.Text(UiText.ArabicText("PraySource"), 10, brushKey: "TextSecondary");
        source.Margin = new Thickness(0, 8, 0, 0);
        _card.Children.Add(source);
    }

    /// <summary>The Hijri date, the next occasions, and the direction of the Qibla with an arrow that points the right way.</summary>
    private void AddCalendarLines()
    {
        var adjust = App.Current is App app ? app.Prefs.HijriAdjust : 0;
        var hijri = Hijri.Format(DateTime.Today, adjust, arabic: true);
        if (hijri.Length > 0)
        {
            var line = Ui.Text(hijri, 12.5, FontWeights.SemiBold);
            line.Margin = new Thickness(0, 10, 0, 0);
            _card.Children.Add(line);
            foreach (var extra in new[] { Hijri.NextOccasion(DateTime.Today, adjust, true), Hijri.Countdown(DateTime.Today, adjust, true) })
            {
                if (extra.Length == 0) continue;
                var text = Ui.Text(extra, 11, brushKey: "TextSecondary");
                text.Margin = new Thickness(0, 2, 0, 0);
                _card.Children.Add(text);
            }
        }
        if (PrayerTimes.TryGetPlace(_settings.PrayerCity, _settings.PrayerCountry, out var place))
        {
            var bearing = Qibla.Bearing(place.Lat, place.Lon);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var arrow = new TextBlock { Text = "\u2191", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Ui.Solid("#FF30D158"), FlowDirection = FlowDirection.LeftToRight,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new System.Windows.Media.RotateTransform(bearing), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            row.Children.Add(arrow);
            row.Children.Add(Ui.Text(Qibla.Describe(bearing, arabic: true), 12));
            _card.Children.Add(row);
        }
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            Build();
            _popup.SetContent(_card, 300);
        }
        _popup.Toggle();
    }
}
