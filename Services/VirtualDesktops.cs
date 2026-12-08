using System.Runtime.InteropServices;
using System.IO;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>Windows virtual desktops ("Spaces"): which one is current and whether a window is on it.</summary>
public static class VirtualDesktops
{
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(nint topLevelWindow, out Guid desktopId);
        [PreserveSig] int MoveWindowToDesktop(nint topLevelWindow, ref Guid desktopId);
    }

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManager;

    private static IVirtualDesktopManager? _manager;
    private static bool _failed;

    private static IVirtualDesktopManager? Manager
    {
        get
        {
            if (_manager is not null || _failed) return _manager;
            try
            {
                _manager = (IVirtualDesktopManager)new VirtualDesktopManager();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                _failed = true;
            }
            return _manager;
        }
    }

    /// <summary>True when the window is on the current desktop (also when it cannot be told).</summary>
    public static bool IsOnCurrent(nint window) => TryIsOnCurrent(window) != false;

    internal static bool? TryIsOnCurrent(nint window)
    {
        try
        {
            return Manager is { } manager && manager.IsWindowOnCurrentVirtualDesktop(window, out var on) == 0 ? on : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>The current desktop's number (from 1) and how many there are, or null when Windows does not say.</summary>
    public static (int Current, int Count)? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
            if (key?.GetValue("VirtualDesktopIDs") is not byte[] ids || ids.Length < 16 || ids.Length % 16 != 0) return null;
            var count = ids.Length / 16;
            var current = count == 1 ? 0 : -1;
            var id = key.GetValue("CurrentVirtualDesktop") as byte[];
            var foreground = GetForegroundWindow();
            if (foreground != 0 && Manager is { } manager && manager.GetWindowDesktopId(foreground, out var actual) == 0 && actual != Guid.Empty)
                id = actual.ToByteArray();
            if (id is { Length: 16 })
            {
                for (var i = 0; i < count; i++)
                {
                    if (ids.AsSpan(i * 16, 16).SequenceEqual(id)) { current = i; break; }
                }
            }
            return current < 0 ? null : (current + 1, count);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or COMException)
        {
            return null;
        }
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

#if DEBUG
    internal static bool MoveProbeToAnotherDesktop(nint window)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        if (key?.GetValue("VirtualDesktopIDs") is not byte[] ids || ids.Length < 32 || ids.Length % 16 != 0
            || Manager is not { } manager || manager.GetWindowDesktopId(window, out var current) != 0) return false;
        for (var offset = 0; offset < ids.Length; offset += 16)
        {
            var target = new Guid(ids.AsSpan(offset, 16));
            if (target != current && manager.MoveWindowToDesktop(window, ref target) == 0) return true;
        }
        return false;
    }
#endif
}
