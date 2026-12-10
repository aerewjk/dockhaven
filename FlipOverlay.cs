using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Shows the open windows on the monitor with the mouse, over a dimmed backdrop.
/// </summary>
internal sealed class FlipOverlay : Window
{
    private const double CardHeight = 1.35;
    private sealed class Card
    {
        public required AltTabSwitcher.Entry Entry;
        public required GeometryModel3D Model;
        public readonly ScaleTransform3D Scale = new();
        public readonly AxisAngleRotation3D Yaw = new(new Vector3D(0, 1, 0), 0);
        public readonly TranslateTransform3D Move = new();
        public BitmapSource? Shown;
    }

    /// <summary>Program icons for the cards without a picture, by program path (loaded once).</summary>
    private static readonly Dictionary<string, BitmapSource?> Icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Card> _cards = [];
    private readonly AltTabGrid? _grid;
    internal int PreviewCount => _grid?.PreviewCount ?? _cards.Count(card => card.Shown is not null);
    private readonly string _style;
    private readonly Viewport3D _view = new() { ClipToBounds = false };
    private readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 900 };
    private readonly TextBlock _app = new() { FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Action<int> _pick;
    private readonly Action<AltTabSwitcher.Entry> _close;
    private double _pos, _target;
    private DateTime _last = DateTime.Now;
    internal Action<int>? Scroll { get; init; }

    internal FlipOverlay(List<AltTabSwitcher.Entry> items, string style, int selected, Action<int> pick, Action<AltTabSwitcher.Entry> close)
    {
        _style = style;
        _pick = pick;
        _close = close;
        _pos = _target = selected;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0xB8, 6, 8, 14));
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "Dockhaven Switcher";
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SourceInitialized += (_, _) => Cover();
        MouseWheel += (_, e) => Scroll?.Invoke(e.Delta > 0 ? -1 : 1);
        Closed += (_, _) => CompositionTarget.Rendering -= Frame;

        if (style == "grid")
        {
            Title = UiText.Get("AltTabGrid");
            _grid = new AltTabGrid(items, selected, pick, close, by => Scroll?.Invoke(by));
            Content = _grid;
            Loaded += (_, _) => CompositionTarget.Rendering += Frame;
            return;
        }

        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Colors.White));
        foreach (var entry in items)
        {
            var card = Build(entry);
            _cards.Add(card);
            group.Children.Add(card.Model);
        }
        RenderOptions.SetBitmapScalingMode(_view, BitmapScalingMode.HighQuality);
        _view.Camera = new PerspectiveCamera(new Point3D(0, 0.25, 4.6), new Vector3D(0, -0.06, -1), new Vector3D(0, 1, 0), 45);
        _view.Children.Add(new ModelVisual3D { Content = group });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 70), IsHitTestVisible = false };
        labels.Children.Add(_title);
        labels.Children.Add(_app);
        var grid = new Grid();
        grid.Children.Add(_view);
        grid.Children.Add(labels);
        Content = grid;

        MouseLeftButtonUp += (_, e) => { if (Hit(e.GetPosition(_view)) is { } index) _pick(index); };
        MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && Hit(e.GetPosition(_view)) is { } index) _close(_cards[index].Entry); };
        Loaded += (_, _) =>
        {
            CompositionTarget.Rendering += Frame;
            // Icons load after the first frame, one card at a time, so opening never waits for them.
            foreach (var card in _cards)
                if (card.Entry.Path is { } path && !Icons.ContainsKey(path))
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        GetIcon(path);
                        if (card.Shown is null) card.Model.Material = card.Model.BackMaterial = new DiffuseMaterial(Placeholder(card.Entry));
                    });
        };
    }

    internal static BitmapSource? GetIcon(string path)
    {
        if (!Icons.TryGetValue(path, out var icon)) Icons[path] = icon = ApplicationIconProvider.GetForFile(path);
        return icon;
    }

    /// <summary>Covers the monitor under the mouse without taking focus.</summary>
    internal static bool TestNoCover;

    private void Cover()
    {
        if (TestNoCover) return;
        var handle = new WindowInteropHelper(this).Handle;
        N.SetWindowLong(handle, -20, N.GetWindowLong(handle, -20) | 0x08000000 | 0x80);
        N.GetCursorPos(out var cursor);
        var info = new N.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<N.MonitorInfo>() };
        if (!N.GetMonitorInfo(N.MonitorFromPoint(cursor, 2), ref info)) return;
        var area = _grid is null ? info.Monitor : info.Work;
        N.SetWindowPos(handle, -1, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0x10 /* no activate */);
    }

    internal void MoveTo(int index)
    {
        _target = index;
        _grid?.MoveTo(index);
    }

    internal int VerticalStep(int direction) => _grid?.VerticalStep(direction) ?? direction;

    private static Card Build(AltTabSwitcher.Entry entry)
    {
        var aspect = Aspect(entry);
        var picture = entry.Picture;
        Brush brush = picture is not null ? Picture(picture) : Placeholder(entry);
        var w = aspect / 2;
        var mesh = new MeshGeometry3D
        {
            Positions = [new Point3D(-w, -0.5, 0), new Point3D(w, -0.5, 0), new Point3D(w, 0.5, 0), new Point3D(-w, 0.5, 0)],
            TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)],
            TriangleIndices = [0, 1, 2, 0, 2, 3]
        };
        var material = new DiffuseMaterial(brush); // the far side of the ring shows the window mirrored
        var card = new Card { Entry = entry, Shown = picture, Model = new GeometryModel3D(mesh, material) { BackMaterial = material } };
        var transform = new Transform3DGroup();
        transform.Children.Add(card.Scale);
        transform.Children.Add(new RotateTransform3D(card.Yaw));
        transform.Children.Add(card.Move);
        card.Model.Transform = transform;
        return card;
    }

    private static double Aspect(AltTabSwitcher.Entry entry) => Math.Clamp((double)entry.Width / entry.Height, 0.6, 2.6);

    /// <summary>The window's picture, sampled with mipmaps so it stays sharp at every card size.</summary>
    private static ImageBrush Picture(BitmapSource picture)
    {
        var brush = new ImageBrush(picture) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    /// <summary>Minimized without a saved picture, or not copyable: the program's large icon and the window title.</summary>
    private static VisualBrush Placeholder(AltTabSwitcher.Entry entry)
    {
        const double width = 960;
        var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (entry.Path is { } path && Icons.GetValueOrDefault(path) is { } icon)
            content.Children.Add(new Image { Source = icon, Width = 192, Height = 192, Margin = new Thickness(0, 0, 0, 28) });
        content.Children.Add(new TextBlock
        {
            Text = entry.Title, Foreground = Brushes.White, FontSize = 40, MaxWidth = width - 120,
            TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center
        });
        var card = new Border { Width = width, Height = width / Aspect(entry), Background = new SolidColorBrush(Color.FromRgb(0x24, 0x27, 0x33)), Child = content };
        RenderOptions.SetBitmapScalingMode(card, BitmapScalingMode.HighQuality);
        card.Measure(new Size(card.Width, card.Height)); // not in a window, so lay it out by hand
        card.Arrange(new Rect(0, 0, card.Width, card.Height));
        var brush = new VisualBrush(card);
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        return brush;
    }

    private int? Hit(Point at)
    {
        int? found = null;
        VisualTreeHelper.HitTest(_view, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult mesh)
            {
                var index = _cards.FindIndex(c => ReferenceEquals(c.Model, mesh.ModelHit));
                if (index >= 0) { found = index; return HitTestResultBehavior.Stop; }
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(at));
        return found;
    }

    // ---- Movement ------------------------------------------------------------------------------

    private void Frame(object? sender, EventArgs e)
    {
        if (_grid is not null)
        {
            _grid.RefreshPreviews();
            return;
        }

        var now = DateTime.Now;
        var dt = Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        _pos += (_target - _pos) * (1 - Math.Exp(-dt * 11)); // ease toward the chosen window
        var n = _cards.Count;
        for (var i = 0; i < n; i++)
        {
            var card = _cards[i];
            if (card.Entry.Picture is { } picture && picture != card.Shown)
            {
                card.Shown = picture; // a fresh copy replaces the saved one
                card.Model.Material = card.Model.BackMaterial = new DiffuseMaterial(Picture(picture));
            }
            Place(card, i, n);
        }
        var chosen = _cards[(((int)Math.Round(_target) % n) + n) % n].Entry;
        _title.Text = chosen.Title;
        _app.Text = chosen.Process;
    }

    private void Place(Card card, int i, int n)
    {
        double rel = ((i - _pos) % n + n) % n; // 0..n
        double x, y = 0, z, yaw, scale = CardHeight;
        switch (_style)
        {
            case "cover":
            {
                if (rel > n / 2.0) rel -= n;
                var s = Math.Clamp(rel, -1, 1);
                x = s * 2.2 + (rel - s) * 0.55;
                z = -Math.Abs(s) * 0.9 - (Math.Abs(rel) - Math.Abs(s)) * 0.12 + (1 - Math.Abs(s)) * 0.5;
                yaw = -s * 62;
                if (Math.Abs(rel) > 5) scale = 0;
                break;
            }
            case "carousel":
            {
                if (rel > n / 2.0) rel -= n;
                var angle = rel * 2 * Math.PI / n;
                var radius = Math.Max(1.8, n * 0.3);
                x = Math.Sin(angle) * radius;
                z = (Math.Cos(angle) - 1) * radius;
                yaw = angle * 180 / Math.PI;
                scale = CardHeight * 0.85;
                break;
            }
            default: // Flip 3D: a stack that recedes up and to the right; the one in front leaves to the left
            {
                if (rel > n - 1) rel -= n;
                if (rel < 0) { x = rel * 4.5 - 0.6; y = 0; z = 0.6; yaw = -34; }
                else { x = -1.2 + rel * 0.5; y = -0.1 + rel * 0.15; z = -rel * 0.95 + 0.3; yaw = -34; scale = CardHeight * 0.92; }
                if (rel > 6) scale = 0;
                break;
            }
        }
        card.Scale.ScaleX = card.Scale.ScaleY = card.Scale.ScaleZ = Math.Max(0.0001, scale);
        card.Yaw.Angle = yaw;
        card.Move.OffsetX = x;
        card.Move.OffsetY = y;
        card.Move.OffsetZ = z;
    }
}
