using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Prayer times for the chosen method, Shia (Ja'fari, Tehran) or Sunni (Muslim World League, Umm al-Qura, Egyptian, ISNA, Karachi, with the
/// Hanafi Asr option), calculated by the Aladhan service for the exact coordinates of the chosen place. The place is found
/// with Open-Meteo's geocoder (real latitude and longitude), not by guessing from a city name, so every location gets its own times.
/// </summary>
internal static class PrayerTimes
{
    /// <summary>The calculation methods offered, by Aladhan method number: the two Shia ones first, then the Sunni ones.</summary>
    public static readonly (int Id, string English, string Arabic, bool Shia)[] Methods =
    [
        (0, "Shia Ithna-Ashari (Leva Institute, Qum)", "جعفري (معهد ليفا، قم)", true),
        (7, "Shia - University of Tehran", "شيعي - جامعة طهران", true),
        (3, "Sunni - Muslim World League", "سني - رابطة العالم الإسلامي", false),
        (4, "Sunni - Umm al-Qura (Makkah)", "سني - أم القرى (مكة المكرمة)", false),
        (5, "Sunni - Egyptian General Authority", "سني - الهيئة المصرية العامة للمساحة", false),
        (2, "Sunni - ISNA (North America)", "سني - أمريكا الشمالية (ISNA)", false),
        (1, "Sunni - University of Islamic Sciences, Karachi", "سني - جامعة العلوم الإسلامية، كراتشي", false),
    ];

    /// <summary>The method chosen in settings (a Shia one when the saved number is not on the list).</summary>
    public static int Method => App.Current is App app && Methods.Any(m => m.Id == app.Prefs.PrayerMethod) ? app.Prefs.PrayerMethod : 0;

    public static bool IsShia => Methods.First(m => m.Id == Method).Shia;

    /// <summary>Asr by the Hanafi school (the shadow is twice the object) instead of the standard one; for Sunni methods.</summary>
    public static bool Hanafi => App.Current is App app && app.Prefs.PrayerHanafi && !IsShia;

    public static string MethodName(int method, bool arabic) =>
        Methods.FirstOrDefault(m => m.Id == method) is { English: not null } m ? (arabic ? m.Arabic : m.English) : "";

    /// <summary>Switches to the next method on the list and saves the choice.</summary>
    public static void ToggleMethod() => ((App)App.Current).Change(() =>
        ((App)App.Current).Prefs.PrayerMethod = Methods[(Array.FindIndex(Methods, m => m.Id == Method) + 1) % Methods.Length].Id);

    public static void ToggleHanafi() => ((App)App.Current).Change(() => ((App)App.Current).Prefs.PrayerHanafi = !((App)App.Current).Prefs.PrayerHanafi);

    public static readonly string[] Fields = ["Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha", "Midnight"];

    private static readonly Dictionary<string, (double Lat, double Lon)> Places = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The day's times by field name ("Fajr", "Maghrib"…) as clock times in the place's own time zone.</summary>
    public static async Task<Dictionary<string, TimeSpan>> FetchAsync(string city, string country, DateTime day, CancellationToken token)
    {
        var (lat, lon) = await LocateAsync(city.Trim(), country.Trim(), token).ConfigureAwait(false);
        var url = "https://api.aladhan.com/v1/timings/" + day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
            + FormattableString.Invariant($"?latitude={lat:0.0000}&longitude={lon:0.0000}&method={Method}&school={(Hanafi ? 1 : 0)}");
        var json = await WidgetHttp.Client.GetStringAsync(url, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var timings = document.RootElement.GetProperty("data").GetProperty("timings");
        var times = new Dictionary<string, TimeSpan>();
        foreach (var name in Fields)
        {
            // Values look like "04:35" or "04:35 (+03)".
            var raw = timings.GetProperty(name).GetString() ?? "";
            times[name] = TimeSpan.ParseExact(raw[..5], @"hh\:mm", CultureInfo.InvariantCulture);
        }
        return times;
    }

    /// <summary>The coordinates found for a place earlier (after its times were fetched), for the Qibla direction.</summary>
    public static bool TryGetPlace(string city, string country, out (double Lat, double Lon) place)
    {
        lock (Places) return Places.TryGetValue(city.Trim() + "|" + country.Trim(), out place);
    }

    private static async Task<(double Lat, double Lon)> LocateAsync(string city, string country, CancellationToken token)
    {
        var key = city + "|" + country;
        lock (Places)
        {
            if (Places.TryGetValue(key, out var known)) return known;
        }
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=10&format=json&language=en&name=" + Uri.EscapeDataString(city);
        var json = await WidgetHttp.Client.GetStringAsync(url, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            throw new InvalidOperationException("Place not found.");
        // Prefer a result in the chosen country; the geocoder ranks by population.
        JsonElement? best = null;
        foreach (var result in results.EnumerateArray())
        {
            var inCountry = (result.TryGetProperty("country", out var name) && string.Equals(name.GetString(), country, StringComparison.OrdinalIgnoreCase))
                || (result.TryGetProperty("country_code", out var code) && string.Equals(code.GetString(), country, StringComparison.OrdinalIgnoreCase));
            if (inCountry) { best = result; break; }
        }
        var place = best ?? results[0];
        var found = (place.GetProperty("latitude").GetDouble(), place.GetProperty("longitude").GetDouble());
        lock (Places) Places[key] = found;
        return found;
    }
}
