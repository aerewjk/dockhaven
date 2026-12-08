using System.Globalization;

namespace Dockhaven.Services;

/// <summary>
/// The Hijri date and the days to Ramadan, Muharram and the Shia occasions. The calendar is Umm al-Qura; a month can start a day
/// earlier or later where the new moon is sighted, so <c>HijriAdjust</c> (-2 to +2 days) lets the date be matched to the local sighting.
/// </summary>
internal static class Hijri
{
    private static readonly UmAlQuraCalendar Calendar = new();

    private static readonly string[] ArabicMonths =
        ["محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة", "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة"];

    private static readonly string[] EnglishMonths =
        ["Muharram", "Safar", "Rabi' I", "Rabi' II", "Jumada I", "Jumada II", "Rajab", "Sha'ban", "Ramadan", "Shawwal", "Dhu al-Qi'dah", "Dhu al-Hijjah"];

    /// <summary>Occasions as (month, day, Arabic name, English name).</summary>
    private static readonly (int Month, int Day, string Arabic, string English)[] Occasions =
    [
        (1, 1, "رأس السنة الهجرية (محرم)", "Muharram begins"),
        (1, 10, "عاشوراء", "Ashura"),
        (2, 20, "الأربعين", "Arbaeen"),
        (9, 1, "شهر رمضان", "Ramadan begins"),
        (10, 1, "عيد الفطر", "Eid al-Fitr"),
        (12, 10, "عيد الأضحى", "Eid al-Adha"),
        (12, 18, "عيد الغدير", "Eid al-Ghadir")
    ];

    public static bool TryOf(DateTime day, int adjust, out (int Year, int Month, int Day) date)
    {
        date = default;
        try
        {
            var shifted = day.Date.AddDays(adjust);
            date = (Calendar.GetYear(shifted), Calendar.GetMonth(shifted), Calendar.GetDayOfMonth(shifted));
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    /// <summary>"23 جمادى الآخرة 1448" / "23 Jumada II 1448".</summary>
    public static string Format(DateTime day, int adjust, bool arabic) => !TryOf(day, adjust, out var date) ? ""
        : TimeFormat.Digits($"{date.Day} {(arabic ? ArabicMonths : EnglishMonths)[date.Month - 1]} {date.Year}");

    /// <summary>Whole days from <paramref name="from"/> to the next time the Hijri month/day comes round (0 = today), or -1 when out of range.</summary>
    public static int DaysUntil(DateTime from, int month, int day, int adjust)
    {
        for (var offset = 0; offset <= 400; offset++)
        {
            if (!TryOf(from.AddDays(offset), adjust, out var date)) return -1;
            if (date.Month == month && date.Day == day) return offset;
        }
        return -1;
    }

    /// <summary>"رمضان بعد 83 يومًا · محرم بعد 205 أيام" (the next Ramadan and the next Muharram).</summary>
    public static string Countdown(DateTime from, int adjust, bool arabic)
    {
        var parts = new List<string>();
        foreach (var (month, day, ar, en) in new[] { (9, 1, "رمضان", "Ramadan"), (1, 1, "محرم", "Muharram") })
        {
            var days = DaysUntil(from, month, day, adjust);
            if (days < 0) continue;
            parts.Add(arabic ? $"{ar} {Days(days, true)}" : $"{en} {Days(days, false)}");
        }
        return TimeFormat.Digits(string.Join(" · ", parts));
    }

    /// <summary>The nearest occasion within 40 days ("عاشوراء بعد 12 يومًا"), or empty.</summary>
    public static string NextOccasion(DateTime from, int adjust, bool arabic)
    {
        (int Days, string Name)? best = null;
        foreach (var (month, day, ar, en) in Occasions)
        {
            var days = DaysUntil(from, month, day, adjust);
            if (days >= 0 && days <= 40 && (best is null || days < best.Value.Days)) best = (days, arabic ? ar : en);
        }
        return best is { } found ? TimeFormat.Digits($"{found.Name} {Days(found.Days, arabic)}") : "";
    }

    private static string Days(int days, bool arabic)
    {
        if (!arabic) return days == 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days";
        return days switch
        {
            0 => "اليوم",
            1 => "غدًا",
            2 => "بعد يومين",
            <= 10 => $"بعد {days} أيام",
            _ => $"بعد {days} يومًا"
        };
    }
}
