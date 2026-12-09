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
/// Replaces Alt+Tab with a 3D switcher (Flip 3D, Cover Flow or Carousel) of the open windows. A keyboard hook takes
/// Alt+Tab; the windows are copied once when it opens (PrintWindow) and drawn as 3D cards by <see cref="FlipOverlay"/>.
/// A quick Alt+Tab tap switches to the previous window without showing anything. Alt released picks, Esc cancels.
/// </summary>
internal sealed class AltTabSwitcher : IDisposable
{
    internal sealed record Entry(nint Handle, string Title, string Process, int Width, int Height, bool Minimized)
    {
        public volatile BitmapSource? Picture;
    }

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
    private Gesture? _keyboardGesture;
    private readonly HashSet<uint> _swallowedKeys = [];
    private Gesture? _activeGesture;
    private FlipOverlay? _overlay;
    private List<Entry> _items = [];
    private int _selected;
    private volatile int _session;
    private Task _captureTask = Task.CompletedTask;

    /// <summary>"flip", "cover" or "carousel".</summary>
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
                0x27 or 0x28 => () => Move(1),
                0x25 or 0x26 => () => Move(-1),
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
            _items = Enumerate();
            if (_items.Count < 2) { FallBack(gesture, by); return; }
            _activeGesture = gesture;
            _selected = by;
            var session = ++_session;
            // Mask the menu-bar shortcut while Alt is still held.
            if (!gesture.AltReleased) Send([Key(0xE8), Key(0xE8, KeyUp)]);
            if (_captureTask.IsCompleted) _captureTask = CaptureSessionsAsync();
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

    private async Task CaptureSessionsAsync()
    {
        // PrintWindow can block. Service the latest session when the single worker becomes free.
        while (_activeGesture is not null)
        {
            var session = _session;
            var items = _items;
            await Task.Run(() =>
            {
                foreach (var item in items)
                {
                    if (session != _session) break;
                    if (!item.Minimized) item.Picture = Capture(item);
                }
            });
            if (_session == session) return;
        }
    }

    private async Task ShowWhenReady(int session, Gesture gesture)
    {
        await Task.Delay(170); // a quick tap never shows the stack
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
        if (!NativeWindowTracker.Activate(target.Handle)) FallBack(gesture, _selected);
    }

    private void End()
    {
        if (_activeGesture is { } gesture) gesture.PassThrough = true;
        _activeGesture = null;
        _session++;
        var overlay = _overlay;
        _overlay = null;
        _items = [];
        overlay?.Close();
    }

    // ---- The windows ---------------------------------------------------------------------------

    private static readonly HashSet<string> Skipped = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    internal static List<Entry> Enumerate()
    {
        var own = Environment.ProcessId;
        var list = new List<Entry>();
        var title = new StringBuilder(256);
        var cls = new StringBuilder(128);
        N.EnumWindows((h, _) =>
        {
            if (!N.IsWindowVisible(h) || N.GetWindow(h, 4) != 0) return true; // hidden or owned (dialogs belong to their parent)
            var ex = N.GetWindowLong(h, -20);
            if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return true; // tool windows
            if (N.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return true;
            N.GetWindowThreadProcessId(h, out var pid);
            if (TestOnlyOwn ? pid != own : pid == own) return true;
            title.Clear(); cls.Clear();
            N.GetWindowText(h, title, 256);
            if (TestOnlyOwn && !title.ToString().StartsWith("Test window")) return true;
            N.GetClassName(h, cls, 128);
            if (title.Length == 0 || Skipped.Contains(cls.ToString())) return true;
            N.GetWindowRect(h, out var r);
            var minimized = N.IsIconic(h);
            if (!minimized && (r.Right - r.Left < 80 || r.Bottom - r.Top < 60)) return true;
            string name;
            try { using var process = System.Diagnostics.Process.GetProcessById((int)pid); name = process.ProcessName; }
            catch (ArgumentException) { name = ""; }
            list.Add(new Entry(h, title.ToString(), name, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top), minimized));
            return true;
        }, 0);
        return list;
    }

    private static BitmapSource? Capture(Entry entry)
    {
        try
        {
            using var bitmap = new System.Drawing.Bitmap(entry.Width, entry.Height, PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                var dc = g.GetHdc();
                try { if (!N.PrintWindow(entry.Handle, dc, 2 /* PW_RENDERFULLCONTENT */)) return null; }
                finally { g.ReleaseHdc(dc); }
            }
            var scale = 720d / Math.Max(bitmap.Width, bitmap.Height);
            using var preview = scale < 1 ? new System.Drawing.Bitmap(bitmap,
                Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale))) : null;
            var image = preview ?? bitmap;
            var bits = image.LockBits(new System.Drawing.Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                var source = BitmapSource.Create(bits.Width, bits.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, bits.Scan0, bits.Stride * bits.Height, bits.Stride);
                source.Freeze();
                return source;
            }
            finally { image.UnlockBits(bits); }
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or InvalidOperationException) { return null; }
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
}
