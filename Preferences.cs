using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class Preferences
{
    internal const string AppName = "Dockhaven";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private static readonly string PathOnDisk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string Screen { get; set; } = "primary";
    public string KeyboardStartDisplay { get; set; } = "active";
    public Dictionary<string, MonitorDock> MonitorDocks { get; set; } = [];
    public Dictionary<string, AppWindowRule> WindowRules { get; set; } = [];
    public Dictionary<string, string> StartPins { get; set; } = [];
    public string ClipboardExcludedApps { get; set; } = "";
    public Edge Edge { get; set; }
    public int Size { get; set; } = 42;
    public bool Arabic { get; set; }
    public bool Glass { get; set; } = true;
    /// <summary>12-hour clock instead of 24-hour; held in TimeFormat so every clock and prayer time reads it.</summary>
    public bool Hour12 { get => TimeFormat.Use12; set => TimeFormat.Use12 = value; }
    /// <summary>Seconds on every clock that can show them.</summary>
    public bool ShowSeconds { get => false; set { } } // seconds were removed from the clocks
    /// <summary>0 = each widget's own date, 1 = 02/12/2026, 2 = 2026-12-02, 3 = long date with the year.</summary>
    public int DateStyle { get => TimeFormat.DateStyle; set => TimeFormat.DateStyle = Math.Clamp(value, 0, 3); }
    /// <summary>Days to add to the Hijri date (-2 to 2) to match the local moon sighting.</summary>
    public int HijriAdjust { get; set; }
    public bool PrayerReminder { get; set; } = true;
    public int PrayerReminderMinutes { get; set; } = 10;
    public bool PrayerSound { get; set; } = true;
    public bool Genie { get; set; } = true;
    public bool Internet { get; set; } = true;
    public bool AdvancedDock { get; set; } = true;
    public bool ReplaceTaskbar { get; set; }
    public bool RunningApps { get; set; } = true;
    public bool AutoHide { get; set; }
    public string Effects { get; set; } = "off";
    public string PrayerCity { get; set; } = "Baghdad";
    public string PrayerCountry { get; set; } = "Iraq";
    public int PrayerMethod { get; set; } = 3;
    public bool PrayerHanafi { get; set; }
    public List<Pin> Pins { get; set; } =
    [
        new("File Explorer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")),
        new("Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe"))
    ];

    /// <summary>Settings that depend on each other: replacing the Windows taskbar needs the full dock.</summary>
    internal void MakeConsistent()
    {
        if (ReplaceTaskbar) AdvancedDock = true;
    }

    internal static Preferences Read()
    {
        try
        {
            if (File.Exists(PathOnDisk) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathOnDisk), JsonOptions) is { } prefs)
            {
                prefs.Pins = prefs.Pins?.Where(p => p?.Target is { Length: > 0 } && p.Name is { Length: > 0 }).ToList() ?? [];
                prefs.Size = Math.Clamp(prefs.Size, 26, 70);
                prefs.Screen ??= "primary";
                prefs.MonitorDocks ??= [];
                prefs.StartPins ??= [];
                prefs.ClipboardExcludedApps ??= "";
                prefs.WindowRules = new(prefs.WindowRules ?? [], StringComparer.OrdinalIgnoreCase);
                if (!Enum.IsDefined(prefs.Edge)) prefs.Edge = Edge.Bottom;
                // Taskbar replacement is a feature of the full dock: when it is wanted the full dock must start (a saved
                // 'compact dock + replace taskbar' pair left the Windows taskbar on screen and no replacement at all).
                prefs.MakeConsistent();
                return prefs;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine(ex);
        }
        return new();
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
        var temporary = PathOnDisk + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, PathOnDisk, overwrite: true);
    }

    internal static bool StartsAtLogin()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovalKey);
        var disabled = approved?.GetValue(AppName) is byte[] { Length: > 0 } status && (status[0] & 1) != 0;
        return !disabled && key?.GetValue(AppName) as string == LoginCommand;
    }

    internal static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovalKey, writable: true);
            approved?.DeleteValue(AppName, throwOnMissingValue: false);
            key.SetValue(AppName, LoginCommand);
        }
        else key.DeleteValue(AppName, throwOnMissingValue: false);
    }

    private static string LoginCommand => $"\"{Environment.ProcessPath}\"";
}

internal sealed record Pin(string Name, string Target);
internal sealed record AppWindowRule(string Display, bool Maximize);
internal sealed record MonitorDock(Edge Edge, int Size, List<Pin> Pins, bool PinsOnly = false);
