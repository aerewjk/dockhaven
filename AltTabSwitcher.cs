using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;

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
    private readonly N.HookProc _proc;
    private nint _hook;
    private FlipOverlay? _overlay;
    private List<Entry> _items = [];
    private int _selected;
    private bool _active;
    private volatile int _session;
    private bool _altTabQueued;
    private Task _captureTask = Task.CompletedTask;

    /// <summary>"flip", "cover" or "carousel".</summary>
    internal string Style { get; set; } = "flip";

    internal AltTabSwitcher()
    {
        _proc = HookCallback;
        _hook = N.SetWindowsHookEx(13, _proc, N.GetModuleHandle(null), 0);
    }

    public void Dispose()
    {
        if (_hook != 0) { N.UnhookWindowsHookEx(_hook); _hook = 0; }
        End();
    }

    // ---- Keyboard ------------------------------------------------------------------------------

    private nint HookCallback(int code, nint wParam, nint lParam)
    {
        if (code < 0) return N.CallNextHookEx(_hook, code, wParam, lParam);
        var key = Marshal.PtrToStructure<N.KeyData>(lParam);
        if ((key.Flags & 0x10) != 0 && !TestInject) return N.CallNextHookEx(_hook, code, wParam, lParam); // injected keys are not ours
        var down = wParam is 0x100 or 0x104;
        var up = wParam is 0x101 or 0x105;
        var alt = (key.Flags & 0x20) != 0;
        if (down && key.Vk == 0x09 && alt && (N.GetAsyncKeyState(0x11) & 0x8000) == 0) // Alt+Tab (not Ctrl+Alt+Tab)
        {
            if (!_active && !_altTabQueued && NativeWindowTracker.IsElevated(N.GetForegroundWindow()))
                return N.CallNextHookEx(_hook, code, wParam, lParam);
            var back = (N.GetAsyncKeyState(0x10) & 0x8000) != 0;
            _altTabQueued = true;
            _ui.BeginInvoke(() => { _altTabQueued = false; if (_hook != 0) Step(back ? -1 : 1); });
            return 1;
        }
        if (!_active && !_altTabQueued) return N.CallNextHookEx(_hook, code, wParam, lParam);
        if (up && key.Vk is 0xA4 or 0xA5) { _ui.BeginInvoke(() => Commit()); return N.CallNextHookEx(_hook, code, wParam, lParam); }
        if (down)
        {
            switch (key.Vk)
            {
                case 0x27 or 0x28: _ui.BeginInvoke(() => Step(1)); return 1;
                case 0x25 or 0x26: _ui.BeginInvoke(() => Step(-1)); return 1;
                case 0x0D or 0x20: _ui.BeginInvoke(() => Commit()); return 1;
                case 0x1B: _ui.BeginInvoke(Cancel); return 1;
            }
        }
        return N.CallNextHookEx(_hook, code, wParam, lParam);
    }

    internal static bool TestInject;

    // ---- Opening, moving, closing --------------------------------------------------------------

    internal void Step(int by)
    {
        if (!_active) { if (!Begin()) return; by = by > 0 ? 1 : -1; _selected = by > 0 ? 1 : _items.Count - 1; }
        else _selected += by;
        _overlay?.MoveTo(_selected);
    }

    private bool Begin()
    {
        _items = Enumerate();
        if (_items.Count < 2) return false;
        _active = true;
        var session = ++_session;
        // Stops a lone Alt press from opening the focused program's menu bar once Alt is released.
        N.keybd_event(0xE8, 0, 0, 0);
        N.keybd_event(0xE8, 0, 2, 0);
        if (_captureTask.IsCompleted) _captureTask = CaptureSessionsAsync();
        _ = ShowWhenReady(session);
        return true;
    }

    private async Task CaptureSessionsAsync()
    {
        // PrintWindow can block. Service the latest session when the single worker becomes free.
        while (_active)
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

    private async Task ShowWhenReady(int session)
    {
        await Task.Delay(170); // a quick tap never shows the stack
        if (!_active || session != _session) return;
        _overlay = new FlipOverlay(_items, Style, _selected, index => { _selected = index; Commit(); }, Close)
        {
            Scroll = Step
        };
        _overlay.Show();
        _overlay.MoveTo(_selected);
    }

    private void Close(Entry entry) => NativeWindowTracker.RequestClose(entry.Handle);

    private void Commit()
    {
        if (!_active) return;
        var count = _items.Count;
        var target = _items[((_selected % count) + count) % count];
        End();
        NativeWindowTracker.Activate(target.Handle);
    }

    internal void Cancel() => End();

    private void End()
    {
        _active = false;
        _session++;
        _overlay?.Close();
        _overlay = null;
        _items = [];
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

    [DllImport("user32.dll")] internal static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] internal static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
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
