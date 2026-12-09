using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

internal sealed class WindowsStartKey : IDisposable
{
    internal const ushort Left = 0x5B, Right = 0x5C;
    internal const uint Extended = 1, KeyUp = 2;
    private const ushort MenuMask = 0xE8;
    internal const uint InputMarker = 0x5149444B;
    private readonly Hook _callback;
    private readonly nint _handle;
    private ushort _candidate;

    internal WindowsStartKey(Dispatcher dispatcher, Func<bool> enabled, Action open)
    {
        _callback = OnKey;
        _handle = SetWindowsHookExW(13, _callback, GetModuleHandleW(null), 0);
        if (_handle == 0) Trace.TraceWarning("Windows Start key hook failed: {0}", Marshal.GetLastWin32Error());

        nint OnKey(int code, nint message, nint data)
        {
            if (code == 0)
            {
                var key = Marshal.PtrToStructure<HookEvent>(data);
                if (key.Extra != InputMarker && IsTap((ushort)key.VirtualKey, (key.Flags & 0x80) != 0) && enabled())
                {
                    // Mask the shell's Win tap, then deliver the release so Win never stays held.
                    if (Send([Key(MenuMask), Key(MenuMask, KeyUp), Key((ushort)key.VirtualKey, Extended | KeyUp, key.Scan)]) == 3)
                    {
                        dispatcher.BeginInvoke(open);
                        return 1;
                    }
                }
            }
            return CallNextHookEx(0, code, message, data);
        }
    }

    private bool IsTap(ushort key, bool up)
    {
        if (up)
        {
            if (key is not (Left or Right)) return false;
            var tap = _candidate == key;
            _candidate = 0;
            return tap;
        }

        if (_candidate == key) return false;
        _candidate = key is Left or Right &&
            !IsDown(key) && !IsDown(key == Left ? Right : Left) &&
            !IsDown(0x10) && !IsDown(0x11) && !IsDown(0x12) ? key : (ushort)0;
        return false;
    }

    private static bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    public void Dispose()
    {
        if (_handle != 0) UnhookWindowsHookEx(_handle);
    }

    internal static Input Key(ushort key, uint flags = 0, uint scan = 0, bool test = false) =>
        new() { Type = 1, Data = new() { Keyboard = new() { VirtualKey = key, Scan = (ushort)scan, Flags = flags, Extra = test ? 0u : InputMarker } } };

    internal static uint Send(Input[] input) => SendInput((uint)input.Length, input, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)]
    private struct HookEvent { internal uint VirtualKey, Scan, Flags, Time; internal nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { internal uint Type; internal InputData Data; }
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] internal KeyboardInput Keyboard;
        [FieldOffset(0)] internal MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput { internal ushort VirtualKey, Scan; internal uint Flags, Time; internal nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal nuint Extra; }

    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int type, Hook callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? module);
}
