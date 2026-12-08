using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal sealed class WindowPlacement(App app) : IDisposable
{
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _positions = [];
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _disconnected = [];
    private readonly HashSet<nint> _seen = [];
    private Display[] _displays = [];
    private WinEvent? _moved;
    private nint _hook;

    internal void Initialize()
    {
        _displays = Displays.Read();
        foreach (var window in app.Tracker.Snapshot) Remember(window.Handle);
        _moved = (_, _, window, _, _, _, _) => Remember(window);
        _hook = SetWinEventHook(0x000B, 0x000B, 0, _moved, 0, 0, 2);
    }

    internal void TrackWindows(IReadOnlyList<TrackedWindow> windows)
    {
        var current = windows.Select(w => w.Handle).ToHashSet();
        foreach (var handle in _seen.Except(current).ToArray())
        {
            _seen.Remove(handle);
            _positions.Remove(handle);
            _disconnected.Remove(handle);
        }
        foreach (var window in windows.Where(window => _seen.Add(window.Handle)))
        {
            if (window.ExecutablePath is { } path && app.Prefs.WindowRules.TryGetValue(path, out var rule))
            {
                var target = _displays.FirstOrDefault(d => d.Key == rule.Display);
                if (target.Handle != 0) ApplyRule(window.Handle, target, rule.Maximize);
            }
            Remember(window.Handle);
        }
    }

    private void Remember(nint window)
    {
        if (window == 0 || IsIconic(window) || IsZoomed(window) || !_seen.Contains(window)) return;
        var monitor = Displays.MonitorFromWindow(window, 2);
        var display = _displays.FirstOrDefault(d => d.Handle == monitor);
        var bounds = Displays.Bounds(window);
        if (display.Handle == 0 || bounds.IsEmpty) return;
        GetWindowThreadProcessId(window, out var pid);
        _positions[window] = (display.Key, bounds, pid);
    }

    internal void TopologyChanged()
    {
        var next = Displays.Read();
        if (next.Length == 0) return;
        var fallback = next[0];
        var ids = next.Select(d => d.Key).ToHashSet();
        foreach (var (window, placement) in _positions)
        {
            if (ids.Contains(placement.Display) || _disconnected.ContainsKey(window)) continue;
            _disconnected.Add(window, placement);
            var bounds = Displays.Bounds(window);
            if (VisibleOn(bounds, next)) continue;
            if (SameWindow(window, placement.Pid) && !IsIconic(window) && !IsZoomed(window))
                Move(window, fallback.Work, center: true);
        }
        foreach (var (window, placement) in _disconnected.ToArray())
        {
            var display = next.FirstOrDefault(d => d.Key == placement.Display);
            if (display.Handle == 0) continue;
            if (SameWindow(window, placement.Pid) && !IsIconic(window) && !IsZoomed(window))
                TryMove(window, Fit(placement.Area, display.Work, false));
            _disconnected.Remove(window);
        }
        _displays = next;
        foreach (var window in _seen) Remember(window);
    }

    private static bool VisibleOn(Int32Rect bounds, Display[] displays) => displays.Any(display =>
        Math.Min(bounds.X + bounds.Width, display.Work.X + display.Work.Width) - Math.Max(bounds.X, display.Work.X) >= 48 &&
        Math.Min(bounds.Y + bounds.Height, display.Work.Y + display.Work.Height) - Math.Max(bounds.Y, display.Work.Y) >= 32);

    internal static Int32Rect Fit(Int32Rect original, Int32Rect work, bool center)
    {
        var width = Math.Clamp(original.Width, 1, work.Width);
        var height = Math.Clamp(original.Height, 1, work.Height);
        return new(center ? work.X + (work.Width - width) / 2 : Math.Clamp(original.X, work.X, work.X + work.Width - width),
            center ? work.Y + (work.Height - height) / 2 : Math.Clamp(original.Y, work.Y, work.Y + work.Height - height), width, height);
    }

    private static bool SameWindow(nint window, uint pid) => GetWindowThreadProcessId(window, out var current) != 0 && pid == current;

    private static void Move(nint window, Int32Rect work, bool center)
    {
        if (IsIconic(window) || IsZoomed(window)) return;
        var bounds = Displays.Bounds(window);
        if (!bounds.IsEmpty) TryMove(window, Fit(bounds, work, center));
    }

    private static void ApplyRule(nint window, Display display, bool maximize)
    {
        if (IsIconic(window)) return;
        if (Displays.MonitorFromWindow(window, 2) != display.Handle)
        {
            if (IsZoomed(window)) ShowWindow(window, 9);
            Move(window, display.Work, center: true);
        }
        if (maximize) ShowWindowAsync(window, 3);
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);

    private static void TryMove(nint window, Int32Rect bounds)
    {
        try { Displays.Move(window, bounds); }
        catch (Win32Exception ex) { Trace.WriteLine(ex.Message); }
    }

    internal static bool Cycle(IEnumerable<TrackedWindow> windows, nint foreground, int delta)
    {
        var handles = windows.Select(w => w.Handle).Distinct().Order().ToArray();
        if (handles.Length < 2 || delta == 0) return false;
        var current = Array.IndexOf(handles, foreground);
        var next = current < 0 ? 0 : (current + (delta < 0 ? 1 : handles.Length - 1)) % handles.Length;
        return NativeWindowTracker.Activate(handles[next]);
    }

    internal static void RemoveRuleMenu(ContextMenu menu)
    {
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Tag, "DockhavenWindowRules")) is { } old)
            menu.Items.Remove(old);
    }

    internal void AddRuleMenu(ContextMenu menu, string executable, nint window)
    {
        RemoveRuleMenu(menu);
        var parent = new MenuItem { Tag = "DockhavenWindowRules", Header = app.T("App window placement", "موضع نافذة التطبيق") };
        menu.Items.Add(parent);
        foreach (var (display, index) in Displays.Read().Select((display, index) => (display, index)))
        {
            var choices = new MenuItem { Header = app.T($"Display {index + 1}", $"الشاشة {index + 1}") };
            parent.Items.Add(choices);
            foreach (var maximize in new[] { false, true })
            {
                var rule = new AppWindowRule(display.Key, maximize);
                var item = new MenuItem
                {
                    Header = maximize ? app.T("Open maximized", "فتح بحجم مكبّر") : app.T("Place window", "وضع النافذة"),
                    IsCheckable = true, IsChecked = app.Prefs.WindowRules.GetValueOrDefault(executable) == rule
                };
                item.Click += (_, _) =>
                {
                    app.Change(() => app.Prefs.WindowRules[executable] = rule);
                    ApplyRule(window, display, maximize);
                };
                choices.Items.Add(item);
            }
        }
        var clear = new MenuItem { Header = app.T("Use Windows placement", "استخدام موضع Windows") };
        clear.Click += (_, _) => app.Change(() => app.Prefs.WindowRules.Remove(executable));
        parent.Items.Add(clear);
    }

    public void Dispose() { if (_hook != 0) UnhookWinEvent(_hook); }
    private delegate void WinEvent(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint from, uint to, nint module, WinEvent callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
