using System.IO;
using System.Windows;
using System.Windows.Input;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckAltTab(TextWriter log)
    {
        var windows = Enumerable.Range(1, 3).Select(index => new Window
        {
            Title = $"Test window {index}", Width = 360, Height = 230, WindowStartupLocation = WindowStartupLocation.CenterScreen
        }).ToArray();
        AltTabSwitcher.TestOnlyOwn = AltTabSwitcher.TestInject = true;
        try
        {
            foreach (var window in windows) window.Show();
            await Until(() => windows[^1].Activate() && N.GetForegroundWindow() == Displays.Handle(windows[^1]),
                "The test window could not take the foreground.");
            await Task.Delay(180);
            using var switcher = new AltTabSwitcher();
            var order = AltTabSwitcher.Enumerate();
            if (order.Count != windows.Length || N.GetForegroundWindow() != order[0].Handle)
                throw new InvalidOperationException($"Alt+Tab found {order.Count} fixture windows, with foreground {N.GetForegroundWindow():X} and first candidate {order.FirstOrDefault()?.Handle:X}.");

            Press(Key(0xA4), Key(0x09), Key(0x09, KeyUp), Key(0xA4, KeyUp));
            await Until(() => N.GetForegroundWindow() == order[1].Handle, "A quick Alt+Tab did not switch to the previous window.");
            await Task.Delay(210);
            if (Application.Current.Windows.OfType<FlipOverlay>().Any())
                throw new InvalidOperationException("A quick Alt+Tab left the overlay open.");

            switcher.Step(1);
            switcher.Cancel();
            switcher.Step(1);
            await Until(() => Application.Current.Windows.OfType<FlipOverlay>().SingleOrDefault()?.PreviewCount == windows.Length,
                "Reopening Alt+Tab before the previous capture finished left missing previews.");
            switcher.Cancel();
            log.WriteLine("PASS rapidly reopened Alt+Tab rendered every fixture window preview.");

            foreach (var style in new[] { "flip", "cover", "carousel" })
            {
                switcher.Style = style;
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
        }
        finally
        {
            Press(Key(0xA4, KeyUp));
            AltTabSwitcher.TestOnlyOwn = AltTabSwitcher.TestInject = false;
            foreach (var window in windows) window.Close();
        }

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
