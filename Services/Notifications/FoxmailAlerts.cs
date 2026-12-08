using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Dockhaven.Services.Notifications;

/// <summary>Foxmail 7.2 displays its own new-mail window instead of a Windows toast.</summary>
internal sealed class FoxmailAlerts : IDisposable
{
    internal static FoxmailAlerts Shared { get; } = new();
    private readonly WinEventProc _callback;
    private nint _hook;
    private long _lastAlert = -1000;

    private FoxmailAlerts() => _callback = OnWindowShown;

    internal event Action<string>? Arrived;

    internal void Start()
    {
        const uint objectShow = 0x8002, skipOwnProcess = 2;
        if (_hook == 0)
            _hook = SetWinEventHook(objectShow, objectShow, 0, _callback, 0, 0, skipOwnProcess);
    }

    public void Dispose()
    {
        if (_hook == 0) return;
        UnhookWinEvent(_hook);
        _hook = 0;
    }

    private void OnWindowShown(nint hook, uint change, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (window == 0 || objectId != 0 || childId != 0) return;
        var name = new StringBuilder(64);
        if (GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "TNewMailNotifier.UnicodeClass") return;
        GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (!string.Equals(process.ProcessName, "Foxmail", StringComparison.OrdinalIgnoreCase)
                || process.MainModule?.FileName is not { } path) return;
            var now = Environment.TickCount64;
            if (now - _lastAlert < 500) return;
            _lastAlert = now;
            System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_hook != 0) Arrived?.Invoke(path);
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The popup can disappear while the app is being closed.
        }
    }

    private delegate void WinEventProc(nint hook, uint change, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
