using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed partial class DockWindow : Window
{
    private static readonly Brush Panel = ColorBrush("#F2202531");
    private static readonly Brush Stroke = ColorBrush("#FF4F5B6D");
    private static readonly Brush Active = ColorBrush("#FF7CCEFF");
    private static readonly Brush Positive = ColorBrush("#FF66EEA3");
    private static readonly FontFamily Latin = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Inter");
    internal static readonly FontFamily Arabic = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Noto Sans Arabic");
    private readonly App _app;
    private readonly Grid _root = new() { ClipToBounds = true };
    private readonly Border _panel = new() { CornerRadius = new(17), BorderThickness = new(0.5), BorderBrush = Stroke, Background = Panel };
    private readonly Border _grip = new() { Background = Active, CornerRadius = new(3), Width = 40, Height = 4, Visibility = Visibility.Collapsed };
    private readonly EffectsLayer _effects = new();
    private readonly StackPanel _items = new();
    private readonly ScrollViewer _scroll = new() { Focusable = false };
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private readonly List<(Pin App, Button Button, Border Indicator)> _buttons = [];
    private (Pin App, bool Pinned)[] _entries = [];
    private HwndSource? _source;
    private bool _collapsed;
    private bool _usingKeyboard;
    private bool _laidOut;
    private bool _frost;
    private bool _strongGlass;
    private int _itemSize;
    private int _baseButtons;
    private bool _showNetwork;
    private bool _arabic;
    private TextBlock? _network;
    private ContextMenu? _openMenu;
    private nint _pressedForeground;

    internal Display Display { get; set; }
    private Preferences Prefs => _app.Prefs;
    private MonitorDock? Profile => Prefs.MonitorDocks.GetValueOrDefault(Display.Key);
    private Edge DockEdge => Profile?.Edge is { } edge && Enum.IsDefined(edge) ? edge : Prefs.Edge;
    private int IconSize => Math.Clamp(Profile?.Size ?? Prefs.Size, 26, 70);
    private List<Pin> DockPins => Profile?.Pins ?? Prefs.Pins;
    private bool Vertical => DockEdge is Edge.Left or Edge.Right;

    internal DockWindow(App app, Display display)
    {
        _app = app;
        Display = display;
        Title = "Dockhaven";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        Foreground = Brushes.White;
        Width = Height = 64;
        GpuTransparency.Prepare(this);
        _scroll.Content = _items;
        _scroll.Padding = new(5);
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            var group = _buttons.FirstOrDefault(item => item.Button.IsMouseOver);
            if (group.App is not null && WindowPlacement.Cycle(Windows(group.App), _app.LastForeground, e.Delta))
            {
                e.Handled = true;
                return;
            }
            if (Vertical || _scroll.ScrollableWidth <= 0) return;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta / 3d);
            e.Handled = true;
        };
        _scroll.PreviewMouseLeftButtonDown += (_, _) => _pressedForeground = _app.LastForeground;
        _root.Children.Add(_panel);
        _root.Children.Add(_effects);
        _root.Children.Add(_scroll);
        _root.Children.Add(_grip);
        Content = _root;
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!IsMouseOver && _openMenu?.IsOpen != true && !(_usingKeyboard && IsActive && IsKeyboardFocusWithin)) SetCollapsed(Prefs.AutoHide);
        };
        MouseEnter += (_, _) => { _hideTimer.Stop(); SetCollapsed(false); };
        MouseLeave += (_, _) => StartHide();
        PreviewKeyDown += (_, _) => _usingKeyboard = true;
        PreviewMouseDown += (_, _) => _usingKeyboard = false;
        Deactivated += (_, _) => { _usingKeyboard = false; StartHide(); };
        IsKeyboardFocusWithinChanged += (_, _) => StartHide();
        _app.Internet.Changed += UpdateNetwork;
        AllowDrop = true;
        Drop += OnDrop;
        ContextMenu = new();
        ContextMenuOpening += (_, _) => BuildMenu();
        Closed += (_, _) => { _hideTimer.Stop(); _app.Internet.Changed -= UpdateNetwork; };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = HwndSource.FromHwnd(Displays.Handle(this))!;
        _source.AddHook(Message);
        Loaded += (_, _) => GpuTransparency.Apply(this);
    }

    private nint Message(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x02E0 or 0x007E or 0x001A) _app.QueueDisplays();
        return 0;
    }

    internal void ApplyOptions()
    {
        FontFamily = Prefs.Arabic ? Arabic : Latin;
        _items.FlowDirection = Prefs.Arabic && !Vertical ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _items.Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal;
        var thickness = IconSize + 12d;
        _scroll.HorizontalScrollBarVisibility = Vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        _scroll.VerticalScrollBarVisibility = Vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        _grip.Width = Vertical ? 4 : thickness;
        _grip.Height = Vertical ? thickness : 4;
        if (!Prefs.AutoHide) SetCollapsed(false);
        else StartHide();
        RefreshItems();
        UpdateEffect();
        Reposition();
    }

    internal void Reposition()
    {
        if (_source is null) return;
        var hwnd = _source.Handle;
        Displays.MoveToDisplay(hwnd, Display);
        var scale = Math.Max(96u, Displays.MonitorDpi(Display, hwnd)) / 96d;
        var length = _collapsed ? 66 : Math.Max(126, _entries.Length * IconSize + _baseButtons * IconSize + (_showNetwork ? 56 : 0) + 12);
        var depth = _collapsed ? 8 : IconSize + 12;
        var rect = Displays.Place(Display.Work, DockEdge, scale, length, depth);
        if (_laidOut && Displays.Bounds(hwnd) == rect) return;
        Displays.Move(hwnd, rect);
        _laidOut = true;
    }

    private void StartHide()
    {
        if (Prefs.AutoHide && !_collapsed && !IsMouseOver && _openMenu?.IsOpen != true) _hideTimer.Start();
    }

    private void SetCollapsed(bool collapse)
    {
        if (_collapsed == collapse) return;
        _collapsed = collapse;
        _panel.Visibility = _scroll.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        _grip.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
        UpdateEffect();
        Reposition();
    }

    internal void RefreshGlass() { if (Prefs.Glass) UpdateEffect(); }

    private void UpdateEffect()
    {
        _effects.SetKind(Prefs.Effects, !_collapsed && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
        var frost = !SystemParameters.HighContrast && !_collapsed && Prefs.Glass;
        var strongGlass = frost && WindowPlacement.IsZoomed(_app.LastForeground)
            && Displays.MonitorFromWindow(_app.LastForeground, 0) == Display.Handle;
        if (frost != _frost || strongGlass != _strongGlass)
        {
            if (!frost) GpuTransparency.Unfrost(this);
            _frost = frost;
            _strongGlass = strongGlass;
            _panel.Background = frost && GpuTransparency.Frost(this, Color.FromArgb(strongGlass ? (byte)185 : (byte)108, 27, 34, 46))
                ? ColorBrush(strongGlass ? "#50202531" : "#20202531") : Panel;
        }
        if (SystemParameters.HighContrast)
        {
            _panel.Background = SystemColors.WindowBrush;
            _panel.BorderBrush = SystemColors.WindowTextBrush;
            Foreground = SystemColors.WindowTextBrush;
        }
        else
        {
            _panel.BorderBrush = Stroke;
            Foreground = Brushes.White;
            if (!frost) _panel.Background = Panel;
        }
    }

    private IEnumerable<TrackedWindow> Windows(Pin pin) => _app.Tracker.Snapshot.Where(w => w.MatchesTarget(pin.Target) || SameApp(pin.Target, w.ExecutablePath));
    private static bool SameApp(string a, string? b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(a);
        return b is not null && (name.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) &&
            name.Equals(Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
    }

    internal void RefreshItems()
    {
        var entries = DockPins.Select(p => (App: p, Pinned: true));
        if (Prefs.RunningApps && Profile?.PinsOnly != true)
            entries = entries.Concat(_app.Tracker.Snapshot
                .Where(window => !DockPins.Any(pin => window.MatchesTarget(pin.Target) || SameApp(pin.Target, window.ExecutablePath)))
                .Select(w => w.ExecutablePath)
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(target => (new Pin(Path.GetFileNameWithoutExtension(target), target), false)));
        var next = entries.ToArray();
        if (!_entries.SequenceEqual(next) || _itemSize != IconSize || _baseButtons == 0 || _showNetwork != Prefs.Internet || _arabic != Prefs.Arabic)
        {
            _entries = next;
            _itemSize = IconSize;
            _showNetwork = Prefs.Internet;
            _arabic = Prefs.Arabic;
            RebuildButtons();
            Reposition();
        }
        foreach (var (pin, _, indicator) in _buttons)
            indicator.Opacity = Windows(pin).Any() ? 1 : 0;
    }

    private void RebuildButtons()
    {
        _items.Children.Clear();
        _buttons.Clear();
        _network = null;
        _baseButtons = 2;
        _items.Children.Add(PictureButton(BrandIcons.Start, _app.T("Open app launcher", "فتح مشغّل التطبيقات"), (_, _) => OpenStart()));
        foreach (var (pin, pinned) in _entries)
        {
            var button = ActionButton("\uECAA", Label(pin), (_, _) => InvokeApp(pin));
            var layer = new Grid();
            if (Icons.Get(pin.Target) is { } icon)
                layer.Children.Add(new Image { Source = icon, Width = IconSize * .61, Height = IconSize * .61 });
            else
                layer.Children.Add(new TextBlock { Text = Label(pin)[..1].ToUpperInvariant(), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var dot = new Border { Width = 10, Height = 3, CornerRadius = new(2), Background = Active, VerticalAlignment = VerticalAlignment.Bottom };
            layer.Children.Add(dot);
            button.Content = layer;
            button.ContextMenu = new();
            button.ContextMenuOpening += (_, _) => BuildAppMenu(button.ContextMenu, pin, pinned);
            AutomationProperties.SetName(button, Label(pin));
            _buttons.Add((pin, button, dot));
            _items.Children.Add(button);
        }
        if (Prefs.Internet)
        {
            _network = new() { FlowDirection = FlowDirection.LeftToRight, FontSize = 11 };
            var network = ActionButton("", _app.T("Internet latency", "زمن استجابة الإنترنت"), (_, _) => _app.Internet.Refresh());
            network.Width = 56;
            if (Vertical) network.Width = IconSize;
            else network.MinWidth = 56;
            network.Content = _network;
            _items.Children.Add(network);
            UpdateNetwork();
        }
        var settings = PictureButton(BrandIcons.Settings, _app.T("Settings", "الإعدادات"), (_, _) => _app.ShowSettings());
        settings.ContextMenu = ContextMenu;
        _items.Children.Add(settings);
    }

    private string Label(Pin pin) => pin.Name switch
    {
        "File Explorer" => _app.T(pin.Name, "مستكشف الملفات"),
        "Notepad" => _app.T(pin.Name, "المفكرة"),
        _ => pin.Name
    };

    private Button ActionButton(string glyph, string label, RoutedEventHandler click)
    {
        var button = new Button
        {
            Width = IconSize, Height = IconSize, ToolTip = label, Cursor = Cursors.Hand,
            Style = (Style)_app.FindResource("CompactDockButton"), Padding = new(3),
            Content = new TextBlock { Text = glyph, FontFamily = new("Segoe MDL2 Assets"), FontSize = IconSize * .42 },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    /// <summary>A dock button showing a picture. The picture is never mirrored, also in the right-to-left Arabic layout.</summary>
    private Button PictureButton(ImageSource picture, string label, RoutedEventHandler click)
    {
        var button = ActionButton("", label, click);
        button.Content = new Image { Source = picture, Width = IconSize * .61, Height = IconSize * .61, FlowDirection = FlowDirection.LeftToRight };
        return button;
    }

    private void UpdateNetwork()
    {
        if (_network is null) return;
        _network.Text = _app.Internet.Value > 0 ? $"{_app.Internet.Value} ms" : "0 ms";
        _network.Foreground = _app.Internet.Value > 0 && !SystemParameters.HighContrast ? Positive : Foreground;
    }

    private void InvokeApp(Pin pin)
    {
        var foreground = _pressedForeground;
        _pressedForeground = 0;
        var windows = Windows(pin).ToArray();
        var window = windows.FirstOrDefault(w => w.Handle == foreground) ?? windows.FirstOrDefault();
        if (window is null) { Launch(pin.Target); return; }
        var animate = Prefs.Genie && SystemParameters.ClientAreaAnimation;
        if (animate && !NativeWindowTracker.IsElevated(window.Handle) && GetGenieTarget(window.Handle) is { } target)
        {
            if (NativeWindowTracker.GetMinimizeTarget(window.Handle, pin.Target, foreground) is var minimize && minimize != 0
                && _app.Genie.TryMinimize(minimize, target)) return;
            if (NativeWindowTracker.IsMinimized(window.Handle) &&
                _app.Genie.TryRestore(window.Handle, target, NativeWindowTracker.Activate)) return;
        }
        NativeWindowTracker.ToggleActivation(window.Handle, pin.Target, foreground == 0 ? null : foreground);
    }

    internal Rect? GetGenieTarget(nint hwnd)
    {
        if (_collapsed || !IsVisible) return null;
        var path = NativeWindowTracker.ExecutablePathOf(hwnd);
        var button = _buttons.FirstOrDefault(b => SameApp(b.App.Target, path)).Button;
        if (button is null || !button.IsVisible || button.ActualWidth <= 0) return null;
        var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), _scroll);
        if (!new Rect(_scroll.RenderSize).Contains(point)) return null;
        return new Rect(button.PointToScreen(new Point(0, 0)), button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight)));
    }

    internal static Brush ColorBrush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)).GetAsFrozen() as Brush
        ?? Brushes.Transparent;
}
