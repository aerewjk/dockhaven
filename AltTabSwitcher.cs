using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

/// <summary>
/// Replaces Alt+Tab with a switcher for open windows. A keyboard hook takes Alt+Tab and the windows are copied
/// once when it opens (PrintWindow), then drawn by <see cref="FlipOverlay"/>.
/// A quick Alt+Tab tap switches to the previous window without showing anything. Alt released picks, Esc cancels.
/// </summary>
internal sealed class AltTabSwitcher : IDisposable
{
    internal sealed record Entry(nint Handle, string Title, string Process, int Width, int Height, bool Minimized, string? Path = null)
    {
        public volatile BitmapSource? Picture;
    }

    /// <summary>What the Alt+Tab rules need to know about one top-level window.</summary>
    internal readonly record struct WindowFacts(nint Handle, bool Visible, int ExStyle, bool Cloaked, bool Dockhaven,
        string Class, string Title, int Width, int Height, bool Minimized, nint RootOwner);

    /// <summary>The last picture of each window, shown first next time and while it is minimized (PrintWindow cannot draw it then).</summary>
    // shortcut: snapshots are kept at SnapshotSize to bound memory, so a minimized window's card is softer than a live one.
    private readonly record struct WindowIdentity(nint Handle, uint Process, uint Thread, string Title);
    private static readonly Dictionary<WindowIdentity, BitmapSource> Snapshots = new();
    private static readonly SemaphoreSlim CaptureSlots = new(4);
    private static readonly ConcurrentDictionary<WindowIdentity, TaskCompletionSource<BitmapSource?>> Capturing = new();
    private const int SnapshotSize = 1280;
    private const int SnapshotLimit = 24;

    /// <summary>Test switch: list only this program's own windows, so a screenshot never shows other programs.</summary>
    internal static bool TestOnlyOwn;

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private sealed class Gesture
    {
        internal volatile bool PassThrough;
        internal volatile bool AltReleased;
    }

    private volatile Dispatcher? _keyboard;
    private volatile bool _disposed;
    private volatile nint _allowedForeground;
    private readonly List<nint> _recentWindows = [];
    private Gesture? _keyboardGesture;
    private readonly HashSet<uint> _swallowedKeys = [];
    private Gesture? _activeGesture;
    private FlipOverlay? _overlay;
    private List<Entry> _items = [];
    private int _selected;
    private volatile int _session;
    private CancellationTokenSource? _captureCancellation;

    /// <summary>"flip", "cover", "carousel" or "grid".</summary>
    internal string Style { get; set; } = "flip";

    internal AltTabSwitcher(string style)
    {
        Style = style;
        UpdateForeground(N.GetForegroundWindow());
        // Windows can silently drop a low-level hook if its message thread stalls.
        new Thread(RunKeyboard) { IsBackground = true, Name = "Dockhaven Alt+Tab" }.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _keyboard?.BeginInvokeShutdown(DispatcherPriority.Normal);
        End();
    }

    internal void UpdateForeground(nint window)
    {
        if (window == _allowedForeground) return;
        _allowedForeground = NativeWindowTracker.IsElevated(window) ? 0 : window;
        if (window == 0) return;
        _recentWindows.Remove(window);
        _recentWindows.Insert(0, window);
        if (_recentWindows.Count > 64) _recentWindows.RemoveAt(64);
    }

    // ---- Keyboard ------------------------------------------------------------------------------

