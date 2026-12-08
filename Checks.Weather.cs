using System.IO;
using System.Text.Json;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>The backup weather source and the prayer times answer sensibly.</summary>
    private static async Task CheckWeatherAndPrayer(TextWriter log)
    {
        var before = UiText.Current.Language;
        try
        {
            foreach (var (language, info) in UiText.Translated)
            {
                UiText.Current.SetLanguage(language);
                var settings = UiText.Get("Settings");
                if (settings.Length == 0 || settings == "Settings" && language != Dockhaven.Models.AppLanguage.Indonesian)
                    throw new InvalidOperationException($"The {info.Name} translation did not load.");
                if (UiText.Format("ShelfCount", 3).Contains('{')) throw new InvalidOperationException($"The {info.Name} translation lost a placeholder.");
            }
            log.WriteLine($"PASS Translations: {UiText.Translated.Count} extra languages load from the app, and keep their placeholders.");
        }
        finally { UiText.Current.SetLanguage(before); }

        try
        {
            var met = await MetNorwayClient.FetchAsync("Amarah", 31.84, 47.14, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
            if (met.Temperature is < -30 or > 65 || met.Hours.Count == 0 || met.Days.Count == 0 || MetNorwayClient.Code("heavyrainandthunder") != 95
                || MetNorwayClient.Code("partlycloudy_day") != 2 || MetNorwayClient.Code("clearsky_night") != 0)
                throw new InvalidOperationException("MET Norway backup did not give a sensible report.");
            log.WriteLine($"PASS MET Norway backup weather answered ({met.Temperature:0.#} C, {met.Hours.Count} hours, {met.Days.Count} days).");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            log.WriteLine("SKIP MET Norway backup check (no internet): " + ex.Message);
        }

        try
        {
            var times = await PrayerTimes.FetchAsync("Amarah", "Iraq", DateTime.Today, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
            if (!(times["Fajr"] < times["Sunrise"] && times["Sunrise"] < times["Dhuhr"] && times["Dhuhr"] < times["Asr"]
                && times["Asr"] < times["Maghrib"] && times["Maghrib"] < times["Isha"] && times["Isha"] < times["Midnight"]))
                throw new InvalidOperationException("Prayer times were not in order.");
            log.WriteLine($"PASS Shia (Ja'fari) prayer times for Amarah: Fajr {times["Fajr"]:hh\\:mm}, Maghrib {times["Maghrib"]:hh\\:mm}, Isha {times["Isha"]:hh\\:mm}, midnight {times["Midnight"]:hh\\:mm}.");
            var app = (App)App.Current; var saved = (app.Prefs.PrayerMethod, app.Prefs.PrayerHanafi);
            try
            {
                var token = new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;
                app.Prefs.PrayerMethod = 7;
                var tehran = await PrayerTimes.FetchAsync("Amarah", "Iraq", DateTime.Today, token);
                if (PrayerTimes.Method != 7 || !PrayerTimes.IsShia || !(tehran["Fajr"] < tehran["Sunrise"] && tehran["Maghrib"] < tehran["Isha"]) || tehran["Fajr"] == times["Fajr"])
                    throw new InvalidOperationException("The Tehran prayer method did not give its own times.");
                log.WriteLine($"PASS Tehran method gives its own times (Fajr {tehran["Fajr"]} against {times["Fajr"]}).");
                app.Prefs.PrayerMethod = 3; app.Prefs.PrayerHanafi = false;
                var sunni = await PrayerTimes.FetchAsync("Cairo", "Egypt", DateTime.Today, token);
                app.Prefs.PrayerHanafi = true;
                var hanafi = await PrayerTimes.FetchAsync("Cairo", "Egypt", DateTime.Today, token);
                if (PrayerTimes.IsShia || !PrayerTimes.Hanafi || !(sunni["Fajr"] < sunni["Sunrise"] && sunni["Dhuhr"] < sunni["Asr"] && sunni["Asr"] < sunni["Maghrib"])
                    || hanafi["Asr"] <= sunni["Asr"] || hanafi["Dhuhr"] != sunni["Dhuhr"])
                    throw new InvalidOperationException("The Sunni methods or the Hanafi Asr did not behave.");
                log.WriteLine($"PASS Sunni method (Muslim World League) for Cairo: Asr {sunni["Asr"]}, Hanafi Asr {hanafi["Asr"]}.");
            }
            finally { (app.Prefs.PrayerMethod, app.Prefs.PrayerHanafi) = saved; }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            log.WriteLine("SKIP Prayer times: the service could not be reached.");
        }
    }
}
