using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// A small picture of the desktop in the settings window: the dock as the choices in the window would make it
/// (edge, position, look, opacity, where the widgets go, auto-hide), redrawn on every change before anything is
/// applied. Pointing at its icons shows the magnification at the chosen size, and resting on one shows the window
/// preview after the same half second the real dock waits.
/// </summary>
public sealed class DockPreview : Border
{
    private const double W = 640, H = 196, Tile = 24, Gap = 5, Bar = 36, Margin8 = 8;
    private static readonly string[] AppColors = ["#FF0A84FF", "#FFFF9F0A", "#FF30D158", "#FFD97757", "#FFBF5AF2", "#FFFF375F", "#FF64D2FF"];
    // Real app-style icons: the bundled pictures where there is one, Windows 11's icon font for the rest.
    private static readonly string?[] AppImages = ["files", null, null, null, null, null, "settings"];
    private static readonly string[] AppGlyphs = ["", "", "", "", "", "", ""];
    private static readonly string[] AppTints = ["#FF0A84FF", "#FF1E90FF", "#FFFF9F0A", "#FFFF375F", "#FFBF5AF2", "#FF30D158", "#FF8E8E93"];
    private static readonly string[] WidgetTexts = ["10:24", "28°", "86%", "", "", "", ""];
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Dictionary<string, BitmapImage> Images = [];
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DateTime _born = DateTime.Now;
    private double Clock => (DateTime.Now - _born).TotalSeconds;

