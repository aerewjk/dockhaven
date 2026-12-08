using System.Globalization;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// Every clock, date and prayer time is written through here: the 12-hour or 24-hour clock, optional seconds, the date style,
/// and, in the Arabic interface, Arabic AM/PM (ص / م) and Arabic-Indic digits (٠١٢٣٤٥٦٧٨٩) so time and date read fully Arabic.
/// </summary>
internal static class TimeFormat
{
    private static readonly CultureInfo Latin = CultureInfo.InvariantCulture;

    public static bool Use12 { get; set; }
    public static bool AlwaysSeconds { get; set; }
    /// <summary>0 = the widget's own format, 1 = 02/12/2026, 2 = 2026-12-02, 3 = long, with the year.</summary>
    public static int DateStyle { get; set; }

    /// <summary>Set by tests to force a language; otherwise the interface language decides.</summary>
    internal static bool? ArabicOverride { get; set; }

    public static bool Arabic => ArabicOverride
        ?? (Application.Current is App { FeatureDock: null } app ? app.Prefs.Arabic
            : UiText.Get("CultureName").StartsWith("ar", StringComparison.OrdinalIgnoreCase));

    /// <summary>Turns 0-9 into Arabic-Indic digits when the interface is Arabic.</summary>
    public static string Digits(string text)
    {
        if (!Arabic) return text;
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++) span[i] = source[i] is >= '0' and <= '9' ? (char)('٠' + (source[i] - '0')) : source[i];
        });
    }

    /// <summary>"17:03" or "5:03".</summary>
    public static string HourMinute(DateTime time) => Digits(Use12
        ? $"{Hour12(time)}:{time.ToString("mm", Latin)}"
        : time.ToString("HH:mm", Latin));

    /// <summary>The hour alone, two digits: "17" or "05".</summary>
    public static string Hour(DateTime time) => Digits(Use12 ? Hour12(time).ToString("00", Latin) : time.ToString("HH", Latin));

    public static string Minute(DateTime time) => Digits(time.ToString("mm", Latin));

    /// <summary>":07" (seconds with their colon).</summary>
    public static string Seconds(DateTime time) => Digits(time.ToString(":ss", Latin));

    /// <summary>" PM" in 12-hour mode (" م" in Arabic), nothing in 24-hour mode.</summary>
    public static string Suffix(DateTime time) => !Use12 ? "" :
        Arabic ? (time.Hour < 12 ? " ص" : " م") : (time.Hour < 12 ? " AM" : " PM");

    public static string Short(DateTime time, bool seconds = false) =>
        HourMinute(time) + (seconds ? Seconds(time) : "") + Suffix(time);

    /// <summary>A time of day such as a prayer time.</summary>
    public static string Short(TimeSpan timeOfDay) => Short(DateTime.Today.Add(TimeSpan.FromTicks(timeOfDay.Ticks % TimeSpan.TicksPerDay)));

    /// <summary>A date in the chosen style, in the culture's own day and month names; <paramref name="defaultFormat"/> is the widget's format for style 0.</summary>
    public static string Date(DateTime day, CultureInfo culture, string defaultFormat) => Digits(DateStyle switch
    {
        1 => day.ToString("dd/MM/yyyy", Latin),
        2 => day.ToString("yyyy-MM-dd", Latin),
        3 => day.ToString("dddd, d MMMM yyyy", culture),
        _ => day.ToString(defaultFormat, culture)
    });

    private static int Hour12(DateTime time) => time.Hour % 12 == 0 ? 12 : time.Hour % 12;
}
