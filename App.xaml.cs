using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App : Application
{
    private readonly Dictionary<string, DockWindow> _docks = new();
    private readonly GenieAnimator _genie = new();
    private Mutex? _instance;
    private EventWaitHandle? _recoveryExit;
    private RegisteredWaitHandle? _recoveryListener;
    private CaptionGenie? _caption;
    private WindowsStartKey? _startKey;
    private bool _queued;
    private Settings? _settings;
    private string? _smokeReport;

    internal Preferences Prefs { get; private set; } = new();
    internal NativeWindowTracker Tracker { get; private set; } = null!;
    internal WindowPlacement Placement { get; private set; } = null!;
    internal GenieAnimator Genie => _genie;
    internal CaptionGenie Caption => _caption!;
    internal string T(string english, string arabic) => Prefs.Arabic ? arabic : UiText.Translate(english) ?? english;
    internal Latency Internet { get; } = new();
    internal DockWindow[] Docks => _docks.Values.ToArray();
    internal bool Smoke => _smokeReport is not null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--check-updater", var report])
        {
            _smokeReport = report;
            _ = RunUpdaterCheck(report);
            return;
        }
        if (e.Args is ["--preview-shot", var shotPath]) // draws the settings picture of the dock to a PNG, no window
        {
            var pv = new DockPreview { Width = 700, Background = System.Windows.Media.Brushes.Black };
            pv.Show(new Models.DockSettings(), 5);
            pv.Measure(new System.Windows.Size(700, 300)); pv.Arrange(new System.Windows.Rect(0, 0, 700, 300)); pv.UpdateLayout();
            for (var n = 0; n < 3; n++)
            {
                pv.UpdateLayout(); var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(700, (int)pv.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(pv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var f = System.IO.File.Create(shotPath.Replace(".png", n + ".png"))) enc.Save(f);
                System.Threading.Thread.Sleep(600);
                pv.Show(new Models.DockSettings(), 5);
            }
            Shutdown(); return;
        }
        if (e.Args is ["--alttab-shot", var tabPath]) // renders the 3D switcher with test windows to PNGs, off screen
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                AltTabSwitcher.TestOnlyOwn = true; FlipOverlay.TestNoCover = true;
                string[] colors = ["#1E88E5", "#E53935", "#43A047", "#FB8C00", "#8E24AA", "#00897B"];
                var windows = new List<System.Windows.Window>();
                for (var i = 0; i < colors.Length; i++)
                {
                    var w = new System.Windows.Window { Title = "Test window " + (i + 1), Left = -6000 + i * 40, Top = 40 + i * 30, Width = i % 2 == 0 ? 900 : 700, Height = 560, WindowStyle = System.Windows.WindowStyle.None,
                        Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(colors[i])!, ShowInTaskbar = true,
                        Content = new System.Windows.Controls.TextBlock { Text = "Window " + (i + 1), FontSize = 72, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center } };
                    w.Show(); windows.Add(w);
                }
                await Task.Delay(800);
                foreach (var style in new[] { "carousel", "cover", "flip" })
                {
                    var entries = AltTabSwitcher.Enumerate();
                    foreach (var en in entries) en.Picture = typeof(AltTabSwitcher).GetMethod("Capture", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [en]) as System.Windows.Media.Imaging.BitmapSource;
                    System.IO.File.AppendAllText(tabPath + ".txt", style + " " + entries.Count + " pics=" + entries.Count(x => x.Picture != null) + Environment.NewLine); var overlay = new FlipOverlay(entries, style, 1, _ => { }, _ => { }) { Left = -5000, Top = 0, Width = 1280, Height = 720 };
                    overlay.Show();
                    await Task.Delay(300); overlay.MoveTo(2); await Task.Delay(1500);
                    var content = (System.Windows.FrameworkElement)overlay.Content;
                    var frame = new System.Windows.Controls.Border { Width = 1280, Height = 720, Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(20, 30, 60), System.Windows.Media.Color.FromRgb(60, 20, 70), 35) };
                    frame.Measure(new System.Windows.Size(1280, 720)); frame.Arrange(new System.Windows.Rect(0, 0, 1280, 720));
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(frame); bmp.Render(content);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var f = System.IO.File.Create(tabPath.Replace(".png", "-" + style + ".png"))) enc.Save(f);
                    overlay.Close();
                }
                Shutdown();
            });
            return;
        }
        if (e.Args is ["--island-shot", var islandPath]) // renders the top island (collapsed, then open) to PNGs, off screen
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                var island = new IslandWindow { Left = -4000, Top = 0 };
                island.Show();
                await Task.Delay(1500);
                for (var n = 0; n < 2; n++)
                {
                    if (n == 1) { typeof(IslandWindow).GetMethod("SetOpen", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(island, [true]); await Task.Delay(800); }
                    var el = (System.Windows.FrameworkElement)island.Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth + 40, (int)el.ActualHeight + 40, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var back = new System.Windows.Shapes.Rectangle { Width = el.ActualWidth + 40, Height = el.ActualHeight + 40, Fill = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Colors.SteelBlue, System.Windows.Media.Colors.Purple, 35) };
                    back.Measure(new System.Windows.Size(back.Width, back.Height)); back.Arrange(new System.Windows.Rect(0, 0, back.Width, back.Height));
                    bmp.Render(back); bmp.Render(el);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var f = System.IO.File.Create(islandPath.Replace(".png", n + ".png"))) enc.Save(f);
                }
                Shutdown();
            });
            return;
        }
        if (e.Args is ["--dump-text", var dumpPath]) { UiText.DumpEnglish(dumpPath); Shutdown(); return; } // template for translators
        _smokeReport = e.Args is ["--check", var output] ? output : null;
        if (!Smoke)
        {
            var created = false;
            for (var attempt = 0; attempt < (e.Args.Contains("--restart") ? 30 : 1); attempt++)
            {
                _instance?.Dispose();
                _instance = new Mutex(false, @"Local\Dockhaven", out created);
                if (created) break;
                Thread.Sleep(100);
            }
            if (!created)
            {
                if (e.Args.FirstOrDefault() == "--files") Files.FilesLauncher.Signal(e.Args.ElementAtOrDefault(1) ?? "");
                Shutdown(); return;
            }
            _recoveryExit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Dockhaven.Recovery.Exit");
            _recoveryListener = ThreadPool.RegisterWaitForSingleObject(_recoveryExit,
                (_, _) => Dispatcher.BeginInvoke(ExitDock), null, Timeout.Infinite, false);
            Prefs = Preferences.Read();
            TaskbarReplacementSession.RestoreAfterCrash();
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.IsTerminating) TaskbarReplacementSession.RestoreAfterCrash();
            };
            Files.FilesLauncher.Listen(Dispatcher);
        }
        else Prefs.Screen = "all";
        Tracker = new NativeWindowTracker(Dispatcher);
        Placement = new(this);
        Tracker.WindowsChanged += (_, windows) =>
        {
            Placement.TrackWindows(windows);
            foreach (var dock in _docks.Values) dock.RefreshItems();
        };
        Tracker.ForegroundWindowChanged += window =>
        {
            LastForeground = window;
            foreach (var dock in _docks.Values) dock.RefreshGlass();
        };
        try { Tracker.Start(0); }
        catch (InvalidOperationException ex) { Trace.WriteLine(ex); }

        _caption = new CaptionGenie(_genie, Dispatcher, FindGenieTarget);
        SyncDisplays();
        ApplyOptions();
        MemorySaver.Start(Dispatcher);
        UsbStorage.StartWatching(Dispatcher);
        if (!Smoke)
        {
            _reminder = new PrayerReminder(this);
            _startKey = BindStartKey();
        }
        Placement.Initialize();
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        if (Smoke) RunChecks(_smokeReport!);
        else if (e.Args.FirstOrDefault() == "--files") ShowFiles(e.Args.ElementAtOrDefault(1));
        else if (e.Args.Contains("--settings")) _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(3500); if (FeatureDock is { } dock) dock.OpenFeatureSettings(); else ShowSettings(); }); // open Settings at start
        if (!Smoke && ReleaseUpdate.IsRepository(ReleaseUpdate.Repository)) _ = CheckForUpdatesAfterStartupAsync();
    }

    private PrayerReminder? _reminder;
    private NotificationBanner? _compactNotifications;

    private void SyncCompactNotifications()
    {
        if (Smoke) return;
        var feed = Services.Notifications.NotificationFeed.Shared;
        if (_featureDock is null)
        {
            if (_compactNotifications is not null) return;
            _compactNotifications = new();
            _compactNotifications.Opened += feed.Remove;
            feed.Arrived += PresentCompactNotifications;
            NotificationCenter.Settings = () => FeaturePreferences.Current.WidgetOptions;
            NotificationCenter.Update = action => FeaturePreferences.Save(FeaturePreferences.Current with
                { Widgets = action(FeaturePreferences.Current.WidgetOptions) });
            feed.Start();
        }
        else StopCompactNotifications();
    }

    private void PresentCompactNotifications(IReadOnlyList<Services.Notifications.AppNotification> notifications)
    {
        if (FeaturePreferences.Current.WidgetOptions.NotificationBanners) _compactNotifications?.Present(notifications);
    }

    private void StopCompactNotifications()
    {
        if (_compactNotifications is null) return;
        Services.Notifications.NotificationFeed.Shared.Arrived -= PresentCompactNotifications;
        _compactNotifications.Close();
        _compactNotifications = null;
    }
    internal WindowsStartKey BindStartKey()
    {
        var preferences = FeaturePreferences;
        return new(Dispatcher, () => !_exiting && !preferences.Current.UseWindowsStart &&
            (_featureDock is not null || _docks.Count > 0), OpenKeyboardStart);
    }

    private void OpenKeyboardStart()
    {
        var monitor = Displays.MonitorFromWindow(GetForegroundWindow(), 2);
        if (Prefs.KeyboardStartDisplay != "active")
        {
            var displays = Displays.Read();
            monitor = displays.FirstOrDefault(d => d.Key == Prefs.KeyboardStartDisplay).Handle;
            if (monitor == 0) monitor = displays.FirstOrDefault(d => d.Primary).Handle;
        }
        var compact = _docks.Values.FirstOrDefault(dock => dock.Display.Handle == monitor);
        if (compact is not null) compact.OpenStart();
        else if (_featureDock is { } full) full.OpenKeyboardStart();
        else _docks.Values.FirstOrDefault()?.OpenStart();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    internal nint LastForeground { get; private set; }
    private Rect? FindGenieTarget(nint hwnd)
    {
        var monitor = Displays.MonitorFromWindow(hwnd, 2);
        return _docks.Values.OrderByDescending(d => d.Display.Handle == monitor)
            .Select(d => d.GetGenieTarget(hwnd)).FirstOrDefault(rect => rect is not null);
    }

    internal void Change(Action action)
    {
        var wasArabic = Prefs.Arabic;
        action();
        if (Prefs.Arabic != wasArabic && _featureDock is not null)
            FeaturePreferences.Save(FeaturePreferences.Current with
            {
                Language = Prefs.Arabic ? Models.AppLanguage.Arabic : Models.AppLanguage.English
            });
        SaveCompactPreferences();
        SyncDisplays();
        ApplyOptions();
    }

    private void SaveCompactPreferences()
    {
        if (Smoke) return;
        try { Prefs.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(T("Settings could not be saved. Changes apply until Dockhaven exits.", "تعذّر حفظ الإعدادات. ستبقى التغييرات حتى إغلاق Dockhaven."), "Dockhaven");
        }
    }

    private void ApplyOptions()
    {
        if (_featureDock is null)
            UiText.Current.SetLanguage(Prefs.Arabic ? Models.AppLanguage.Arabic : Models.AppLanguage.English);
        _caption?.SetEnabled(Prefs.Genie && _featureDock is null && SystemParameters.ClientAreaAnimation);
        Internet.SetEnabled(Prefs.Internet);
        foreach (var dock in _docks.Values) dock.ApplyOptions();
    }

    internal void ShowSettings()
    {
        // One settings window: the full one whenever the full dock is running.
        if (FeatureDock is { } dock) { dock.OpenFeatureSettings(); return; }
        if (_settings is null)
        {
            _settings = new(this);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        _settings.Activate();
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        Placement.TopologyChanged();
        QueueDisplays();
    });
    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(QueueDisplays);

    internal void QueueDisplays()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _queued = false;
            SyncDisplays();
            ApplyOptions();
        });
    }

    private void SyncDisplays()
    {
        var displays = Displays.Read();
        SyncFeatureDock();
        var desired = Displays.Select(displays, Prefs.Screen);
        var target = displays.FirstOrDefault(d => d.Key == Prefs.KeyboardStartDisplay);
        if (target.Handle != 0 && !desired.Contains(target)) desired = [.. desired, target];
        if (_featureDock is not null)
            desired = desired.Where(display => !display.Primary).ToArray();
        foreach (var key in _docks.Keys.Except(desired.Select(d => d.Id)).ToArray())
        {
            _docks[key].Close();
            _docks.Remove(key);
        }
        foreach (var display in desired)
        {
            if (!_docks.TryGetValue(display.Id, out var dock))
            {
                dock = new(this, display);
                _docks.Add(display.Id, dock);
                new WindowInteropHelper(dock).EnsureHandle();
                dock.Reposition();
                dock.Show();
            }
            dock.Display = display;
            dock.Reposition();
        }
        _settings?.RefreshDisplays(displays);
        SyncCompactNotifications();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _exiting = true;
        _featureDock?.RestoreWindowsTaskbar();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _startKey?.Dispose();
        _exiting = true;
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        _caption?.Dispose();
        _genie.Dispose();
        Internet.Dispose();
        UsbStorage.StopWatching();
        StopCompactNotifications();
        if (!Smoke) Services.Notifications.NotificationFeed.Shared.Dispose();
        Placement?.Dispose();
        Tracker?.Dispose();
        _recoveryListener?.Unregister(null);
        _recoveryExit?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
        if (_updateInstaller is { } installer)
        {
            if (StartUpdateInstaller(installer)) return;
            _restartRequested = true;
        }
        if (_restartRequested && Environment.ProcessPath is { } executable)
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, Arguments = "--restart" });
    }

    private async Task RunUpdaterCheck(string report)
    {
        try
        {
            using var log = File.CreateText(report);
            await Checks.CheckReleaseUpdater(log);
            Shutdown();
        }
        catch (Exception ex) { Trace.WriteLine(ex); File.AppendAllText(report, ex.ToString()); Shutdown(1); }
    }

    private async void RunChecks(string report)
    {
        // The checks start from the compact dock (one window per display); the full dock is the default for users.
        try
        {
            Change(() => { Prefs.AdvancedDock = false; Prefs.Glass = false; Prefs.Genie = false; Prefs.Internet = false; });
            await Task.Delay(600);
            FeaturePreferences.Save(FeaturePreferences.Current with
            {
                Magnify = false, MagnifyScale = 1.85, DockScale = 1.0, LiveDockGlass = false, WidgetPlacement = Models.WidgetPlacement.TopBar,
                SurfaceOpacity = 0.9, BatterySaverAuto = false, HideDesktopIcons = true, Widgets = new Models.WidgetSettings()
            });
            await Task.Delay(300);
            await Checks.Run(this, report);
            Shutdown();
        }
        catch (Exception ex) { File.AppendAllText(report, ex.ToString()); Shutdown(1); }
    }
}


