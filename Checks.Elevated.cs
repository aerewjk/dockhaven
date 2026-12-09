using System.Diagnostics;
using System.IO;
using System.Windows;
using Dockhaven.Services;
using static Dockhaven.Services.WindowsStartKey;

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

            NativeWindowTracker.ToggleActivation(hwnd, path, hwnd);
            for (var attempt = 0; attempt < 20 && !NativeWindowTracker.IsMinimized(hwnd); attempt++) await Task.Delay(100);
            if (!NativeWindowTracker.IsMinimized(hwnd)) throw new InvalidOperationException("Task Manager did not minimize for the Alt+Tab check.");
            var fixture = new Window { Title = "Alt+Tab foreground", Width = 360, Height = 230 };
            fixture.Show();
            try
            {
                for (var attempt = 0; attempt < 20 && !fixture.IsActive; attempt++)
                {
                    fixture.Activate();
                    await Task.Delay(100);
                }
                if (!fixture.IsActive) throw new InvalidOperationException("The elevated Alt+Tab test could not focus its normal window.");
                using var switcher = new AltTabSwitcher("flip");
                await Task.Delay(180);
                var order = AltTabSwitcher.Enumerate();
                var index = order.FindIndex(entry => entry.Handle == hwnd && entry.Minimized);
                if (order.Count < 2 || index < 0)
                {
                    log.WriteLine("SKIP Elevated Alt+Tab needs Task Manager and another external task-switcher window.");
                    return;
                }
                var keys = new List<Input> { Key(0xA4, test: true) };
                for (var step = 0; step < (index == 0 ? order.Count : index); step++) keys.Add(Key(0x09, test: true));
                keys.Add(Key(0x09, KeyUp, test: true));
                keys.Add(Key(0xA4, KeyUp, test: true));
                if (Send([.. keys]) != keys.Count) throw new InvalidOperationException("Could not send Alt+Tab for the elevated window.");
                for (var attempt = 0; attempt < 30 && (N.GetForegroundWindow() != hwnd || N.IsIconic(hwnd)); attempt++) await Task.Delay(100);
                if (N.GetForegroundWindow() != hwnd || N.IsIconic(hwnd))
                    throw new InvalidOperationException("Alt+Tab did not restore and activate the minimized elevated Task Manager.");
                log.WriteLine("PASS SendInput Alt+Tab restored and activated the minimized elevated Task Manager from a normal window.");
            }
            finally { fixture.Close(); }
        }
        finally
        {
            // Closing goes through a system command: Windows blocks WM_CLOSE sent into an elevated window.
            if (hwnd != 0) NativeWindowTracker.RequestClose(hwnd);
            process?.Dispose();
        }
    }
}
