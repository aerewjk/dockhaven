using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class MainWindow
{
    private nint _minimizeMouseHook;
    private CaptionMouseCallback? _captionMouseCallback;
    private nint _captionPress;

    private void UpdateCaptionMinimizeHook()
    {
        if (GenieEnabled && _source is not null)
        {
            if (_minimizeMouseHook != 0) return;
            _captionMouseCallback ??= OnCaptionMouse;
            _minimizeMouseHook = SetWindowsHookExW(14, _captionMouseCallback, GetModuleHandleW(null), 0);
            return;
        }
        StopCaptionMinimizeHook();
    }

    private void StopCaptionMinimizeHook()
    {
        if (_minimizeMouseHook == 0) return;
        UnhookWindowsHookEx(_minimizeMouseHook);
        _minimizeMouseHook = 0;
        _captionPress = 0;
        _genie.CancelCaptionMinimize();
    }

    private nint OnCaptionMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message == 0x0201) CaptionMouseDown(Marshal.PtrToStructure<CaptionPoint>(data));
        else if (code >= 0 && message == 0x0202) CaptionMouseUp();
        return CallNextHookEx(0, code, message, data);
    }

    private void CaptionMouseDown(CaptionPoint point)
    {
        var hit = WindowFromPoint(point);
        CaptionMouseDown(point, hit, GetAncestor(hit, 2));
    }

    private void CaptionMouseDown(CaptionPoint point, nint hit, nint root)
    {
        _captionPress = 0;
        if (root == 0 || root == _source?.Handle || !GetWindowRectForCaption(root, out var bounds)) return;
        var dpi = GetDpiForWindow(root);
        var edgeDistance = Math.Min(point.X - bounds.Left, bounds.Right - point.X);
        var topDistance = point.Y - bounds.Top;
        if (topDistance < 0 || topDistance >= dpi || edgeDistance > 5 * dpi) return;

        var packed = (nint)unchecked((int)((uint)(ushort)point.X | ((uint)(ushort)point.Y << 16)));
        // Client-drawn caption buttons may report HTCLIENT. The animator plays only after IsIconic confirms minimization.
        if (!IsMinimizeCaption(hit, packed) && (hit == root || !IsMinimizeCaption(root, packed))
            && (topDistance >= 64 * dpi / 96 || edgeDistance >= 190 * dpi / 96
                || (GetWindowLongPtr(root, -16).ToInt64() & 0x00020000) == 0)) return;

        _captionPress = root;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => PrepareCaptionMinimize(root));
    }

    private void CaptionMouseUp()
    {
        if (_captionPress == 0) return;
        var window = _captionPress;
        _captionPress = 0;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _genie.FinishCaptionMinimize(window));
    }

    private void PrepareCaptionMinimize(nint window)
    {
        if (_minimizeMouseHook == 0 || !GenieEnabled || _autoHideController?.IsHidden == true) return;
        var path = NativeWindowTracker.ExecutablePathOf(window);
        if (path is null) return;
        foreach (var button in GetAllDockButtons())
        {
            if (!button.IsVisible || button.DataContext is not DockApp app ||
                !string.Equals(app.ExecutablePath, path, StringComparison.OrdinalIgnoreCase)) continue;
            _genie.PrepareCaptionMinimize(window, GetGenieTarget(button));
            break;
        }
    }

    private static bool IsMinimizeCaption(nint window, nint point) =>
        SendMessageTimeoutW(window, 0x0084, 0, point, 2, 12, out var hit) != 0 && hit == 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct CaptionPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CaptionRect { public int Left, Top, Right, Bottom; }
    private delegate nint CaptionMouseCallback(int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(CaptionPoint point);
    [DllImport("user32.dll", EntryPoint = "GetWindowRect")] private static extern bool GetWindowRectForCaption(nint window, out CaptionRect rect);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern int GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll")] private static extern nint SetWindowsHookExW(int type, CaptionMouseCallback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
