using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Dockhaven;

internal static class Prayer
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly (string Field, string Label)[] Names =
        [("Fajr", "الفجر"), ("Sunrise", "الشروق"), ("Dhuhr", "الظهر"), ("Asr", "العصر"), ("Maghrib", "المغرب"), ("Isha", "العشاء"), ("Midnight", "منتصف الليل الشرعي")];

    internal static void Show(App app)
    {
        var prefs = app.Prefs;
        var panel = new StackPanel { Margin = new(20) };
        var window = new Window
        {
            Title = "أوقات الصلاة", Content = panel, Width = 380, Height = 560, MinWidth = 315, MinHeight = 430,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, FontSize = 15, FontFamily = DockWindow.Arabic,
            FlowDirection = FlowDirection.RightToLeft, Language = XmlLanguage.GetLanguage("ar-IQ")
        };
        var city = new TextBox { Text = prefs.PrayerCity, MaxLength = 100 };
        var country = new TextBox { Text = prefs.PrayerCountry, MaxLength = 100 };
        foreach (var (label, input) in new (string, Control)[] { ("المدينة", city), ("الدولة", country) })
        {
            panel.Children.Add(new Label { Content = label, Target = input });
            panel.Children.Add(input);
        }
        var methodButton = new Button { Margin = new(0, 12, 0, 0), Padding = new(10, 3, 10, 3) };
        void ShowMethod() => methodButton.Content = "الطريقة: " + Dockhaven.Services.PrayerTimes.MethodName(Dockhaven.Services.PrayerTimes.Method, true);
        ShowMethod();
        panel.Children.Add(methodButton);
        var asrButton = new Button { Margin = new(0, 6, 0, 0), Padding = new(10, 3, 10, 3) };
        void ShowAsr()
        {
            asrButton.Visibility = IsSunni() ? Visibility.Visible : Visibility.Collapsed;
            asrButton.Content = "العصر: " + (Dockhaven.Services.PrayerTimes.Hanafi ? "الحنفي" : "الجمهور (الشافعي والمالكي والحنبلي)");
        }
        static bool IsSunni() => !Dockhaven.Services.PrayerTimes.IsShia;
        ShowAsr();
        panel.Children.Add(asrButton);
        var refresh = new Button { Content = "عرض الأوقات", Margin = new(0, 10, 0, 8), Padding = new(10, 3, 10, 3) };
        panel.Children.Add(refresh);
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
        panel.Children.Add(new ScrollViewer { Content = result, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 290 });
        var cancellation = new CancellationTokenSource();
        window.Closed += (_, _) => { cancellation.Cancel(); cancellation.Dispose(); };
        async Task Load()
        {
            var selectedCity = city.Text.Trim();
            var selectedCountry = country.Text.Trim();
            if (selectedCity.Length == 0 || selectedCountry.Length == 0)
            {
                result.Text = "أدخل المدينة والدولة.";
                return;
            }
            refresh.IsEnabled = false;
            result.Text = "جارٍ تحميل أوقات الصلاة…";
            try
            {
                var token = cancellation.Token;
                var times = await Dockhaven.Services.PrayerTimes.FetchAsync(selectedCity, selectedCountry, DateTime.Today, token);
                token.ThrowIfCancellationRequested();
                var lines = Names.Select(n => $"{n.Label}   \u200E{Dockhaven.Services.TimeFormat.Short(times[n.Field])}\u200E").ToList();
                lines.Add("");
                lines.Add(Dockhaven.Services.Hijri.Format(DateTime.Today, prefs.HijriAdjust, arabic: true));
                lines.Add(Dockhaven.Services.Hijri.NextOccasion(DateTime.Today, prefs.HijriAdjust, true));
                lines.Add(Dockhaven.Services.Hijri.Countdown(DateTime.Today, prefs.HijriAdjust, true));
                if (Dockhaven.Services.PrayerTimes.TryGetPlace(selectedCity, selectedCountry, out var place))
                    lines.Add(Dockhaven.Services.Qibla.Describe(Dockhaven.Services.Qibla.Bearing(place.Lat, place.Lon), arabic: true));
                result.Text = string.Join(Environment.NewLine, lines.Where((line, i) => line.Length > 0 || i == Names.Length));
                if (prefs.PrayerCity != selectedCity || prefs.PrayerCountry != selectedCountry)
                    app.Change(() => { prefs.PrayerCity = selectedCity; prefs.PrayerCountry = selectedCountry; });
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                if (window.IsVisible) result.Text = "تعذّر تحميل الأوقات. تحقّق من المدينة والاتصال بالإنترنت ثم حاول مجددًا.";
            }
            finally { if (window.IsVisible) refresh.IsEnabled = true; }
        }
        methodButton.Click += async (_, _) => { Dockhaven.Services.PrayerTimes.ToggleMethod(); ShowMethod(); await Load(); };
        refresh.Click += async (_, _) => await Load();
        window.Loaded += async (_, _) => await Load();
        window.Show();
    }
}
