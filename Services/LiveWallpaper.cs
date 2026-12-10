using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Dockhaven.Services;

/// <summary>
/// A video as the desktop wallpaper: a muted, looping video that fills the main screen and lies right above the
/// desktop window (under every other window, clicks go through it). The video plays in the browser engine that comes
/// with Windows (WebView2): Windows' own WPF video player showed black on PCs with two graphics chips. It pauses while
/// the screen is locked or while the PC runs on battery
/// (or the battery saver is on), or while a fullscreen app is in front. Main screen only. The desktop icons
/// stand under the video, so they are not shown while it plays.
/// </summary>
internal static class LiveWallpaper
{
    private const string Host = "wallpaper.dockhaven";

    private static Window? _window;
    private static WebView2? _view;
    private static DispatcherTimer? _watch;
    private static nint _handle;
    private static bool _playing, _locked, _ready, _fullScreenPaused;
    private static string? _path;

    public static bool Active => _window is not null;

    public static void SetFullScreenPaused(bool paused)
    {
        if (_fullScreenPaused == paused) return;
        _fullScreenPaused = paused;
        Update();
    }

    /// <summary>The desktop window lies below the video window (so the video is seen, and above the desktop only).</summary>
    public static bool Attached
    {
        get
        {
            var desktop = FindWindow("Progman", null);
            if (_handle == 0 || desktop == 0 || !IsWindowVisible(_handle)) return false;
            var below = GetWindow(_handle, 2);
            for (var steps = 0; below != 0 && steps < 50; steps++, below = GetWindow(below, 2))
                if (below == desktop) return true;
            return false;
        }
    }

    /// <summary>Starts, changes or stops the wallpaper to match the settings.</summary>
    public static void Apply(bool on, string? path)
    {
        if (!on || string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { Stop(); return; }
        if (_window is not null && _path == path) { Update(); return; }
        Stop();
        Start(path);
    }

    private static void Start(string path)
    {
        _path = path;
        _ready = false;
        _playing = false;
        _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
        _window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Background = Brushes.Black, Content = _view, Left = 0, Top = 0,
            Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight
        };
        _window.SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(_window).Handle;
            // Layered + transparent: mouse clicks go to the desktop under it. Tool window, never active: no taskbar button, no focus.
            var style = GetWindowLongPtr(_handle, -20).ToInt64();
            SetWindowLongPtr(_handle, -20, new nint(style | 0x80000 | 0x20 | 0x80 | 0x08000000));
            SetLayeredWindowAttributes(_handle, 0, 255, 2);
        };
        _window.Show();
        Place();
        _watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _watch.Tick += (_, _) => Update();
        _watch.Start();
        Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitch;
        _ = Load(_view, path);
    }

    private static async Task Load(WebView2 view, string path)
    {
        try
        {
            var folder = Path.Combine(App.DataDirectory, "wallpaper-browser");
            var environment = await CoreWebView2Environment.CreateAsync(null, folder);
            await view.EnsureCoreWebView2Async(environment);
            if (!ReferenceEquals(view, _view)) return; // switched off or changed while the browser started
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            // The video's folder is shown to the page under a made-up address (a page may not open files directly).
            core.SetVirtualHostNameToFolderMapping(Host, Path.GetDirectoryName(path)!, CoreWebView2HostResourceAccessKind.Allow);
            core.WebMessageReceived += (_, e) =>
            {
                if (!ReferenceEquals(view, _view)) return;
                AppLog.Write("Live wallpaper: the video could not be played (" + e.TryGetWebMessageAsString() + ")");
                Stop();
            };
            core.DOMContentLoaded += (_, _) =>
            {
                if (!ReferenceEquals(view, _view)) return;
                _ready = true;
                Update();
            };
            var source = $"https://{Host}/{Uri.EscapeDataString(Path.GetFileName(path))}";
            view.NavigateToString("<!doctype html><meta charset=\"utf-8\"><style>html,body{margin:0;height:100%;background:#000;overflow:hidden;pointer-events:none}"
                + "video{width:100%;height:100%;object-fit:cover}</style>"
                + $"<video id=\"v\" src=\"{WebUtility.HtmlEncode(source)}\" loop muted playsinline disablepictureinpicture></video>"
                + "<script>v.onerror=()=>chrome.webview.postMessage('error '+(v.error?v.error.code:''))</script>");
            AppLog.Write("Live wallpaper: started");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or IOException)
        {
            AppLog.Write("Live wallpaper: the browser engine could not start: " + ex.Message);
            if (ReferenceEquals(view, _view)) Stop();
        }
    }

    public static void Stop()
    {
        _watch?.Stop();
        _watch = null;
        Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitch;
        var window = _window;
        var view = _view;
        _window = null;
        _view = null;
        _handle = 0;
        _path = null;
        _ready = false;
        window?.Close();
        view?.Dispose();
    }

    private static void SessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        _locked = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect;
        _window?.Dispatcher.BeginInvoke(Update);
    }

    /// <summary>The video at the very bottom, the desktop window directly under it.</summary>
    private static void Place()
    {
        var scale = VisualTreeHelper.GetDpi(_window!).DpiScaleX;
        SetWindowPos(_handle, 1, 0, 0, (int)Math.Round(SystemParameters.PrimaryScreenWidth * scale), (int)Math.Round(SystemParameters.PrimaryScreenHeight * scale), 0x0010 | 0x0040); // HWND_BOTTOM, no activate, show
        if (FindWindow("Progman", null) is var desktop and not 0)
            SetWindowPos(desktop, _handle, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // size and place kept, no activate
    }

    /// <summary>Plays only while the wallpaper can be seen, and keeps the desktop window under the video.</summary>
    private static void Update()
    {
        if (_window is null) return;
        if (!Attached) Place(); // clicking the desktop or Explorer restarting can lift the desktop window above it
        if (!_ready || _view?.CoreWebView2 is null) return;
        var play = !PowerSaver.Active && !PowerSaver.OnBattery && !_locked && !_fullScreenPaused;
        if (play == _playing) return;
        _playing = play;
        AppLog.Write($"Live wallpaper: {(play ? "playing" : "paused")} (battery saver {PowerSaver.Active}, on battery {PowerSaver.OnBattery}, locked {_locked}, fullscreen {_fullScreenPaused})");
        _ = _view.CoreWebView2.ExecuteScriptAsync(play ? "v.play()" : "v.pause()");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string cls, string? title);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