    private void RunKeyboard()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        _keyboard = dispatcher;
        if (_disposed) return;
        N.HookProc callback = HookCallback;
        var hook = N.SetWindowsHookEx(13, callback, N.GetModuleHandle(null), 0);
        if (hook == 0)
        {
            AppLog.Write($"Alt+Tab keyboard hook failed: {Marshal.GetLastWin32Error()}.");
            return;
        }
        try { Dispatcher.Run(); }
        finally
        {
            N.UnhookWindowsHookEx(hook);
            GC.KeepAlive(callback);
        }
    }

    private nint HookCallback(int code, nint wParam, nint lParam)
    {
        if (code != 0 || _disposed) return N.CallNextHookEx(0, code, wParam, lParam);
        var key = Marshal.PtrToStructure<N.KeyData>(lParam);
        if (key.Extra == InputMarker) return N.CallNextHookEx(0, code, wParam, lParam);
        if ((key.Flags & 0x80) != 0)
        {
            if (key.Vk is 0xA4 or 0xA5 && _keyboardGesture is { } gesture &&
                N.GetAsyncKeyState(key.Vk == 0xA4 ? 0xA5 : 0xA4) >= 0)
            {
                _keyboardGesture = null;
                gesture.AltReleased = true;
                if (!gesture.PassThrough) Queue(() => { if (_activeGesture == gesture) Commit(); });
            }
            if (_swallowedKeys.Remove(key.Vk)) return 1;
        }
        else if (key.Vk == 0x09 && (key.Flags & 0x20) != 0)
        {
            var gesture = _keyboardGesture ??= new Gesture
            {
                PassThrough = N.GetAsyncKeyState(0x11) < 0 || !CanInterceptForeground()
            };
            if (!gesture.PassThrough)
            {
                var direction = N.GetAsyncKeyState(0x10) < 0 ? -1 : 1;
                Queue(() => Step(gesture, direction));
                _swallowedKeys.Add(key.Vk);
                return 1;
            }
        }
        else if (_keyboardGesture is { PassThrough: false } gesture)
        {
            Action? action = key.Vk switch
            {
                0x27 => () => Move(1),
                0x25 => () => Move(-1),
                0x28 => () => Move(_overlay?.VerticalStep(1) ?? 1),
                0x26 => () => Move(_overlay?.VerticalStep(-1) ?? -1),
                0x0D or 0x20 => Commit,
                0x1B => End,
                _ => null
            };
            if (action is not null)
            {
                Queue(() => { if (_activeGesture == gesture) action(); });
                _swallowedKeys.Add(key.Vk);
                return 1;
            }
        }
        if (key.Vk != 0x09 && _swallowedKeys.Contains(key.Vk)) return 1;
        _swallowedKeys.Remove(key.Vk);
        return N.CallNextHookEx(0, code, wParam, lParam);
    }

    private bool CanInterceptForeground()
    {
        var foreground = N.GetForegroundWindow();
        if (foreground == 0) return false;
        if (foreground == _allowedForeground) return true;
        // The dock's tracker skips notifications from its own process.
        N.GetWindowThreadProcessId(foreground, out var process);
        return process == Environment.ProcessId;
    }

    private void Queue(Action action) => _ui.BeginInvoke(() => { if (!_disposed) action(); });

    // ---- Opening, moving, closing --------------------------------------------------------------

    private void Step(Gesture gesture, int by)
    {
        if (gesture.PassThrough) return;
        if (_activeGesture == gesture) { Move(by); return; }
        try
        {
            _items = Enumerate(TestOnlyOwn ? null : _recentWindows);
            if (_items.Count < 2) { FallBack(gesture, by); return; }
            _activeGesture = gesture;
            _selected = by;
            var session = ++_session;
            // Mask the menu-bar shortcut while Alt is still held.
            if (!gesture.AltReleased) Send([Key(0xE8), Key(0xE8, KeyUp)]);
            _captureCancellation = new CancellationTokenSource();
            var size = TextureSize();
            // Grid tiles can use cache-sized textures even on large or high-DPI displays.
            _ = CaptureSessionAsync(_items, Style == "grid" ? Math.Min(size, SnapshotSize) : size, _captureCancellation.Token);
            _ = ShowWhenReady(session, gesture);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Alt+Tab could not list windows: {ex}");
            FallBack(gesture, by);
        }
    }

    private void Move(int by)
    {
        _selected += by;
        _overlay?.MoveTo(_selected);
    }

    private void FallBack(Gesture gesture, int direction)
    {
        gesture.PassThrough = true;
        End();
        // Replay the shortcut so Windows can switch even if the overlay could not open.
        var keys = new List<Input>();
        var altDown = N.GetAsyncKeyState(0x12) < 0;
        var shiftDown = N.GetAsyncKeyState(0x10) < 0;
        if (!altDown) keys.Add(Key(0xA4));
        if (direction < 0 && !shiftDown) keys.Add(Key(0xA0));
        keys.Add(Key(0x09));
        keys.Add(Key(0x09, KeyUp));
        if (direction < 0 && !shiftDown) keys.Add(Key(0xA0, KeyUp));
        if (!altDown) keys.Add(Key(0xA4, KeyUp));
        if (Send([.. keys]) != keys.Count) AppLog.Write("Alt+Tab could not replay the Windows shortcut.");
    }

    private static async Task CaptureSessionAsync(List<Entry> items, int size, CancellationToken cancellation)
    {
        try
        {
            await Parallel.ForEachAsync(items, new ParallelOptions
            {
                CancellationToken = cancellation,
                MaxDegreeOfParallelism = 4
            }, async (item, token) =>
            {
                if (item.Minimized || N.IsHungAppWindow(item.Handle)) return;
                var identity = Identify(item.Handle);
                if (identity.Thread == 0) return;
                var pending = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
                var active = Capturing.GetOrAdd(identity, pending);
                if (active != pending)
                {
                    if (await active.Task.WaitAsync(token).ConfigureAwait(false) is { } existing) item.Picture = existing;
                    return;
                }
                BitmapSource? picture = null;
                try
                {
                    await CaptureSlots.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        if (!token.IsCancellationRequested && identity == Identify(item.Handle))
                            picture = Capture(item.Handle, size);
                        if (picture is not null) item.Picture = picture;
                    }
                    finally { CaptureSlots.Release(); }
                }
                finally
                {
                    Capturing.TryRemove(identity, out _);
                    pending.TrySetResult(picture);
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private async Task ShowWhenReady(int session, Gesture gesture)
    {
        await Task.Delay(120); // a quick tap never shows the overlay
        if (session != _session || gesture.AltReleased) return;
        try
        {
            _overlay = new FlipOverlay(_items, Style, _selected, index => { _selected = index; Commit(); }, Close)
            {
                Scroll = Move
            };
            _overlay.Show();
            _overlay.MoveTo(_selected);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Alt+Tab overlay failed: {ex}");
            FallBack(gesture, _selected);
        }
    }

    private void Close(Entry entry) => NativeWindowTracker.RequestClose(entry.Handle);

    private void Commit()
    {
        if (_activeGesture is not { } gesture) return;
        var count = _items.Count;
        var target = _items[((_selected % count) + count) % count];
        End();
        // Like Windows, a window with an open dialog hands the focus to that dialog.
        var popup = N.GetLastActivePopup(target.Handle);
        if (!NativeWindowTracker.Activate(popup != 0 && N.IsWindowVisible(popup) ? popup : target.Handle)) FallBack(gesture, _selected);
    }

    private void End()
    {
        if (_activeGesture is { } gesture) gesture.PassThrough = true;
        _activeGesture = null;
        _captureCancellation?.Cancel();
        _captureCancellation?.Dispose();
        _captureCancellation = null;
        _session++;
        var overlay = _overlay;
        _overlay = null;
        _items = [];
        overlay?.Close();
    }

    // ---- The windows ---------------------------------------------------------------------------

    private static readonly HashSet<string> Skipped = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    /// <summary>
    /// Windows' own Alt+Tab rules: visible, not cloaked (suspended or on another virtual desktop), not a tool or
    /// no-activate window unless it asks for a taskbar button (WS_EX_APPWINDOW), and one window per owner group: the
    /// first visible window on the root owner's last-active-popup chain. Minimized and elevated windows count.
    /// </summary>
    internal static bool Shows(WindowFacts window, Func<nint, nint> lastActivePopup, Func<nint, bool> visible)
    {
        // Empty titles are kept out on purpose: they are almost always helper windows with nothing to show.
        if (!window.Visible || window.Cloaked || window.Dockhaven || window.Title.Length == 0 || Skipped.Contains(window.Class)) return false;
        if (!window.Minimized && (window.Width <= 0 || window.Height <= 0)) return false;
        if ((window.ExStyle & 0x40000) != 0) return true; // WS_EX_APPWINDOW
        if ((window.ExStyle & 0x80) != 0 || (window.ExStyle & 0x08000000) != 0) return false; // tool or no-activate
        var walk = window.RootOwner == 0 ? window.Handle : window.RootOwner;
        for (var i = 0; i < 32 && !visible(walk); i++)
        {
            var next = lastActivePopup(walk);
            if (next == walk || next == 0) break;
            walk = next;
        }
        return walk == window.Handle;
    }

    /// <summary>The windows Alt+Tab lists in Z-order (most recently used first), with the foreground one in front.</summary>
    // shortcut: windows Dockhaven has yet to see activated use Z-order until foreground history is available.
    internal static List<WindowFacts> Order(IEnumerable<WindowFacts> zOrder, nint foreground, nint foregroundRoot,
        Func<nint, nint> lastActivePopup, Func<nint, bool> visible, IReadOnlyList<nint>? recent = null)
    {
        var list = zOrder.Where(window => Shows(window, lastActivePopup, visible)).ToList();
        if (recent is not null)
            for (var i = recent.Count - 1; i >= 0; i--)
                BringForward(list.FindIndex(window => window.Handle == recent[i]));
        var front = list.FindIndex(window => window.Handle == foreground);
        if (front < 0) front = list.FindIndex(window => window.Handle == foregroundRoot);
        BringForward(front);
        return list;

        void BringForward(int index)
        {
            if (index <= 0) return;
            var window = list[index];
            list.RemoveAt(index);
            list.Insert(0, window);
        }
    }

    internal static List<Entry> Enumerate(IReadOnlyList<nint>? recent = null)
    {
        var own = Environment.ProcessId;
        // Dockhaven's own windows with a taskbar button (Settings, Files...) are listed; the dock, bars and overlays are not.
        var listed = System.Windows.Application.Current?.Windows.OfType<Window>().Where(window => window.ShowInTaskbar)
            .Select(window => new System.Windows.Interop.WindowInteropHelper(window).Handle).ToHashSet() ?? [];
        var facts = new List<WindowFacts>();
        var title = new StringBuilder(256);
        var cls = new StringBuilder(128);
        N.EnumWindows((h, _) =>
        {
            if (!N.IsWindowVisible(h)) return true;
            N.GetWindowThreadProcessId(h, out var pid);
            title.Clear(); cls.Clear();
            N.GetWindowText(h, title, 256);
            N.GetClassName(h, cls, 128);
            // A Store app's frame can leave its title to the app's own window.
            if (title.Length == 0 && cls.ToString() == "ApplicationFrameWindow" && N.FindWindowEx(h, 0, "Windows.UI.Core.CoreWindow", null) is var core and not 0)
                N.GetWindowText(core, title, 256);
            var text = title.ToString();
            var minimized = N.IsIconic(h);
            var (width, height) = Size(h, minimized);
            facts.Add(new WindowFacts(h, true, N.GetWindowLong(h, -20), N.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0,
                TestOnlyOwn ? pid != own || !text.StartsWith("Test window") : pid == own && !listed.Contains(h),
                cls.ToString(), text, width, height, minimized, N.GetAncestor(h, 3 /* GA_ROOTOWNER */)));
            return true;
        }, 0);
        var foreground = N.GetForegroundWindow();
        var paths = new Dictionary<uint, string?>();
        return [.. Order(facts, foreground, N.GetAncestor(foreground, 3), N.GetLastActivePopup, N.IsWindowVisible, recent).Select(window =>
        {
            string? path;
            if (window.Class == "ApplicationFrameWindow")
            {
                path = NativeWindowTracker.ResolveFrameHost(window.Handle, out _);
                if (path.Length == 0) path = NativeWindowTracker.ExecutablePathOf(window.Handle); // detached (minimized) Store app
            }
            else
            {
                N.GetWindowThreadProcessId(window.Handle, out var pid);
                if (!paths.TryGetValue(pid, out path)) paths[pid] = path = NativeWindowTracker.ExecutablePathOf(window.Handle);
            }
            var (width, height) = (window.Width, window.Height);
            var snapshot = CachedPicture(window.Handle);
            if (window.Minimized && snapshot is not null) (width, height) = (snapshot.PixelWidth, snapshot.PixelHeight);
            return new Entry(window.Handle, window.Title, path is null ? "" : System.IO.Path.GetFileNameWithoutExtension(path),
                Math.Max(1, width), Math.Max(1, height), window.Minimized, path) { Picture = snapshot };
        })];
    }

    /// <summary>The visible frame size in physical pixels (the app is per-monitor DPI aware), or the restored size when minimized.</summary>
    private static (int Width, int Height) Size(nint window, bool minimized)
    {
        N.Rect r;
        if (minimized)
        {
            var placement = new N.Placement { Length = Marshal.SizeOf<N.Placement>() };
            if (!N.GetWindowPlacement(window, ref placement)) return (0, 0);
            r = placement.Normal;
        }
        else if (N.DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf<N.Rect>()) != 0)
            N.GetWindowRect(window, out r);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Texture size for the cards: the front card covers about 70% of the monitor under the mouse.</summary>
    private static int TextureSize()
    {
        N.GetCursorPos(out var cursor);
        var info = new N.MonitorInfo { Size = Marshal.SizeOf<N.MonitorInfo>() };
        if (!N.GetMonitorInfo(N.MonitorFromPoint(cursor, 2), ref info)) return 1920;
        var longest = Math.Max(info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top);
        return Math.Clamp((int)(longest * 0.75), 640, 4096);
    }

    /// <summary>
    /// Copies a window at its real pixel size. PW_RENDERFULLCONTENT draws Chromium, Electron, UWP and other
    /// DirectComposition windows; when that gives nothing the classic copy is tried. Null when both are blank.
    /// </summary>
    internal static BitmapSource? Capture(nint handle, int size)
    {
        try
        {
            var identity = Identify(handle);
            if (identity.Thread == 0) return null;
            if (!N.GetWindowRect(handle, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) return null;
            var whole = new System.Drawing.Rectangle(0, 0, r.Right - r.Left, r.Bottom - r.Top);
            var frame = whole; // without the invisible resize borders
            if (N.DwmGetWindowAttribute(handle, 9, out N.Rect f, Marshal.SizeOf<N.Rect>()) == 0)
                frame.Intersect(new System.Drawing.Rectangle(f.Left - r.Left, f.Top - r.Top, f.Right - f.Left, f.Bottom - f.Top));
            if (frame.Width <= 0 || frame.Height <= 0) frame = whole;
            using var bitmap = new System.Drawing.Bitmap(whole.Width, whole.Height, PixelFormat.Format32bppRgb);
            if (!Print(bitmap, handle, 2 /* PW_RENDERFULLCONTENT */, frame) && !Print(bitmap, handle, 0, frame)) return null;
            using var sized = Resize(bitmap, frame, size);
            var picture = ToSource(sized);
            var snapshot = picture;
            if (Math.Max(sized.Width, sized.Height) > SnapshotSize)
            {
                using var small = Resize(sized, new System.Drawing.Rectangle(0, 0, sized.Width, sized.Height), SnapshotSize);
                snapshot = ToSource(small);
            }
            if (identity != Identify(handle)) return null;
            lock (Snapshots)
            {
                Snapshots.Remove(identity);
                if (Snapshots.Count == SnapshotLimit) Snapshots.Remove(Snapshots.Keys.First());
                Snapshots.Add(identity, snapshot);
            }
            return picture;
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or InvalidOperationException) { return null; }
    }

    private static WindowIdentity Identify(nint handle)
    {
        var thread = N.GetWindowThreadProcessId(handle, out var process);
        var title = new StringBuilder(256);
        N.GetWindowText(handle, title, title.Capacity);
        return new WindowIdentity(handle, process, thread, title.ToString());
    }

    private static BitmapSource? CachedPicture(nint handle)
    {
        var identity = Identify(handle);
        lock (Snapshots) return Snapshots.GetValueOrDefault(identity);
    }

    private static bool Print(System.Drawing.Bitmap bitmap, nint handle, uint flags, System.Drawing.Rectangle frame)
    {
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.Clear(System.Drawing.Color.Black);
            var dc = g.GetHdc();
            try { if (!N.PrintWindow(handle, dc, flags)) return false; }
            finally { g.ReleaseHdc(dc); }
        }
        // Some windows report success but leave the copy black: look at a 16x16 grid of pixels.
        var bits = bitmap.LockBits(frame, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
                if ((Marshal.ReadInt32(bits.Scan0, (bits.Height - 1) * y / 15 * bits.Stride + (bits.Width - 1) * x / 15 * 4) & 0xF8F8F8) != 0)
                    return true;
            return false;
        }
        finally { bitmap.UnlockBits(bits); }
    }

    /// <summary>One high-quality resample to at most <paramref name="size"/> pixels on the long side; never enlarges.</summary>
    private static System.Drawing.Bitmap Resize(System.Drawing.Bitmap source, System.Drawing.Rectangle from, int size)
    {
        var scale = Math.Min(1, (double)size / Math.Max(from.Width, from.Height));
        var result = new System.Drawing.Bitmap(Math.Max(1, (int)Math.Round(from.Width * scale)), Math.Max(1, (int)Math.Round(from.Height * scale)), PixelFormat.Format32bppRgb);
        using var g = System.Drawing.Graphics.FromImage(result);
        g.InterpolationMode = scale < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceCopy;
        using var edges = new ImageAttributes();
        edges.SetWrapMode(WrapMode.TileFlipXY); // no dark seam along the borders
        g.DrawImage(source, new System.Drawing.Rectangle(0, 0, result.Width, result.Height), from.X, from.Y, from.Width, from.Height, System.Drawing.GraphicsUnit.Pixel, edges);
        return result;
    }

    private static BitmapSource ToSource(System.Drawing.Bitmap image)
    {
        var bits = image.LockBits(new System.Drawing.Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var source = BitmapSource.Create(bits.Width, bits.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, bits.Scan0, bits.Stride * bits.Height, bits.Stride);
            source.Freeze();
            return source;
        }
        finally { image.UnlockBits(bits); }
    }
}

internal static class N
{
    internal delegate nint HookProc(int code, nint wParam, nint lParam);
    internal delegate bool EnumProc(nint hwnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)] internal struct KeyData { public uint Vk, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct Placement { public int Length, Flags, ShowCmd; public Point Min, Max; public Rect Normal; }

    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] internal static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool GetWindowPlacement(nint hwnd, ref Placement placement);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);
}
