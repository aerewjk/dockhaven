using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>
/// The dock as frosted glass. The dock keeps its own strip of the screen, so behind it is the wallpaper: the dock
/// shows that part of the wallpaper, softened (the same picture the desktop cards use), under its own colour made
/// thinner. Nothing is blurred live; the picture is only placed again when the dock changes size or place. With
/// auto-hide a window can be behind the dock: it then shows the wallpaper's colours, as a tint, not that window.
/// </summary>
public partial class MainWindow
{
    private bool _dockGlassHooked;
    private bool _dockGlassOn;
    private DispatcherTimer? _dockGlassWallpaper;
    private DispatcherTimer? _liveDockGlass;
    private bool _showingLiveDockGlass;
    private bool _dockExcludedFromCapture;
    private bool _maximizedBehindDock;
    private bool _appBehindDock;

    internal void UpdateAdaptiveGlass(nint foreground)
    {
        if (_source is null) return;
        var maximized = WindowPlacement.IsZoomed(foreground)
            && Displays.MonitorFromWindow(foreground, 0) == Displays.MonitorFromWindow(_source.Handle, 0);
        var app = IsAppWindow(foreground) && Displays.MonitorFromWindow(foreground, 0) == Displays.MonitorFromWindow(_source.Handle, 0);
        if (maximized == _maximizedBehindDock && app == _appBehindDock) return;
        _appBehindDock = app;
        _maximizedBehindDock = maximized;
        if (_dockGlassHooked && _dockGlassOn) RefreshDockGlass();
    }

    private bool CanShowLiveDockGlass => DockSurface.IsVisible && !EdgePanel.StandsOnDock
        && !_ownFullScreenHide && _autoHideController?.IsHidden != true;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    private bool SetLiveGlassCaptureExclusion(bool exclude)
    {
        if (_dockExcludedFromCapture == exclude) return true;
        if (_source is null || !SetWindowDisplayAffinity(_source.Handle, exclude ? 0x11u : 0u)) return false;
        _dockExcludedFromCapture = exclude;
        return true;
    }

