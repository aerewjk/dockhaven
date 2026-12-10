using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Dockhaven;

internal enum Edge { Bottom, Top, Left, Right }
internal readonly record struct Display(nint Handle, string Id, Int32Rect Work, bool Primary, string? InterfaceId = null)
{
    internal string Key => InterfaceId ?? Id;
}

internal static class Displays
{
    internal static Display[] Read()
    {
        var displays = new List<Display>();
        EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info) && info.Work.Right > info.Work.Left && info.Work.Bottom > info.Work.Top)
                {
                var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                var id = EnumDisplayDevices(info.Device, 0, ref device, 1) ? device.Id : null;
                displays.Add(new(handle, info.Device, info.Work.Rectangle, (info.Flags & 1) != 0,
                    string.IsNullOrWhiteSpace(id) ? null : id));
            }
            return true;
        }, 0);
        return displays.OrderByDescending(display => display.Primary).ThenBy(d => d.Id).ToArray();
    }

    internal static Display[] Select(Display[] displays, string selection) => selection == "all" ? displays :
        displays.Where(d => d.Id == selection || d.Key == selection).DefaultIfEmpty(displays.FirstOrDefault()).Where(d => d.Handle != 0).ToArray();

    internal static Display FromPoint(Point point)
    {
        var pixels = ((long)(int)point.Y << 32) | (uint)(int)point.X;
        var monitor = MonitorFromPoint(pixels, 2);
        return Read().First(display => display.Handle == monitor);
    }

    internal static Int32Rect Place(Int32Rect area, Edge edge, double scale, double length, double depth)
    {
        var vertical = edge is Edge.Left or Edge.Right;
        var gap = (int)Math.Round(8 * scale);
        var width = Fit(vertical ? depth : length, area.Width);
        var height = Fit(vertical ? length : depth, area.Height);
        var x = edge switch { Edge.Left => area.X + Inset(area.Width, width), Edge.Right => area.X + area.Width - width - Inset(area.Width, width), _ => area.X + (area.Width - width) / 2 };
        var y = edge switch { Edge.Top => area.Y + Inset(area.Height, height), Edge.Bottom => area.Y + area.Height - height - Inset(area.Height, height), _ => area.Y + (area.Height - height) / 2 };
        return new(x, y, width, height);

        int Fit(double dip, int available) => Math.Clamp((int)Math.Round(dip * scale), 1, Math.Max(1, available - 2 * gap));
        int Inset(int available, int size) => Math.Min(gap, (available - size) / 2);
    }

    internal static void Move(nint handle, Int32Rect area)
    {
        if (!SetWindowPos(handle, 0, area.X, area.Y, area.Width, area.Height, 0x0014))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal static void MoveToDisplay(nint window, Display display)
    {
        if (MonitorFromWindow(window, 2) == display.Handle) return;
        Move(window, new Int32Rect(display.Work.X + display.Work.Width / 2, display.Work.Y + display.Work.Height / 2, 1, 1));
    }

    internal static Int32Rect Bounds(nint handle) => GetWindowRect(handle, out var rect) ? rect.Rectangle : Int32Rect.Empty;
    internal static Int32Rect VisibleBounds(nint handle) =>
        DwmGetWindowAttribute(handle, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var rect, Marshal.SizeOf<NativeRect>()) == 0
            ? rect.Rectangle : Bounds(handle);

    internal static bool TryGetAreas(nint monitor, out Int32Rect bounds, out Int32Rect work)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var found = monitor != 0 && GetMonitorInfo(monitor, ref info);
        bounds = found ? info.Bounds.Rectangle : Int32Rect.Empty;
        work = found ? info.Work.Rectangle : Int32Rect.Empty;
        return found;
    }

    internal static uint MonitorDpi(Display display, nint window) =>
        GetDpiForMonitor(display.Handle, 0, out var dpi, out _) == 0 ? dpi : GetDpiForWindow(window);

    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    internal static nint Handle(Window window) => new WindowInteropHelper(window).Handle;
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint handle);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint handle, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(long point, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint handle, ref MonitorInfo info);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect rect, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
        internal int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Key;
    }
    private delegate bool MonitorCallback(nint handle, nint dc, nint rect, nint data);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly Int32Rect Rectangle => new(Left, Top, Right - Left, Bottom - Top);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Bounds, Work;
        internal int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }
}
