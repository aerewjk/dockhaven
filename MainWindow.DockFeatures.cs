using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class MainWindow
{
    private IReadOnlyDictionary<string, string>? _appliedCustomIcons;
    private bool _currentDesktopOnly = true;
    private bool _fullScreenDecorationsPaused;

    private void SetFullScreenDecorationsPaused(bool paused)
    {
        if (_fullScreenDecorationsPaused == paused) return;
        _fullScreenDecorationsPaused = paused;
        LiveWallpaper.SetFullScreenPaused(paused);
        ApplyDockEffects();
        if (_dockGlassHooked) RefreshDockGlass();
    }

    private void ApplyDockEffects() => ApplyDockEffects(SystemParameters.ClientAreaAnimation);

    private void ApplyDockEffects(bool windowsAnimations)
    {
        var settings = _preferences.Current;
        DockEffects.SetKind(settings.DockEffect, settings.Animate
            && windowsAnimations && !_fullScreenDecorationsPaused && _autoHideController?.IsHidden != true);
    }

    private void SystemParameters_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.BeginInvoke(() => ApplyDockEffects());
    }

#if DEBUG
    internal static async Task VerifyEffectsOnDockAsync(ApplicationPreferences preferences, Action<bool, string> check)
    {
        var dock = new MainWindow(preferences);
        try
        {
            dock.Show();
            dock.PositionDock();
            dock.Top = SystemParameters.WorkArea.Top + 120;
            dock.UpdateLayout();
            await Task.Delay(200);
            var effects = dock.DockEffects;
            var start = effects.PointToScreen(new Point());
            var end = effects.PointToScreen(new Point(effects.ActualWidth, effects.ActualHeight));
            var area = new Int32Rect((int)start.X, (int)start.Y, (int)(end.X - start.X), (int)(end.Y - start.Y));
            check(dock.IsVisible && area.Width > 20 && area.Height > 10, "real Dockhaven window is visible and the effects layer has screen bounds");
            check((effects.Children.Count > 0) == SystemParameters.ClientAreaAnimation,
                $"real dock respects Windows animations (enabled: {SystemParameters.ClientAreaAnimation})");

            if (!SystemParameters.ClientAreaAnimation)
            {
                dock.ApplyDockEffects(true);
                check(effects.Children.Count > 0, "test-only animation override enabled both effects");
            }
            await Task.Delay(170);
            var sparks = (System.Windows.Controls.Canvas)effects.Children[0];
            var drops = (System.Windows.Controls.Canvas)effects.Children[1];
            var spark = sparks.Children.OfType<System.Windows.Shapes.Ellipse>().First();
            var drop = drops.Children.OfType<System.Windows.Shapes.Rectangle>().First();
            var sparkStart = System.Windows.Controls.Canvas.GetLeft(spark);
            var dropStart = System.Windows.Controls.Canvas.GetTop(drop);
            var first = CapturePixels();
            await Task.Delay(160);
            var second = CapturePixels();
            check(System.Windows.Controls.Canvas.GetLeft(spark) != sparkStart &&
                System.Windows.Controls.Canvas.GetTop(drop) != dropStart &&
                !first.AsSpan().SequenceEqual(second),
                "Rain and Fireworks move in the real dock and captured screen pixels change");

            dock.ApplyDockEffects(false);
            check(effects.Children.Count == 0, "the real dock removes both effects when animations are disabled");

            byte[] CapturePixels()
            {
                var image = ScreenGlass.Capture(area, Colors.Transparent, blur: 0)
                    ?? throw new InvalidOperationException("Could not capture on-screen dock.");
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                return pixels;
            }
        }
        finally { dock.Close(); }
    }
#endif

    private BitmapSource? DockIcon(string path, bool shortcut = false) =>
        CustomDockIcons.Find(_preferences.Current.CustomIcons, path)
        ?? (shortcut ? ShortcutIcon(path) : ApplicationIconProvider.GetForFile(path));

    private void RefreshCustomIcons()
    {
        var icons = _preferences.Current.CustomIcons;
        if (ReferenceEquals(_appliedCustomIcons, icons)) return;
        var previous = _appliedCustomIcons;
        _appliedCustomIcons = icons;
        foreach (var app in _pinnedApps.Concat(_runningApps))
        {
            if (CustomDockIcons.PathFor(previous, app.ExecutablePath) == CustomDockIcons.PathFor(icons, app.ExecutablePath))
                continue;
            app.Icon = DockIcon(app.ExecutablePath, app.IsCustomShortcut);
        }
    }

    private IEnumerable<DockApp> EditableDockApps() => _pinnedApps.Concat(_runningApps);

    private TrackedWindow? FindOtherDesktopWindow(string path) => _windowTracker?.OtherDesktopWindows.FirstOrDefault(window =>
        window.MatchesTarget(path));

    private IReadOnlyList<TrackedWindow> DockWindows(IReadOnlyList<TrackedWindow> visible) =>
        _preferences.Current.CurrentDesktopOnly
            ? visible.Where(window => VirtualDesktops.IsOnCurrent(window.Handle)).ToArray()
            : [.. visible, .. _windowTracker?.OtherDesktopWindows ?? []];


}
