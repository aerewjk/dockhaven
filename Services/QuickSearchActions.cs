using System.Globalization;
using System.IO;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal static class QuickSearchActions
{
    internal sealed record Entry(Func<string> Title, string Icon, string Target, params string[] Aliases);

    private static readonly Entry[] Catalog =
    [
        new(() => Localize("Device Manager", "Aygıt Yöneticisi", "إدارة الأجهزة"), "IconMonitor",
            SystemTool("devmgmt.msc"), "device manager", "devmgmt.msc", "hardware", "drivers", "sürücüler", "التعريفات", "مدير الأجهزة"),
        new(() => UiText.Get("StartBluetooth"), "IconBluetooth",
            "ms-settings:bluetooth", "bluetooth", "bluetooth settings", "pair device", "بلوتوث"),
        new(() => UiText.Get("StartDisplay"), "IconMonitor",
            "ms-settings:display", "display", "display settings", "screen", "resolution", "ekran ayarları", "الشاشة", "الدقة"),
        new(() => UiText.Get("StartNetwork"), "IconWifi",
            "ms-settings:network-status", "network", "network settings", "internet", "ağ ayarları", "الشبكة"),
        new(() => Localize("Wi-Fi", "Wi-Fi", "واي فاي"), "IconWifi",
            "ms-settings:network-wifi", "wi-fi settings", "wifi", "wireless", "kablosuz ağ", "واي فاي"),
        new(() => WindowsSettings, "IconSettings",
            "ms-settings:", "windows settings", "settings", "ayarlar", "الإعدادات"),
        new(() => UiText.Get("StartSound"), "IconVolume",
            "ms-settings:sound", "sound", "sound settings", "audio", "volume", "microphone", "ses ayarları", "الميكروفون"),
        new(() => UiText.Get("StartUpdate"), "IconRefresh",
            "ms-settings:windowsupdate", "windows update", "updates", "güncelleme", "تحديث"),
        new(() => UiText.Get("NotificationsTitle"), "IconBell",
            "ms-settings:notifications", "notifications", "notification settings", "bildirim ayarları", "الإشعارات"),
        new(() => UiText.Get("StartTaskManager"), "IconActivity",
            SystemTool("taskmgr.exe"), "task manager", "taskmgr.exe", "processes", "işlemler", "العمليات"),
        new(() => UiText.Get("StartControlPanel"), "IconSettings",
            SystemTool("control.exe"), "control panel", "control.exe")
    ];

    internal static string Hint => Localize("Search apps, files, and settings, or calculate", "Uygulama, dosya ve ayar ara ya da hesapla",
        "ابحث عن التطبيقات والملفات والإعدادات أو احسب", "QuickSearchHint");
    internal static string TileTip => Localize(
        "Search apps, files, and Windows settings, or calculate (Alt+Shift+Space)",
        "Uygulama, dosya ve Windows ayarlarını ara ya da hesapla (Alt+Shift+Boşluk)",
        "ابحث عن التطبيقات والملفات وإعدادات ويندوز أو أجرِ عملية حسابية (Alt+Shift+Space)", "SearchTileTip");
    internal static string ResultKind => Localize("Windows action", "Windows işlemi", "إجراء في ويندوز");
    private static string WindowsSettings => Localize("Windows Settings", "Windows Ayarları", "إعدادات ويندوز");

    internal static IEnumerable<(Entry Action, string Title, int Rank)> Find(string query, CompareInfo compare)
    {
        if (query.Length < 2 || !query.Any(char.IsLetterOrDigit)) yield break;
        foreach (var action in Catalog)
        {
            var title = action.Title();
            var rank = NameRank(title, query, compare);
            foreach (var alias in action.Aliases)
            {
                var aliasRank = Math.Min(NameRank(alias, query, compare), NameRank(alias, query, CultureInfo.InvariantCulture.CompareInfo));
                if (aliasRank != int.MaxValue) rank = Math.Min(rank, aliasRank + 1);
            }
            if (rank != int.MaxValue) yield return (action, title, rank);
        }
    }

    internal static int NameRank(string name, string query, CompareInfo compare)
    {
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(name, query, options) switch
        {
            < 0 => int.MaxValue,
            0 when compare.Compare(name, query, options) == 0 => 0,
            0 => 2,
            _ => 4
        };
    }

    private static string SystemTool(string file) => Path.Combine(Environment.SystemDirectory, file);

    private static string Localize(string english, string turkish, string arabic, string? fallbackKey = null) => UiText.Current.Language switch
    {
        AppLanguage.English => english,
        AppLanguage.Turkish => turkish,
        AppLanguage.Arabic => arabic,
        _ => UiText.Translate(english) ?? (fallbackKey is null ? english : UiText.Get(fallbackKey))
    };
}
