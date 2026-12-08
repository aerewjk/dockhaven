using System.Diagnostics;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>Task Manager runs with more rights than Dockhaven; a dock click must still minimize it and bring it back.</summary>
    private static async Task CheckElevatedWindow(TextWriter log)
    {
        Process? process = null;
        nint hwnd = 0;
        try
        {
            process = Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
            for (var attempt = 0; hwnd == 0 && attempt < 60; attempt++)
            {
                await Task.Delay(200);
                hwnd = Process.GetProcessesByName("Taskmgr").Select(p => p.MainWindowHandle).FirstOrDefault(h => h != 0);
            }
            if (hwnd == 0) { log.WriteLine("SKIP Task Manager did not open a window."); return; }
            if (!NativeWindowTracker.IsElevated(hwnd)) { log.WriteLine("SKIP Task Manager is not elevated here, so the elevated-window path was not needed."); return; }
            var path = NativeWindowTracker.ExecutablePathOf(hwnd) ?? "taskmgr.exe";
            NativeWindowTracker.Activate(hwnd);
            await Task.Delay(500);
            NativeWindowTracker.ToggleActivation(hwnd, path, hwnd);
            for (var attempt = 0; attempt < 20 && !NativeWindowTracker.IsMinimized(hwnd); attempt++) await Task.Delay(100);
            if (!NativeWindowTracker.IsMinimized(hwnd)) throw new InvalidOperationException("A dock click did not minimize the elevated Task Manager.");
            NativeWindowTracker.ToggleActivation(hwnd, path, 0);
            for (var attempt = 0; attempt < 20 && NativeWindowTracker.IsMinimized(hwnd); attempt++) await Task.Delay(100);
            if (NativeWindowTracker.IsMinimized(hwnd)) throw new InvalidOperationException("A dock click did not bring the elevated Task Manager back.");
            log.WriteLine("PASS Dock clicks minimized and restored the elevated Task Manager.");
        }
        finally
        {
            // Closing goes through a system command: Windows blocks WM_CLOSE sent into an elevated window.
            if (hwnd != 0) NativeWindowTracker.RequestClose(hwnd);
            process?.Dispose();
        }
    }
}
