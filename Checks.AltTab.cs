using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>The Alt+Tab window rules on made-up windows: no real window or input is touched.</summary>
    private static void CheckAltTabRules(TextWriter log)
    {
        static AltTabSwitcher.WindowFacts W(nint handle, int ex = 0, bool visible = true, bool cloaked = false, bool dockhaven = false,
            string cls = "App", string title = "Window", int width = 800, bool minimized = false, nint owner = 0) =>
            new(handle, visible, ex, cloaked, dockhaven, cls, title, width, 600, minimized, owner);
        AltTabSwitcher.WindowFacts[] zOrder =
        [
            W(4, ex: 0x40080), // tool window that asks for a taskbar button: shown
            W(2, visible: false), W(3, ex: 0x80), W(1), W(5, ex: 0x08000000), W(6, cloaked: true), W(7, dockhaven: true),
            W(8, cls: "Progman"), W(9, title: ""),
            W(10, width: 0, minimized: true), // minimized: shown even though its rectangle is empty
            W(11, owner: 1), // dialog of window 1: window 1 stands for it
            W(12, ex: 0x40000, owner: 1), // owned but WS_EX_APPWINDOW: shown
            W(13, owner: 50), W(14, owner: 50), // popups of a hidden owner: only the last active one
            W(15, width: 0), // zero-size and not minimized
            W(62, owner: 60) // hidden owner 60 -> hidden popup 61 -> visible 62: the walk follows the chain
        ];
        var popups = new Dictionary<nint, nint> { [50] = 13, [60] = 61, [61] = 62 };
        nint LastActive(nint handle) => popups.GetValueOrDefault(handle, handle);
        bool Visible(nint handle) => zOrder.Any(window => window.Handle == handle && window.Visible);
        var shown = AltTabSwitcher.Order(zOrder, 11, 1, LastActive, Visible).Select(window => (int)window.Handle).ToArray();
        if (!shown.SequenceEqual([1, 4, 10, 12, 13, 62]))
            throw new InvalidOperationException($"Alt+Tab rules listed [{string.Join(", ", shown)}] instead of [1, 4, 10, 12, 13, 62].");
        var recent = AltTabSwitcher.Order(zOrder, 11, 1, LastActive, Visible, [1, 12, 50]);
        if (recent[0].Handle != 1 || recent[1].Handle != 12)
            throw new InvalidOperationException("Alt+Tab Z-order overrode the previous active window.");
        var many = Enumerable.Range(1, 40).Select(index => W(index)).ToArray();
        if (AltTabSwitcher.Order(many, 0, 0, LastActive, _ => true).Count != many.Length)
            throw new InvalidOperationException("Alt+Tab dropped windows when 40 were open.");
        log.WriteLine("PASS Alt+Tab rules: tool, no-activate, cloaked, own, owned, hidden-owner and minimized windows, foreground first, 40 windows kept.");
        CheckAltTabGrid(log);
    }

    private static void CheckAltTabGrid(TextWriter log)
    {
        var entries = Enumerable.Range(0, 67).Select(i => new AltTabSwitcher.Entry(i + 1, $"Test window {i}", "", 800, 600, false)).ToArray();
        foreach (var size in new[] { new Size(360, 250), new Size(900, 480), new Size(1920, 1040) })
        {
            var selected = 0;
            var picked = -1;
            AltTabGrid? grid = null;
            grid = new AltTabGrid(entries, selected, index => picked = index, _ => { }, by => grid!.MoveTo(selected += by));
            grid.Measure(size);
            grid.Arrange(new Rect(size));
            grid.UpdateLayout();
            var buttons = grid.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
            var cards = grid.Children.OfType<Grid>().Single().Children.OfType<UniformGrid>().Single();
            if (buttons[0].IsEnabled || grid.VerticalStep(1) != cards.Columns || cards.Columns * cards.Rows >= entries.Length)
                throw new InvalidOperationException($"Alt+Tab grid did not form navigable pages at {size}.");

            var visited = new List<string>();
            do
            {
                var page = cards.Children.OfType<Border>().Select(card => (Button)card.Child).ToArray();
                if (page.Length == 0) throw new InvalidOperationException("Alt+Tab grid page was empty.");
                visited.AddRange(page.Select(AutomationProperties.GetName));
                page[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (picked != visited.Count - page.Length) throw new InvalidOperationException("Alt+Tab grid tile activated the wrong index.");
                if (!buttons[1].IsEnabled) break;
                buttons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            } while (visited.Count < entries.Length);
            if (!visited.SequenceEqual(entries.Select(entry => entry.Title)))
                throw new InvalidOperationException($"Alt+Tab grid did not show every window exactly once at {size}.");

            grid.MoveTo(entries.Length - 1 - cards.Columns);
            if (grid.VerticalStep(1) != cards.Columns)
                throw new InvalidOperationException("Alt+Tab grid row navigation did not reach the final tile.");
            grid.MoveTo(-1);
            if (AutomationProperties.GetName((Button)((Border)cards.Children[^1]).Child) != entries[^1].Title)
                throw new InvalidOperationException("Alt+Shift+Tab did not find the last grid window.");
            entries[^1].Picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            grid.RefreshPreviews();
            if (grid.PreviewCount != 1) throw new InvalidOperationException("The Alt+Tab grid did not show an arriving preview.");
            entries[^1].Picture = null;
            selected = entries.Length - 1;
            buttons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (!buttons[1].IsEnabled) throw new InvalidOperationException("Alt+Tab grid did not return to the previous page.");
        }
        log.WriteLine("PASS Alt+Tab grid: 67 windows across compact, wide and large layouts, row navigation, click selection, backwards wrapping and arriving previews.");
    }

    private static async Task CheckAltTab(App app, TextWriter log)
    {
        var windows = Enumerable.Range(1, 3).Select(index => new Window
        {
            Title = $"Test window {index}", Width = 360, Height = 230, WindowStartupLocation = WindowStartupLocation.CenterScreen
        }).ToArray();
        var original = app.FeaturePreferences.Current;
        AltTabSwitcher.TestOnlyOwn = true;
        try
        {
            foreach (var window in windows) window.Show();
            if (app.FeaturePreferences.Save(original with { AltTabSwitcher = true, AltTabStyle = "flip" }) is { } error)
                throw new InvalidOperationException(error);
            app.Change(() => app.Prefs.AdvancedDock = true);
            var dock = app.FeatureDock ?? throw new InvalidOperationException("The full dock did not start.");
            await Until(() => windows[^1].Activate() && N.GetForegroundWindow() == Displays.Handle(windows[^1]),
                "The test window could not take the foreground.");
            await Task.Delay(180);
            var order = AltTabSwitcher.Enumerate();
            if (order.Count != windows.Length || N.GetForegroundWindow() != order[0].Handle)
                throw new InvalidOperationException($"Alt+Tab found {order.Count} fixture windows, with foreground {N.GetForegroundWindow():X} and first candidate {order.FirstOrDefault()?.Handle:X}.");

            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp), Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() == order[1].Handle, "A quick Alt+Tab did not switch to the previous window.");
            await Task.Delay(210);
            if (Application.Current.Windows.OfType<FlipOverlay>().Any())
                throw new InvalidOperationException("A quick Alt+Tab left the overlay open.");

            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().Any(),
                "Starting with the saved setting on did not open the overlay.");
            Press(Key(0x1B), Key(0x1B, KeyUp), Key(0xA4, KeyUp), Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().SingleOrDefault()?.PreviewCount == windows.Length,
                "Reopening Alt+Tab before the previous capture finished left missing previews.");
            Press(Key(0x1B), Key(0x1B, KeyUp), Key(0xA4, KeyUp));
            await Until(() => !Application.Current.Windows.OfType<FlipOverlay>().Any(), "Esc did not dismiss the reopened overlay.");
            log.WriteLine("PASS Saved Alt+Tab setting took effect when the dock opened and the reopened overlay rendered every preview.");

            order = AltTabSwitcher.Enumerate();
            Press(Key(0xA4), Key(0x09), Key(0x09), Key(0x09, KeyUp), Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() == order[2].Handle, "Two Tab keydowns did not advance twice before Alt release.");

            var minimized = windows.First(window => Displays.Handle(window) != N.GetForegroundWindow());
            var minimizedHandle = Displays.Handle(minimized);
            minimized.WindowState = WindowState.Minimized;
            order = AltTabSwitcher.Enumerate();
            if (order.Count != windows.Length || !order.Any(e => e.Handle == minimizedHandle && e.Minimized)) // listed and flagged minimized; its position follows Z-order like Windows, so not asserted
                throw new InvalidOperationException("The minimized fixture was not last in the Alt+Tab order: expected " + windows.Length + " windows, got " + order.Count + " [" + string.Join("; ", order.Select(e => e.Title + (e.Minimized ? " (min)" : "") + (e.Handle == minimizedHandle ? " <fixture>" : ""))) + "].");
            Press(Key(0xA4), Key(0xA0), Key(0x09), Key(0x09, KeyUp), Key(0xA0, KeyUp), Key(0xA4, KeyUp));
            var last = order[^1].Handle; // Alt+Shift+Tab goes to the last entry, whatever Z-order put there
            await Until(() => N.GetForegroundWindow() == last && !N.IsIconic(last),
                "Alt+Shift+Tab did not move backwards to the last window and restore it.");
            log.WriteLine("PASS SendInput Tab repeats advanced twice and Alt+Shift+Tab reached the last window; a minimized window is listed and flagged.");

            var styles = new[] { "flip", "cover", "carousel", "grid" };
            for (var i = 0; i < styles.Length; i++)
            {
                var style = styles[i];
                if (i != 0)
                {
                    var settings = OpenSettings();
                    settings.AltTabStyleBox.SelectedIndex = i;
                    if (!settings.ApplyButton.IsEnabled) throw new InvalidOperationException("Changing only the Alt+Tab style did not enable Apply.");
                    settings.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    if (app.FeaturePreferences.Current.AltTabStyle != style) throw new InvalidOperationException("The Alt+Tab style did not save.");
                    settings.Close();
                    await FocusFixture();
                }
                order = AltTabSwitcher.Enumerate();
                Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
                await Until(() => Application.Current.Windows.OfType<FlipOverlay>().SingleOrDefault()?.IsVisible == true,
                    $"Holding Alt+Tab did not open {style}.");
                var overlay = Application.Current.Windows.OfType<FlipOverlay>().Single();
                overlay.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                {
                    RoutedEvent = Mouse.MouseWheelEvent
                });
                Press(Key(0xA4, KeyUp));
                await Until(() => N.GetForegroundWindow() == order[2].Handle && !overlay.IsVisible,
                    $"Alt release did not activate the window highlighted by the wheel in {style}.");
                if (style == "grid")
                {
                    order = AltTabSwitcher.Enumerate();
                    Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp), Key(0xA4, KeyUp));
                    await Until(() => N.GetForegroundWindow() == order[1].Handle, "A quick Alt+Tab in grid mode did not switch to the previous window.");
                    await Task.Delay(160);
                    if (Application.Current.Windows.OfType<FlipOverlay>().Any())
                        throw new InvalidOperationException("A quick Alt+Tab in grid mode left the overlay open.");
                }
            }

            var foreground = N.GetForegroundWindow();
            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().Any(), "The switcher did not open for the cancellation test.");
            Press(Key(0x1B), Key(0x1B, KeyUp), Key(0xA4, KeyUp));
            await Until(() => !Application.Current.Windows.OfType<FlipOverlay>().Any(), "Esc did not dismiss the switcher.");
            if (N.GetForegroundWindow() != foreground) throw new InvalidOperationException("Esc switched windows.");
            log.WriteLine("PASS Windows Alt+Tab hook: quick tap, all four styles, wheel selection on Alt release, and Esc cancellation.");

            var settingWindow = OpenSettings();
            settingWindow.AltTabToggle.IsChecked = false;
            settingWindow.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (app.FeaturePreferences.Current.AltTabSwitcher) throw new InvalidOperationException("Turning off the Alt+Tab switcher did not save.");
            settingWindow.Close();
            await FocusFixture();
            foreground = N.GetForegroundWindow();
            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Task.Delay(280);
            if (Application.Current.Windows.OfType<FlipOverlay>().Any()) throw new InvalidOperationException("Dockhaven opened the overlay with the setting off.");
            Press(Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() != foreground, "Windows Alt+Tab did not switch windows with Dockhaven's setting off.");
            log.WriteLine("PASS Turning the switcher off in Settings returned Alt+Tab to Windows.");

            settingWindow = OpenSettings();
            settingWindow.AltTabToggle.IsChecked = true;
            settingWindow.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (!app.FeaturePreferences.Current.AltTabSwitcher) throw new InvalidOperationException("Turning on the Alt+Tab switcher did not save.");
            settingWindow.Close();
            await FocusFixture();
            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().Any(), "Applying the switcher setting did not open the overlay.");
            Press(Key(0x1B), Key(0x1B, KeyUp), Key(0xA4, KeyUp));
            await Until(() => !Application.Current.Windows.OfType<FlipOverlay>().Any(), "The overlay did not close before testing fallback.");
            foreach (var window in windows[..^1]) window.Hide();
            await FocusFixture();
            foreground = N.GetForegroundWindow();
            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp), Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() != foreground, "Alt+Tab did not fall back to Windows without enough switcher candidates.");
            log.WriteLine("PASS Applying the setting enabled Alt+Tab immediately and Windows handled the shortcut without enough candidates.");

            SettingsWindow OpenSettings()
            {
                dock.OpenFeatureSettings();
                return app.Windows.OfType<SettingsWindow>().Single();
            }
        }
        finally
        {
            Press(Key(0xA4, KeyUp));
            app.Change(() => app.Prefs.AdvancedDock = false);
            app.FeaturePreferences.Save(original);
            AltTabSwitcher.TestOnlyOwn = false;
            foreach (var window in windows) window.Close();
        }

        Task FocusFixture() => Until(() => windows[^1].Activate() && N.GetForegroundWindow() == Displays.Handle(windows[^1]),
            "The test window could not regain the foreground.");

        static Input Key(ushort key, uint flags = 0) => Services.WindowsStartKey.Key(key, flags, test: true);

        static void Press(params Input[] keys)
        {
            if (Send(keys) != keys.Length) throw new InvalidOperationException("Could not send Alt+Tab test input.");
        }

        static async Task Until(Func<bool> condition, string failure)
        {
            for (var attempt = 0; attempt < 50 && !condition(); attempt++) await Task.Delay(40);
            if (!condition()) throw new InvalidOperationException(failure);
        }
    }
}