    private void ApplyDockGlass()
    {
        if (!_dockGlassHooked)
        {
            _dockGlassHooked = true;
            DockSurface.SizeChanged += (_, _) => RefreshDockGlass();
            DockSurface.IsVisibleChanged += (_, _) => RefreshDockGlass();
            LocationChanged += (_, _) => RefreshDockGlass();
            ThemeManager.MaterialsChanged += (_, _) => RefreshDockGlass();
            // Windows writes the new wallpaper a moment after it says the desktop changed.
            _dockGlassWallpaper = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.6) };
            _dockGlassWallpaper.Tick += (_, _) =>
            {
                _dockGlassWallpaper.Stop();
                WallpaperGlass.Refresh();
                RefreshDockGlass();
            };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
                Dispatcher.BeginInvoke(() =>
                {
                    _dockGlassWallpaper.Stop();
                    _dockGlassWallpaper.Start();
                });
            };
            WallpaperGallery.Applied += () =>
            {
                _dockGlassWallpaper.Stop();
                _dockGlassWallpaper.Start();
            };
            _liveDockGlass = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
            _liveDockGlass.Tick += (_, _) => RefreshLiveDockGlass();
            Closed += (_, _) =>
            {
                _dockGlassWallpaper.Stop();
                _liveDockGlass.Stop();
            };
        }
        var current = NativeWindowTracker.GetForegroundApplicationWindow();
        UpdateAdaptiveGlass(current != 0 ? current : _foregroundWindow);
        _dockGlassOn = _preferences.Current.DockGlass;
        RefreshDockGlass();
    }

    /// <summary>
    /// Glass when it is on and the theme is "Cam" (the other themes bring their own colours to the dock: under glass
    /// only their writing changed), the theme's material otherwise. The dock places the
    /// one picture of the screen behind itself, so its growing, shrinking and sliding never draw the glass again.
    /// </summary>
    private void RefreshDockGlass()
    {
        var standing = EdgePanel.StandsOnDock && !_panelOnTopBar;
        var before = (GlassLook.DockVeil, GlassLook.WindowBehind);
        GlassLook.WindowBehind = _autoHideController?.WindowBehind == true;
        var video = _preferences.Current.LiveWallpaper;
        var glass = !video && _dockGlassOn && ThemeManager.CurrentStyle == ThemeStyles.Glass;
        var live = glass && _preferences.Current.LiveDockGlass && !PowerSaver.Active
            && !_fullScreenDecorationsPaused && DockSurface.IsVisible;
        // Windows capture exclusion prevents the live glass from recursively capturing itself.
        live = SetLiveGlassCaptureExclusion(live) && live;
        _liveDockGlass!.IsEnabled = live;
        var keepLiveFrame = live && CanShowLiveDockGlass && _showingLiveDockGlass;
        _showingLiveDockGlass = keepLiveFrame;
        if (glass && WallpaperGlass.Image is null) WallpaperGlass.Refresh();
        if (!glass || WallpaperGlass.Image is null || DockToScreen() is not { } toScreen)
        {
            if (keepLiveFrame) return;
            GlassLook.DockVeil = null;
            GlassLook.Tiles(Resources, false);
            if (before.DockVeil is not null) GlassLook.RaiseDockChanged();
            if (standing) return; // the solid piece the card set up stays
            DockSurface.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "DockMaterial");
            DockSurface.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "DockBorderMaterial");
            if (video && _dockGlassOn && _appBehindDock && DockToScreen() is { } location && location.Matrix.HasInverse)
            {
                if (WallpaperGlass.Image is null) WallpaperGlass.Refresh();
                var transform = location.Matrix;
                transform.Invert();
                DockSurface.Background = GlassLook.Surface(location.Bounds, location.Bounds,
                    GlassLook.Veil(WallpaperGlass.Light(location.Bounds)), sheen: false, new MatrixTransform(transform)) ?? GlassLook.Frost;
            }
            return;
        }
        var area = toScreen.Bounds;
        GlassLook.DockVeil = GlassLook.Veil(WallpaperGlass.Light(area), strength: _maximizedBehindDock ? 0.90 : 0.65);
        GlassLook.Tiles(Resources, true);
        if (!keepLiveFrame) DockSurface.Background = GlassLook.Dock(toScreen.Matrix);
        DockSurface.BorderBrush = GlassLook.Rim;
        if (before != (GlassLook.DockVeil, GlassLook.WindowBehind)) GlassLook.RaiseDockChanged();
    }

    private void RefreshLiveDockGlass()
    {
        if (!CanShowLiveDockGlass)
        {
            if (_showingLiveDockGlass) RefreshDockGlass();
            return;
        }
        if (DockToScreen() is not { } location || !location.Matrix.HasInverse
            || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;

        var pixels = location.Bounds;
        pixels.Transform(target.TransformToDevice);
        var left = (int)Math.Floor(pixels.Left);
        var top = (int)Math.Floor(pixels.Top);
        var area = new Int32Rect(left, top, (int)Math.Ceiling(pixels.Right) - left, (int)Math.Ceiling(pixels.Bottom) - top);
        if (ScreenGlass.Capture(area, Color.FromArgb(_maximizedBehindDock ? (byte)0x98 : (byte)0x55, 12, 12, 19)) is not { } frame) return;
        var screenToDock = location.Matrix;
        screenToDock.Invert();
        var brush = new ImageBrush(frame)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = location.Bounds,
            Stretch = Stretch.Fill,
            Transform = new MatrixTransform(screenToDock)
        };
        brush.Freeze();
        if (!_showingLiveDockGlass)
        {
            DockSurface.BorderBrush = GlassLook.Rim;
            GlassLook.Tiles(Resources, true);
        }
        DockSurface.Background = brush;
        _showingLiveDockGlass = true;
    }

    /// <summary>
    /// How the dock's surface maps onto the screen (screen units) where it rests, also while it is slid away and on
    /// any edge (the dock is turned for the side and top edges), and the screen area it covers.
    /// </summary>
    private (Matrix Matrix, Rect Bounds)? DockToScreen()
    {
        if (DockSurface.ActualWidth <= 0 || DockSurface.ActualHeight <= 0 || !DockSurface.IsVisible) return null;
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return null;
        if (DockSurface.TransformToAncestor(this) is not Transform toWindow) return null;
        // Without the slide of hiding: where the dock rests.
        var matrix = new Matrix(1, 0, 0, 1, -DockSurfaceTranslate.X, -DockSurfaceTranslate.Y);
        matrix.Append(toWindow.Value);
        var origin = target.TransformFromDevice.Transform(PointToScreen(new Point(0, 0)));
        matrix.Translate(origin.X, origin.Y);
        var bounds = new Rect(0, 0, DockSurface.ActualWidth, DockSurface.ActualHeight);
        bounds.Transform(matrix);
        return (matrix, bounds);
    }
}
