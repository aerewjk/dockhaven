using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

internal static partial class Checks
{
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
            if (order.Count != windows.Length || !order[^1].Minimized || order[^1].Handle != minimizedHandle)
                throw new InvalidOperationException("The minimized fixture was not last in the Alt+Tab order.");
            Press(Key(0xA4), Key(0xA0), Key(0x09), Key(0x09, KeyUp), Key(0xA0, KeyUp), Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() == minimizedHandle && !N.IsIconic(minimizedHandle),
                "Alt+Shift+Tab did not move backwards and restore the minimized window.");
            log.WriteLine("PASS SendInput Tab repeats advanced twice and Alt+Shift+Tab restored the minimized window.");

            var styles = new[] { "flip", "cover", "carousel" };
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
            }

            var foreground = N.GetForegroundWindow();
            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp));
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().Any(), "The switcher did not open for the cancellation test.");
            Press(Key(0x1B), Key(0x1B, KeyUp), Key(0xA4, KeyUp));
            await Until(() => !Application.Current.Windows.OfType<FlipOverlay>().Any(), "Esc did not dismiss the switcher.");
            if (N.GetForegroundWindow() != foreground) throw new InvalidOperationException("Esc switched windows.");
            log.WriteLine("PASS Windows Alt+Tab hook: quick tap, all three overlays, wheel selection on Alt release, and Esc cancellation.");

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
