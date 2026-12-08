using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckGenie(App app, TextWriter log)
    {
        if (!System.Windows.SystemParameters.ClientAreaAnimation)
        {
            log.WriteLine("SKIP Genie because Windows animations are disabled.");
            return;
        }
        var file = Path.Combine(Path.GetTempPath(), $"Dockhaven Genie {Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "Dockhaven test");
        var before = app.Tracker.Snapshot.Select(w => w.Handle).ToHashSet();
        nint hwnd = 0;
        try
        {
            using var launched = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true });
            for (var attempt = 0; hwnd == 0 && attempt < 40; attempt++)
            {
                await Task.Delay(175);
                hwnd = app.Tracker.Snapshot.FirstOrDefault(w => !before.Contains(w.Handle) &&
                    w.Title.Contains(Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase))?.Handle ?? 0;
            }
            if (hwnd == 0) throw new InvalidOperationException("Notepad did not open a new test window.");
            SetForegroundWindow(hwnd);
            SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x0043);
            app.Change(() => app.Prefs.Genie = true);
            await Task.Delay(700);
            if (!app.Docks.Any(d => d.GetGenieTarget(hwnd) is not null))
                throw new InvalidOperationException($"No visible Genie target for {NativeWindowTracker.ExecutablePathOf(hwnd)}.");
            var minimize = await Task.Run(() => AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "Minimize"),
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "Minimize"),
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "MinimizeButton")))));
            if (minimize is null) throw new InvalidOperationException("Notepad's Minimize button was unavailable.");
            var bounds = minimize.Current.BoundingRectangle;
            var x = (int)(bounds.Left + bounds.Width / 2);
            var y = (int)(bounds.Top + bounds.Height / 2);
            var cursor = default(Pixel);
            var hit = GetAncestor(WindowFromPoint(new(x, y)), 2);
            var hasCursor = GetCursorPos(out cursor);
            var mouse = hit == hwnd && hasCursor && SetCursorPos(x, y);
            log.WriteLine($"Notepad caption at {x},{y}, frame {Displays.Bounds(hwnd)}, hit matched={hit == hwnd} (hit {hit:X} \"{NativeWindowTracker.ExecutablePathOf(hit)}\", notepad {hwnd:X}), pointer available={hasCursor}.");
            if (mouse)
            {
                GetCursorPos(out var moved);
                if (moved != new Pixel(x, y)) mouse = false;
            }
            if (mouse)
            {
                await Task.Run(async () =>
                {
                    mouse_event(2, 0, 0, 0, 0);
                    await Task.Delay(280);
                    mouse_event(4, 0, 0, 0, 0);
                });
                SetCursorPos(cursor.X, cursor.Y);
            }
            else
            {
                app.Caption.CheckPress(hwnd, x, y);
                await Task.Delay(280);
                app.Caption.CheckRelease();
                await Task.Run(() => ((InvokePattern)minimize.GetCurrentPattern(InvokePattern.Pattern)).Invoke());
            }
            var animated = app.Genie.CaptionCheckState == "snapshot ready";
            for (var attempt = 0; attempt < 100; attempt++)
            {
                animated |= app.Genie.IsBusy || app.Genie.CaptionCheckState == "snapshot ready";
                if (animated && !app.Genie.IsBusy && NativeWindowTracker.IsMinimized(hwnd)) break;
                await Task.Delay(20);
            }
            if (!animated || app.Genie.IsBusy || !NativeWindowTracker.IsMinimized(hwnd))
                throw new InvalidOperationException($"Input={mouse}; Genie state={app.Genie.CaptionCheckState}; Notepad minimized={NativeWindowTracker.IsMinimized(hwnd)}, Genie played={animated}, animation still active={app.Genie.IsBusy}.");
            log.WriteLine($"PASS Notepad Minimize button played Genie and left the window minimized ({(mouse ? "native mouse input" : "UI Automation and caption-hook callback")}).");
            var identity = NativeWindowTracker.ExecutablePathOf(hwnd);
            if (identity is null) throw new InvalidOperationException("Could not identify the minimized test window.");
            Services.Notifications.NotificationApps.Activate(new(1, identity, "Test", "", DateTime.UtcNow, null, false, null));
            for (var attempt = 0; attempt < 25 && NativeWindowTracker.IsMinimized(hwnd); attempt++)
                await Task.Delay(40);
            if (NativeWindowTracker.IsMinimized(hwnd)) throw new InvalidOperationException("Opening a notification did not restore its minimized window.");
            log.WriteLine("PASS notification activation restored a real minimized Notepad window.");
        }
        finally
        {
            if (hwnd != 0)
            {
                SetWindowPos(hwnd, -2, 0, 0, 0, 0, 0x0013);
                NativeWindowTracker.RequestClose(hwnd);
            }
            app.Change(() => app.Prefs.Genie = false);
            File.Delete(file);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pixel(int X, int Y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Pixel point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pixel point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);
}