    private readonly Canvas _canvas = new() { Width = W, Height = H, ClipToBounds = true };
    private readonly TextBlock _caption = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 2, 0) };
    private readonly DispatcherTimer _previewDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _demo = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private DockSettings? _settings;
    private int _visibleWidgets;
    private double? _pointer; // along the dock, in un-magnified dock coordinates
    private int _restingOn = -1;
    private bool _showWindowPreview;
    private DateTime _demoStarted;

    public DockPreview()
    {
        Padding = new Thickness(16, 12, 16, 10);
        var stack = new StackPanel();
        var frame = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = new Viewbox { Child = _canvas, Stretch = Stretch.Uniform, MaxHeight = 176 } };
        stack.Children.Add(frame);
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        stack.Children.Add(_caption);
        Child = stack;

        _canvas.MouseMove += (_, e) => Point(e.GetPosition(_canvas));
        _canvas.MouseLeave += (_, _) =>
        {
            _pointer = null;
            _restingOn = -1;
            _showWindowPreview = false;
            _previewDelay.Stop();
            Draw();
        };
        _previewDelay.Tick += (_, _) =>
        {
            _previewDelay.Stop();
            _showWindowPreview = _settings?.PreviewsEnabled == true && _restingOn >= 0;
            Draw();
        };
        // A slow wave of lift and a light sweep keep the picture alive when nobody points at it.
        _idle.Tick += (_, _) => { if (_settings is not null && !_demo.IsEnabled && _settings.AnimationsEnabled) Draw(); };
        Loaded += (_, _) => _idle.Start();
        Unloaded += (_, _) => _idle.Stop();
        // After the magnification size changes, a sweep across the icons shows what it will look like.
        _demo.Tick += (_, _) =>
        {
            var t = (DateTime.Now - _demoStarted).TotalSeconds / 1.4;
            if (t >= 1)
            {
                _demo.Stop();
                _pointer = null;
            }
            else _pointer = AppStart + (0.15 + 0.7 * t) * AppCount * Cell;
            Draw();
        };
    }

    /// <summary>Draws the dock for <paramref name="settings"/>; <paramref name="showMagnify"/> plays the magnification once.</summary>
    public void Show(DockSettings settings, int visibleWidgets, bool showMagnify = false)
    {
        _settings = settings;
        _visibleWidgets = Math.Clamp(visibleWidgets, 0, 7);
        if (showMagnify && settings.Magnify && settings.AnimationsEnabled)
        {
            _demoStarted = DateTime.Now;
            _demo.Start();
        }
        Draw();
    }

    // ---- Geometry along the dock ---------------------------------------------------------------

    private const int AppCount = 7;
    private const double Cell = Tile + Gap;
    private static bool Vertical(DockSettings s) => s.Edge is DockEdge.Left or DockEdge.Right;
    private bool WidgetsInDock => _settings?.WidgetPlacement is WidgetPlacement.DockLeft or WidgetPlacement.DockRight;

    /// <summary>Where the first app tile starts along the dock (after Start and, on the left, the widgets).</summary>
    private double AppStart => 8 + Cell + (_settings?.WidgetPlacement == WidgetPlacement.DockLeft ? WidgetLength + 8 : 0);

    private double WidgetLength => _visibleWidgets == 0 ? 0 : Enumerable.Range(0, _visibleWidgets).Sum(WidgetSize) + (_visibleWidgets - 1) * 4;

    private double WidgetSize(int index) => _settings is not null && Vertical(_settings) ? 26 : index switch { 0 => 52, 1 => 42, 2 => 46, 3 => 36, _ => 26 };

    private void Point(Point at)
    {
        if (_settings is null || _demo.IsEnabled) return;
        var (origin, along, across) = DockFrame(_settings, DrawnLength());
        var main = Vertical(_settings) ? at.Y - origin.Y : at.X - origin.X;
        var cross = Vertical(_settings) ? at.X - origin.X : at.Y - origin.Y;
        var inside = cross >= -Tile * 1.2 && cross <= across + Tile * 0.4 && main >= 0 && main <= along + 40;
        if (!inside)
        {
            if (_pointer is null) return;
            _pointer = null;
            _restingOn = -1;
            _showWindowPreview = false;
            _previewDelay.Stop();
            Draw();
            return;
        }
        // Back to un-magnified coordinates: the dock grows around the pointer, so map through the drawn tiles.
        _pointer = Unmagnify(main);
        var over = (int)Math.Floor((_pointer.Value - AppStart) / Cell);
        var app = over is >= 0 and < AppCount ? over : -1;
        if (app != _restingOn)
        {
            _restingOn = app;
            _showWindowPreview = false;
            _previewDelay.Stop();
            if (app >= 0 && app < 4) _previewDelay.Start(); // the first four apps "have windows"
        }
        Draw();
    }

    private double Unmagnify(double drawn)
    {
        // Walk the tiles as drawn and find the base position under the pointer.
        var items = Items();
        double drawnPos = 8, basePos = 8;
        foreach (var item in items)
        {
            var size = item.Size * item.Scale + (item.Gap);
            if (drawn < drawnPos + size) return basePos + (drawn - drawnPos) / size * (item.Size + item.Gap);
            drawnPos += size;
            basePos += item.Size + item.Gap;
        }
        return basePos;
    }

    private sealed record Item(string Kind, double Size, double Gap, int Index)
    {
        public double Scale { get; set; } = 1;
    }

    /// <summary>The dock's contents along its length, each with its magnification for the pointer.</summary>
    private List<Item> Items()
    {
        var s = _settings!;
        var list = new List<Item>();
        void Widgets()
        {
            for (var i = 0; i < _visibleWidgets; i++) list.Add(new Item("widget", WidgetSize(i), 4, i));
            if (_visibleWidgets > 0) list[^1] = list[^1] with { Gap = 8 };
        }
        if (s.WidgetPlacement == WidgetPlacement.DockLeft) Widgets();
        list.Add(new Item("start", Tile, Gap, 0));
        for (var i = 0; i < AppCount; i++) list.Add(new Item("app", Tile, Gap, i));
        list.Add(new Item("divider", 1, Gap + 2, 0));
        list.Add(new Item("downloads", Tile, Gap, 0));
        list.Add(new Item("trash", Tile, s.WidgetPlacement == WidgetPlacement.DockRight ? 8 : 0, 0));
        if (s.WidgetPlacement == WidgetPlacement.DockRight) Widgets();

        var magnify = s.Magnify && s.AnimationsEnabled && _pointer is not null;
        var max = Math.Clamp(s.MagnifyScale, 1.1, 2.2);
        double pos = 8;
        foreach (var item in list)
        {
            if (magnify && item.Kind is "start" or "app" or "downloads" or "trash")
            {
                var d = Math.Abs(_pointer!.Value - (pos + item.Size / 2));
                var radius = Cell * 3.2;
                if (d < radius)
                {
                    var f = Math.Cos(d / radius * Math.PI / 2);
                    item.Scale = 1 + (max - 1) * f * f;
                }
            }
            pos += item.Size + item.Gap;
        }
        return list;
    }

    private double DrawnLength() => Items().Sum(i => i.Size * i.Scale + i.Gap) + 8;

    /// <summary>The dock's top-left corner, its length and thickness, for the chosen edge and position.</summary>
    private static (Point Origin, double Along, double Across) DockFrame(DockSettings s, double length)
    {
        var vertical = Vertical(s);
        var span = vertical ? H - 2 * Margin8 : W - 2 * Margin8;
        length = Math.Min(length, span);
        var start = s.Position switch
        {
            DockPosition.Left => Margin8 + 6,
            DockPosition.Right => Margin8 + span - length - 6,
            _ => Margin8 + (span - length) / 2
        };
        return s.Edge switch
        {
            DockEdge.Top => (new Point(start, Margin8), length, Bar),
            DockEdge.Left => (new Point(Margin8, start), length, Bar),
            DockEdge.Right => (new Point(W - Margin8 - Bar, start), length, Bar),
            _ => (new Point(start, H - Margin8 - Bar), length, Bar)
        };
    }

    // ---- Drawing -------------------------------------------------------------------------------

    private void Draw()
    {
        if (_settings is not { } s) return;
        _canvas.Children.Clear();
        var look = ThemeStyles.Find(s.Style);
        var glass = look.Id == ThemeStyles.Glass;
        var light = (glass ? s.Theme : look.Base) == AppTheme.Light;

        // Desktop: a wallpaper and a window or two.
        _canvas.Background = new LinearGradientBrush(Hex(light ? "#FFB9D3EE" : "#FF27405E").Color, Hex(light ? "#FFE9D8F0" : "#FF4A2F5E").Color, 35);
        AddRect(150, 34, 300, 112, 8, light ? Hex("#E6FFFFFF") : Hex("#CC2A2A30"), Hex("#22FFFFFF"));
        AddRect(150, 34, 300, 18, 8, light ? Hex("#FFF2F2F4") : Hex("#FF36363C"), null);

        var tileFill = glass ? (light ? Hex("#14000000") : Hex("#24FFFFFF")) : Hex(look.Tile);
        var text = glass ? (light ? Hex("#FF1C1C1E") : Hex("#FFF5F5F7")) : Hex(look.Text);

        // Widgets in their own strip at the top.
        if (s.WidgetPlacement == WidgetPlacement.TopBar && _visibleWidgets > 0)
        {
            var y = s.Edge == DockEdge.Top ? Margin8 + Bar + 8 : Margin8;
            var widths = Enumerable.Range(0, _visibleWidgets).Select(i => i switch { 0 => 52.0, 1 => 42, 2 => 46, 3 => 36, _ => 26 }).ToList();
            var total = widths.Sum() + (widths.Count - 1) * 4;
            var x = (W - total) / 2;
            AddRect(x - 6, y, total + 12, 32, 10, DockBrush(s, look, light), Edge(look, light));
            for (var i = 0; i < widths.Count; i++)
            {
                AddWidget(x, y + 4, widths[i], 24, i, tileFill, text);
                x += widths[i] + 4;
            }
        }

        var items = Items();
        var drawnLength = items.Sum(i => i.Size * i.Scale + i.Gap) + 8;
        var (origin, along, across) = DockFrame(s, drawnLength);
        var vertical = Vertical(s);
        var hidden = s.AutoHide == AutoHideMode.Always && _pointer is null && !_demo.IsEnabled;

        // The dock bar.
        var dock = new Rectangle
        {
            Width = vertical ? across : along,
            Height = vertical ? along : across,
            RadiusX = 12, RadiusY = 12,
            Fill = DockBrush(s, look, light),
            Stroke = Edge(look, light),
            StrokeThickness = 1,
            Opacity = hidden ? 0.28 : 1
        };
        if (hidden) dock.StrokeDashArray = [4, 3];
        var depth = hidden ? 0 : 4;
        var lip = new Rectangle { Width = dock.Width, Height = dock.Height, RadiusX = 12, RadiusY = 12, Fill = Hex(light ? "#40000000" : "#99000000"), Opacity = dock.Opacity, Effect = new BlurEffect { Radius = 5 } };
        Canvas.SetLeft(lip, origin.X + (vertical ? (s.Edge == DockEdge.Left ? depth : -depth) : 0));
        Canvas.SetTop(lip, origin.Y + (vertical ? 0 : depth + 2));
        _canvas.Children.Add(lip);
        Canvas.SetLeft(dock, origin.X);
        Canvas.SetTop(dock, origin.Y);
        _canvas.Children.Add(dock);
        if (!hidden)
        {
            var sweep = (Clock * 0.35) % 1.6 - 0.3; // 0..1 crosses the bar
            var shine = new Rectangle
            {
                Width = dock.Width - 4, Height = dock.Height - 4, RadiusX = 11, RadiusY = 11, IsHitTestVisible = false,
                Fill = new LinearGradientBrush(
                [
                    new GradientStop(Color.FromArgb(light ? (byte)0x70 : (byte)0x38, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0x10, 255, 255, 255), 0.5),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                ], vertical ? 0 : 90)
            };
            var glint = new Rectangle
            {
                Width = vertical ? dock.Width - 4 : 26, Height = vertical ? 26 : dock.Height - 4, IsHitTestVisible = false,
                Fill = new LinearGradientBrush(
                [
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0x55, 255, 255, 255), 0.5),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                ], vertical ? 90 : 0),
                Clip = new RectangleGeometry(new Rect(0, 0, vertical ? dock.Width - 4 : 26, vertical ? 26 : dock.Height - 4))
            };
            Canvas.SetLeft(shine, origin.X + 2);
            Canvas.SetTop(shine, origin.Y + 2);
            _canvas.Children.Add(shine);
            if (sweep is > 0 and < 1 && s.AnimationsEnabled)
            {
                Canvas.SetLeft(glint, vertical ? origin.X + 2 : origin.X + 2 + sweep * (dock.Width - 30));
                Canvas.SetTop(glint, vertical ? origin.Y + 2 + sweep * (dock.Height - 30) : origin.Y + 2);
                _canvas.Children.Add(glint);
            }
        }

        // Its contents, grown away from the screen edge when magnified.
        double pos = 8;
        Point? previewAt = null;
        foreach (var item in items)
        {
            var size = item.Size * item.Scale;
            var crossSize = item.Kind == "widget" ? 26 : item.Kind == "divider" ? 20 : size;
            double inset = (across - (item.Kind is "widget" or "divider" ? crossSize : Tile)) / 2;
            // Magnified tiles keep their foot on the dock's inner edge and grow outward.
            double x, y;
            if (!vertical)
            {
                x = origin.X + pos;
                y = s.Edge == DockEdge.Top ? origin.Y + inset : origin.Y + across - inset - crossSize;
            }
            else
            {
                y = origin.Y + pos;
                x = s.Edge == DockEdge.Left ? origin.X + inset : origin.X + across - inset - crossSize;
            }
            var w = vertical ? crossSize : size;
            var h = vertical ? size : crossSize;
            if (item.Kind is not ("widget" or "divider")) { w = h = size; }
            var element = item.Kind switch
            {
                "widget" => Widget(w, h, item.Index, tileFill, text),
                "divider" => new Rectangle { Width = vertical ? 20 : 1, Height = vertical ? 1 : 20, Fill = Hex(light ? "#33000000" : "#40FFFFFF") },
                "start" => Icon(size, "#FF2A5BD7", "#FF7B4BE0", "", "start"),
                "downloads" => Icon(size, "#FF5AB4FF", "#FF1A6BDB", "\uE896", null),
                "trash" => Icon(size, "#FFB8BCC4", "#FF7D828C", "\uE74D", null),
                _ => Icon(size, AppTints[item.Index % AppTints.Length], null, AppGlyphs[item.Index % AppGlyphs.Length], AppImages[item.Index % AppImages.Length])
            };
            if (item.Kind == "divider")
            {
                if (!vertical) { x = origin.X + pos; y = origin.Y + (across - 20) / 2; }
                else { y = origin.Y + pos; x = origin.X + (across - 20) / 2; }
            }
            element.Opacity = hidden ? 0.28 : 1;
            var wave = item.Kind is "app" or "start" or "downloads" or "trash" && !hidden && s.AnimationsEnabled && _pointer is null
                ? 2.5 * Math.Max(0, Math.Sin(Clock * 2.4 - (pos / Cell) * 0.55)) : 0;
            var lift = wave + (item.Scale - 1) * Tile * 0.18;
            if (item.Kind is "app" or "start" or "downloads" or "trash" && element is Border icon)
                icon.Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.5, BlurRadius = 5 + lift * 1.5, ShadowDepth = 2 + lift * 0.8, Direction = 270 };
            if (!vertical) y += s.Edge == DockEdge.Top ? lift : -lift;
            else x += s.Edge == DockEdge.Left ? lift : -lift;
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            _canvas.Children.Add(element);
            if (item.Kind == "app" && item.Index < 4 && !hidden)
            {
                // A dot under apps that have windows.
                var dot = new Ellipse { Width = 3, Height = 3, Fill = text, Opacity = 0.7 };
                if (!vertical) { Canvas.SetLeft(dot, x + size / 2 - 1.5); Canvas.SetTop(dot, s.Edge == DockEdge.Top ? origin.Y + 1.5 : origin.Y + across - 4.5); }
                else { Canvas.SetTop(dot, y + size / 2 - 1.5); Canvas.SetLeft(dot, s.Edge == DockEdge.Left ? origin.X + 1.5 : origin.X + across - 4.5); }
                _canvas.Children.Add(dot);
            }
            if (item.Kind == "app" && item.Index == _restingOn) previewAt = new Point(x + w / 2, y + h / 2);
            pos += size + item.Gap;
        }

        if (_showWindowPreview && previewAt is { } at && !hidden) DrawWindowPreview(s, at, look, light, text);
        if (hidden) DrawHiddenHint(s, text, light);
        _caption.Text = Caption(s);
    }

    private void DrawWindowPreview(DockSettings s, Point at, ThemeStyle look, bool light, Brush text)
    {
        const double pw = 112, ph = 74;
        var x = Math.Clamp(at.X - pw / 2, 4, W - pw - 4);
        var y = s.Edge == DockEdge.Top ? Margin8 + Bar + 14 : at.Y - ph - 34;
        if (s.Edge == DockEdge.Left) { x = Margin8 + Bar + 14; y = Math.Clamp(at.Y - ph / 2, 4, H - ph - 4); }
        if (s.Edge == DockEdge.Right) { x = W - Margin8 - Bar - 14 - pw; y = Math.Clamp(at.Y - ph / 2, 4, H - ph - 4); }
        AddRect(x, y, pw, ph, 10, look.Id == ThemeStyles.Glass ? Hex(light ? "#F2FFFFFF" : "#F22A2A30") : Hex(look.Popup), Edge(look, light));
        AddRect(x + 8, y + 18, pw - 16, ph - 26, 4, Hex(light ? "#FFE4E8F0" : "#FF3A3F4A"), null);
        var title = new TextBlock { Text = UiText.Get("PreviewWindowTitle"), FontSize = 8.5, Foreground = text };
        Canvas.SetLeft(title, x + 9);
        Canvas.SetTop(title, y + 4);
        _canvas.Children.Add(title);
    }

    private void DrawHiddenHint(DockSettings s, Brush text, bool light)
    {
        var hint = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 3, 8, 4),
            Background = Hex(light ? "#CCFFFFFF" : "#B3000000"),
            Child = new TextBlock { Text = UiText.Get("PreviewHiddenHint"), FontSize = 10, Foreground = text }
        };
        hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var (x, y) = s.Edge switch
        {
            DockEdge.Top => ((W - hint.DesiredSize.Width) / 2, Margin8 + Bar + 6),
            DockEdge.Left => (Margin8 + Bar + 6, (H - hint.DesiredSize.Height) / 2),
            DockEdge.Right => (W - Margin8 - Bar - 6 - hint.DesiredSize.Width, (H - hint.DesiredSize.Height) / 2),
            _ => ((W - hint.DesiredSize.Width) / 2, H - Margin8 - Bar - 6 - hint.DesiredSize.Height)
        };
        Canvas.SetLeft(hint, x);
        Canvas.SetTop(hint, y);
        _canvas.Children.Add(hint);
    }

    /// <summary>What the picture shows, in words.</summary>
    private string Caption(DockSettings s)
    {
        var parts = new List<string>
        {
            UiText.Get(s.Edge switch { DockEdge.Top => "PreviewEdgeTop", DockEdge.Left => "PreviewEdgeLeft", DockEdge.Right => "PreviewEdgeRight", _ => "PreviewEdgeBottom" }),
            UiText.Get(s.WidgetPlacement switch { WidgetPlacement.DockLeft => "PreviewWidgetsLeft", WidgetPlacement.DockRight => "PreviewWidgetsRight", _ => "PreviewWidgetsTop" }),
            s.Magnify && s.AnimationsEnabled
                ? UiText.Format("PreviewMagnifyOn", (int)Math.Round(Math.Clamp(s.MagnifyScale, 1.1, 2.2) * 100))
                : UiText.Get("PreviewMagnifyOff"),
            UiText.Get(s.AutoHide switch { AutoHideMode.Always => "PreviewHideAlways", AutoHideMode.Smart => "PreviewHideSmart", _ => "PreviewHideNever" })
        };
        return string.Join("  ·  ", parts) + "\n" + UiText.Get("PreviewTryHint");
    }

    // ---- Pieces --------------------------------------------------------------------------------

    private static Brush DockBrush(DockSettings s, ThemeStyle look, bool light)
    {
        var alpha = (byte)Math.Round(Math.Clamp(s.SurfaceOpacity, 0.3, 1) * 255);
        Color top, bottom;
        if (look.Id == ThemeStyles.Glass)
        {
            top = light ? Color.FromRgb(0xF6, 0xF6, 0xF8) : Color.FromRgb(0x2A, 0x2A, 0x30);
            bottom = light ? Color.FromRgb(0xE8, 0xE8, 0xEC) : Color.FromRgb(0x1C, 0x1C, 0x20);
        }
        else
        {
            top = Hex(look.DockTop).Color;
            bottom = Hex(look.DockBottom).Color;
        }
        top.A = bottom.A = alpha;
        return new LinearGradientBrush(top, bottom, 90);
    }

    private static Brush Edge(ThemeStyle look, bool light) =>
        look.Id == ThemeStyles.Glass ? Hex(light ? "#26000000" : "#33FFFFFF") : Hex(look.Edge);

    private static BitmapImage Picture(string name)
    {
        if (!Images.TryGetValue(name, out var img))
            Images[name] = img = new BitmapImage(new Uri($"pack://application:,,,/Assets/Icons/{name}.png"));
        return img;
    }

    /// <summary>A glossy app tile: the bundled picture, or a coloured tile with a glyph, lit from above with a bevel.</summary>
    private static Border Icon(double size, string from, string? to, string glyph, string? image)
    {
        var radius = size * 0.24;
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), ClipToBounds = true };
        var grid = new Grid();
        if (image is not null)
        {
            grid.Children.Add(new Image { Source = Picture(image), Stretch = Stretch.UniformToFill });
        }
        else
        {
            var a = Hex(from).Color;
            var b = to is null ? Color.FromRgb((byte)(a.R * 0.55), (byte)(a.G * 0.55), (byte)(a.B * 0.55)) : Hex(to).Color;
            var top = to is null ? Color.FromRgb((byte)Math.Min(255, a.R + 50), (byte)Math.Min(255, a.G + 50), (byte)Math.Min(255, a.B + 50)) : a;
            tile.Background = new LinearGradientBrush(top, b, 90);
            grid.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = IconFont, FontSize = size * 0.52, Foreground = Hex("#F2FFFFFF"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.35, BlurRadius = 2, ShadowDepth = 1, Direction = 270 }
            });
        }
        // Gloss on the upper half and a bevel edge give the tile its thickness.
        grid.Children.Add(new Border
        {
            Height = size * 0.5, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            CornerRadius = new CornerRadius(radius, radius, size * 0.5, size * 0.5),
            Background = new LinearGradientBrush(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0x08, 255, 255, 255), 90)
        });
        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(radius), IsHitTestVisible = false, BorderThickness = new Thickness(1),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0x30, 0, 0, 0), 90)
        });
        tile.Child = grid;
        return tile;
    }

    private static FrameworkElement Widget(double w, double h, int index, Brush fill, Brush text)
    {
        var tile = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(7), Background = fill, BorderThickness = new Thickness(1), BorderBrush = Hex("#22FFFFFF") };
        // What is in it: the time, the weather, the battery, then little icons.
        var label = WidgetTexts[index % WidgetTexts.Length];
        var glyph = label.Length == 1;
        tile.Child = new TextBlock
        {
            Text = label, Foreground = text, FontSize = glyph ? Math.Min(w, h) * 0.5 : h * 0.42, FontWeight = glyph ? FontWeights.Normal : FontWeights.SemiBold,
            FontFamily = glyph ? IconFont : new FontFamily("Segoe UI Variable, Segoe UI"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.9
        };
        return tile;
    }

    private void AddWidget(double x, double y, double w, double h, int index, Brush fill, Brush text)
    {
        var widget = Widget(w, h, index, fill, text);
        Canvas.SetLeft(widget, x);
        Canvas.SetTop(widget, y);
        _canvas.Children.Add(widget);
    }

    private void AddRect(double x, double y, double w, double h, double radius, Brush fill, Brush? stroke)
    {
        var rect = new Rectangle { Width = w, Height = h, RadiusX = radius, RadiusY = radius, Fill = fill };
        if (stroke is not null)
        {
            rect.Stroke = stroke;
            rect.StrokeThickness = 1;
        }
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        _canvas.Children.Add(rect);
    }

    private static SolidColorBrush Hex(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
