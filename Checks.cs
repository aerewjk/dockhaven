using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    internal static async Task Run(App app, string report)
    {
        using var log = new StreamWriter(report) { AutoFlush = true };
        log.WriteLine($"Windows build {Environment.OSVersion.Version}, .NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}.");
        var resourceSample = ResourceSample.Measure(TimeSpan.FromSeconds(60), CancellationToken.None);
        await CheckReleaseUpdater(log);
        CheckSecurityPolicies(log);
        await CheckUpgrades(app, log);
        CheckSelectedFeatures(log);
        CheckQuickSearchActions(log);
        CheckAltTabRules(log);
        var cases = 0;
        foreach (var screen in new[]
        {
            new Int32Rect(0, 0, 640, 440), new(-3440, -128, 3440, 1440), new(1920, -2160, 1080, 2112),
            new(0, 0, 7680, 4272), new(-320, 140, 320, 200), new(50, 150, 8, 1)
        })
        foreach (var scale in new[] { 1d, 1.25d, 1.5d, 1.75d, 2d, 3d, 5d })
        foreach (var edge in Enum.GetValues<Edge>())
        {
            foreach (var length in new[] { 66, 260, 4200 })
            {
                AssertContained(screen, Displays.Place(screen, edge, scale, length, 72));
                var anchor = Displays.Place(screen, edge, scale, length, 72);
                AssertContained(screen, StartMenuWindow.Place(screen, new Rect(anchor.X, anchor.Y, anchor.Width, anchor.Height), edge, scale));
                cases++;
            }
        }
        log.WriteLine($"PASS {cases} synthetic placements from 100% to 500%, including portrait, ultrawide, 8K, tiny and negative-coordinate work areas.");
        var bottomStart = StartMenuWindow.Place(new(0, 0, 1280, 860), new Rect(520, 800, 52, 52), Edge.Bottom, 1);
        var shortStart = StartMenuWindow.Place(new(0, 0, 640, 380), new Rect(294, 320, 52, 52), Edge.Bottom, 1);
        if (bottomStart.Width != 820 || bottomStart.Height != 720 || bottomStart.X + bottomStart.Width / 2 != 546 || bottomStart.Y + bottomStart.Height != 792 ||
            shortStart.Y != 0 || shortStart.Height != 312)
            throw new InvalidOperationException("Start did not stay centered above the bottom dock icon on standard or short displays.");
        var windowsSettings = new StartMenuWindow.Entry("Windows Settings", () => { }, Aliases: "الإعدادات");
        if (StartMenuWindow.Rank(windowsSettings, "windows settings") != 0 || StartMenuWindow.Rank(windowsSettings, "windows") != 1
            || StartMenuWindow.Rank(windowsSettings, "settings") != 2 || StartMenuWindow.Rank(windowsSettings, "الإعدادات") != 3
            || StartMenuWindow.Rank(windowsSettings, "notepad") != -1)
            throw new InvalidOperationException("Start menu search ranking or bilingual aliases failed.");
        log.WriteLine("PASS Start menu centered above the icon at 820 x 720 DIP, stayed above it on a short display, and ranked bilingual search.");
        Display[] fixture =
        [
            new(1, "main", new Int32Rect(0, 0, 2560, 1400), true),
            new(2, "left", new Int32Rect(-1080, -320, 1080, 1880), false),
            new(3, "right", new Int32Rect(2560, 124, 3440, 1400), false)
        ];
        if (!Displays.Select(fixture, "all").SequenceEqual(fixture)
            || Displays.Select(fixture, "left").Single() != fixture[1]
            || Displays.Select([fixture[0], fixture[2]], "left").Single() != fixture[0]
            || Displays.Select([fixture[2]], "all").Single() != fixture[2])
            throw new InvalidOperationException("Simulated multiple-display selection or unplug fallback failed.");
        log.WriteLine("PASS Simulated three-display selection and unplug fallback.");
        var expected = Displays.Read();
        if (expected.Length == 0) throw new InvalidOperationException("No displays were available for live testing.");
        if (Displays.Select(expected, "missing").Single() != expected[0])
            throw new InvalidOperationException("Preferred display fallback failed.");
        foreach (var edge in Enum.GetValues<Edge>())
        {
            app.Change(() => app.Prefs.Edge = edge);
            await Task.Delay(220);
            if (app.Docks.Length != expected.Length) throw new InvalidOperationException("DockWindow count did not match monitor count.");
            foreach (var dock in app.Docks)
            {
                var hwnd = Displays.Handle(dock);
                var actual = Displays.Bounds(hwnd);
                AssertContained(dock.Display.Work, actual);
                if (Displays.MonitorFromWindow(hwnd, 2) != dock.Display.Handle)
                    throw new InvalidOperationException("The dock was on the wrong monitor.");
                var dpi = Displays.MonitorDpi(dock.Display, hwnd);
                if (Displays.GetDpiForWindow(hwnd) != dpi || Math.Abs(VisualTreeHelper.GetDpi(dock).PixelsPerInchX - dpi) > 0.01)
                    throw new InvalidOperationException($"Monitor, WPF, and dock HWND DPI disagree on {dock.Display.Id}.");
                dock.OpenStart();
                var start = app.Windows.OfType<StartMenuWindow>().Single();
                var menu = Displays.Handle(start);
                AssertContained(dock.Display.Work, Displays.Bounds(menu));
                if (Displays.MonitorFromWindow(menu, 2) != dock.Display.Handle || Displays.GetDpiForWindow(menu) != dpi)
                    throw new InvalidOperationException($"Start menu was on the wrong monitor or DPI for {dock.Display.Id}.");
                start.Close();
                log.WriteLine($"PASS {edge}: {dock.Display.Id}, {Displays.GetDpiForWindow(hwnd)} DPI, work {dock.Display.Work}, dock {actual}");
            }
        }
        foreach (var display in expected)
        {
            app.Change(() => app.Prefs.Screen = display.Id);
            await Task.Delay(200);
            if (app.Docks.Length != 1 || app.Docks[0].Display.Id != display.Id)
                throw new InvalidOperationException($"Selecting {display.Id} did not leave exactly one dock on that display.");
        }
        log.WriteLine($"PASS Individually selected each of {expected.Length} live display(s).");
        app.Change(() => { app.Prefs.Screen = "all"; app.Prefs.Edge = Edge.Bottom; app.Prefs.Effects = "rain,fireworks"; });
        await Task.Delay(500);
        if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            foreach (var dock in app.Docks)
            {
                var layer = Find<EffectsLayer>(dock);
                if (layer?.Children.Count != 2 || layer.Children.OfType<System.Windows.Controls.Canvas>().Any(p => p.Children.Count == 0))
                    throw new InvalidOperationException("Rain or fireworks were active without visible particles.");
            }
            log.WriteLine("PASS Rain and fireworks rendered particles on every live dock.");
        }
        else log.WriteLine("SKIP Rain and fireworks due to Windows animation/accessibility preferences.");

        app.Change(() => { app.Prefs.Arabic = true; app.Prefs.Effects = "off"; });
        app.ShowSettings();
        await Task.Delay(250);
        var settings = app.Windows.OfType<Settings>().Single();
        if (settings.FlowDirection != FlowDirection.RightToLeft || !settings.IsVisible)
            throw new InvalidOperationException("Arabic settings did not open RTL.");
        settings.Close();
        log.WriteLine("PASS Settings opened in Arabic RTL.");
        app.Docks[0].OpenStart();
        var arabicStart = app.Windows.OfType<StartMenuWindow>().Single();
        if (arabicStart.FlowDirection != FlowDirection.RightToLeft ||
            System.Windows.Automation.AutomationProperties.GetName((DependencyObject)arabicStart.FindName("Search")) != "ابحث عن التطبيقات والإعدادات")
            throw new InvalidOperationException("Start did not open with RTL layout and Arabic search.");
        arabicStart.Close();
        log.WriteLine("PASS Start opened with RTL layout and Arabic search.");
        app.Change(() => app.Prefs.AutoHide = true);
        await Task.Delay(1100);
        foreach (var dock in app.Docks.Where(d => !d.IsMouseOver))
            if (Displays.Bounds(Displays.Handle(dock)).Height >= 40)
                throw new InvalidOperationException($"Auto-hide did not collapse: {Displays.Bounds(Displays.Handle(dock))}, activation={dock.IsActive}, focus={dock.IsKeyboardFocusWithin}.");
        log.WriteLine("PASS Auto-hide collapsed eligible docks.");
        app.Change(() => { app.Prefs.AutoHide = false; app.Prefs.Arabic = false; });
        await Task.Delay(2500);
        using var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        var elapsed = Stopwatch.StartNew();
        var refreshes = app.Tracker.RefreshCount;
        await Task.Delay(10000);
        process.Refresh();
        log.WriteLine($"Idle over {elapsed.Elapsed.TotalSeconds:F1}s: {(process.TotalProcessorTime - before).TotalSeconds / elapsed.Elapsed.TotalSeconds * 100:F2}% of one CPU core, {process.WorkingSet64 / 1048576d:F1} MiB working set, {process.PrivateMemorySize64 / 1048576d:F1} MiB private bytes.");
        log.WriteLine($"Window scans during idle sample: {app.Tracker.RefreshCount - refreshes}.");
        var latency = await Latency.Probe(CancellationToken.None);
        log.WriteLine($"Live latency probe: {latency} ms.");
        await CheckMigratedFeatures(app, log);
        await CheckWeatherAndPrayer(log);
        await CheckExtras(app, log);
        await CheckWindowsStartKey(app, log);
        await CheckAltTab(app, log);
        await CheckElevatedWindow(log);
        app.Change(() => app.Prefs.Arabic = false);
        await CheckGenie(app, log);
        var measurement = await resourceSample;
        if (measurement.Peak <= 0 || measurement.Cpu < 0 || measurement.Seconds < 60) throw new InvalidOperationException("Resource measurement failed.");
        log.WriteLine($"PASS on-demand {measurement.Seconds:F1}s sample during checks: CPU {measurement.Cpu:F2}% of one core, peak {measurement.Peak / 1048576d:F1} MiB.");
        log.WriteLine("PASS all checks.");
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }

    private static void AssertContained(Int32Rect area, Int32Rect placement)
    {
        if (placement.Width <= 0 || placement.Height <= 0 || placement.X < area.X || placement.Y < area.Y
            || placement.X + placement.Width > area.X + area.Width || placement.Y + placement.Height > area.Y + area.Height)
            throw new InvalidOperationException($"DockWindow {placement} is outside {area}.");
    }
}

