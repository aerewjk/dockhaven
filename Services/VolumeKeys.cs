using System.Diagnostics;
using System.Runtime.InteropServices;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Takes the volume keys (and the mute key) for the dock: Windows never sees them, so its own volume pop-up stays away,
/// the dock changes the volume by the same 2 % step and shows its own slider card instead.
/// </summary>
internal sealed class VolumeKeys : IDisposable
{
    private const int KeyboardLowLevel = 13;
    private const float Step = 0.02f;
    private readonly Hook _callback;
    private readonly nint _handle;
    private readonly AudioEndpoint _endpoint = new();
    private readonly object _gate = new();

    internal VolumeKeys(Func<bool> enabled)
    {
        _callback = (code, message, data) =>
        {
            if (code == 0 && enabled())
            {
                var key = Marshal.PtrToStructure<HookEvent>(data);
                if (key.VirtualKey is 0xAD or 0xAE or 0xAF)
                {
                    if ((uint)message is 0x100 or 0x104) Apply(key.VirtualKey);   // key down; the release is swallowed too
                    return 1;
                }
            }
            return CallNextHookEx(0, code, message, data);
        };
        _handle = SetWindowsHookExW(KeyboardLowLevel, _callback, GetModuleHandleW(null), 0);
        if (_handle == 0) Trace.TraceWarning("Volume key hook failed: {0}", Marshal.GetLastWin32Error());
    }

    // The audio service is asked off the hook (a slow hook makes typing lag), one change at a time.
    private void Apply(uint key) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (key == 0xAD) _endpoint.ToggleMute();
            else _endpoint.Step(key == 0xAF ? Step : -Step);
        }
    });

    public void Dispose()
    {
        if (_handle != 0) UnhookWindowsHookEx(_handle);
        lock (_gate) _endpoint.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HookEvent { internal uint VirtualKey, Scan, Flags, Time; internal nuint Extra; }

    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int type, Hook callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? module);
}
