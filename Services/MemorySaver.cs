using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// Always-on low-memory mode. It changes nothing you can see (no software drawing, no cut effects or animations): the runtime is set to
/// favour a small heap (see Dockhaven.csproj), and while the PC is idle the dock compacts its heap and hands unused pages back to Windows.
/// </summary>
internal static class MemorySaver
{
    private static DispatcherTimer? _timer;

    public static void Start(Dispatcher dispatcher)
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = TimeSpan.FromSeconds(60);
            // Never while you are typing or clicking: a compacting collection takes a few milliseconds.
            if (IdleSeconds() >= 5) TrimNow();
        };
        _timer.Start();
    }

    /// <summary>Compacts the managed heap and returns unused pages to Windows. Returns the working set before and after, in bytes.</summary>
    public static (long Before, long After) TrimNow()
    {
        using var process = Process.GetCurrentProcess();
        var before = process.WorkingSet64;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        _ = K32EmptyWorkingSet(process.Handle);
        process.Refresh();
        return (before, process.WorkingSet64);
    }

    private static double IdleSeconds()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? (Environment.TickCount - (int)info.Time) / 1000.0 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size; public uint Time; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("kernel32.dll")] private static extern bool K32EmptyWorkingSet(nint process);
}
