using System.Globalization;
using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    private static void CheckQuickSearchActions(TextWriter log)
    {
        var original = UiText.Current.Language;
        try
        {
            UiText.Current.SetLanguage(AppLanguage.English);
            Expect("device manager", Path.Combine(Environment.SystemDirectory, "devmgmt.msc"));
            Expect("devmgmt.msc", Path.Combine(Environment.SystemDirectory, "devmgmt.msc"));
            Expect("bluetooth", "ms-settings:bluetooth");
            Expect("display set", "ms-settings:display");
            Expect("network", "ms-settings:network-status");
            Expect("wifi", "ms-settings:network-wifi");
            Expect("settings", "ms-settings:");
            Expect("task manager", Path.Combine(Environment.SystemDirectory, "taskmgr.exe"));
            var compare = CultureInfo.InvariantCulture.CompareInfo;
            if (QuickSearchActions.Find("ms-settings:unlisted", compare).Any()
                || QuickSearchActions.Find("devmgmt.msc & cmd.exe", compare).Any())
                throw new InvalidOperationException("Quick Search resolved a query outside its Windows action catalog.");

            UiText.Current.SetLanguage(AppLanguage.Arabic);
            Expect("إدارة الأجهزة", Path.Combine(Environment.SystemDirectory, "devmgmt.msc"));
            Expect("bluetooth", "ms-settings:bluetooth");
            UiText.Current.SetLanguage(AppLanguage.Turkish);
            Expect("AYGIT YÖNETİCİSİ", Path.Combine(Environment.SystemDirectory, "devmgmt.msc"));
            Expect("DISPLAY", "ms-settings:display");
            log.WriteLine("PASS Quick Search ranked fixed Windows targets and matched English, Arabic, and Turkish queries.");
        }
        finally { UiText.Current.SetLanguage(original); }

        static void Expect(string query, string target)
        {
            var compare = CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo;
            var match = QuickSearchActions.Find(query, compare).OrderBy(m => m.Rank).ThenBy(m => m.Title.Length).FirstOrDefault();
            if (match.Action?.Target != target)
                throw new InvalidOperationException($"Quick Search did not rank {target} first for '{query}'.");
        }
    }
}
