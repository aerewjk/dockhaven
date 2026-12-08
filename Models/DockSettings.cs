namespace Dockhaven.Models;

public enum DockPosition
{
    Left,
    Center,
    Right
}

public enum AppTheme { Dark, Light }
public enum AppLanguage { Turkish, English, Arabic, Spanish, French, German, Russian, Persian, Urdu, Hindi, Indonesian, Chinese, Portuguese }
public enum AutoHideMode { Disabled, Smart, Always }

/// <summary>The screen edge the dock stands on.</summary>
public enum DockEdge { Bottom, Top, Left, Right }

/// <summary>Where the widget tiles live: their own strip at the top, or inside the dock left or right of the apps.</summary>
public enum WidgetPlacement { TopBar, DockLeft, DockRight }
public enum RunningAppsPlacement { AfterPins, BeforePins, AfterTools, End }

/// <summary>A shortcut the user added to the dock: an app, a file, a folder or a web address.</summary>
public sealed record DockShortcut(string Name, string Target, string? Arguments = null);

public sealed record DockSettings(
    DockPosition Position = DockPosition.Center,
    IReadOnlyList<string>? PinOrder = null,
    AppTheme Theme = AppTheme.Dark,
    AppLanguage Language = AppLanguage.English,
    bool AnimationsEnabled = true,
    bool GenieEffectEnabled = true,
    bool HideDesktopIcons = false,
    bool TopBarPeek = true,
    bool PreviewsEnabled = true,
    bool NotificationBadgesEnabled = true,
    AutoHideMode AutoHide = AutoHideMode.Disabled,
    double SurfaceOpacity = 0.72,
    WidgetSettings? Widgets = null,
    IReadOnlyList<DockShortcut>? Shortcuts = null,
    WidgetPlacement WidgetPlacement = WidgetPlacement.DockRight,
    DockEdge Edge = DockEdge.Bottom,
    string Style = "glass",
    bool DockHud = true,
    bool ClaudeActivity = true,
    bool Magnify = true,
    double MagnifyScale = 1.7,
    bool LowMemory = false,
    bool DockGlass = true,
    double DockScale = 1.25,
    int GenieMilliseconds = 480,
    string DockEffect = "off",
    bool CurrentDesktopOnly = true,
    IReadOnlyDictionary<string, string>? CustomIcons = null,
    bool DropOnDockItems = false,
    bool LiveDockGlass = true,
    bool UseWindowsStart = false,
    bool ShowRecentStartApps = false,
    bool BatterySaver = false,
    bool BatterySaverAuto = true,
    bool ShowLyrics = true,
    bool LiveWallpaper = false,
    string LiveWallpaperPath = "",
    string PrayerSkip = "Fajr,Asr,Isha",
    bool PrayerAzan = true,
    bool Island = false,
    bool AltTabSwitcher = false,
    string AltTabStyle = "flip",
    RunningAppsPlacement RunningAppsPlacement = RunningAppsPlacement.AfterPins,
    bool AiUsageAccess = false)
{
    /// <summary>Animations as they really run: off while the battery saver is active.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Animate => AnimationsEnabled && !Dockhaven.Services.PowerSaver.Active;

    [System.Text.Json.Serialization.JsonIgnore]
    public WidgetSettings WidgetOptions => Widgets ?? WidgetSettings.Default;
}
