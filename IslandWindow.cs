using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;
using Windows.Media.Control;

namespace Dockhaven;

/// <summary>
/// A black pill at the top centre of the primary screen, like the Mac menu bar's island: the clock, what is playing,
/// the notification bell and the battery. Pointing at it (or clicking it) opens a panel with the player controls, the
/// volume and the notifications. Built in, no other program needed.
/// </summary>
public sealed class IslandWindow : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private readonly App _app = (App)Application.Current;
    private readonly TextBlock _time = Label(15, FontWeights.SemiBold);
    private readonly TextBlock _song = Label(12.5, FontWeights.Normal);
    private readonly TextBlock _battery = Label(12.5, FontWeights.Normal);
    private readonly TextBlock _now = Label(13, FontWeights.SemiBold);
    private readonly TextBlock _date = Label(12, FontWeights.Normal);
    private readonly TextBlock _play = Glyph("", 16);
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, Width = 190, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly Grid _bell;
    private readonly StackPanel _detail = new() { Margin = new Thickness(0, 10, 0, 2), Visibility = Visibility.Collapsed };
    private readonly Border _pill;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _open, _wantOpen, _settingVolume, _dragging;
    private DateTime _lastBattery;

    public IslandWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        Title = "Dockhaven Island";
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Top = 4;

        var (bell, badge, count) = NotificationList.Bell(18, Glyph("", 15));
        _bell = bell;
        _badge = badge;
        _badgeText = count;
        _bell.Cursor = Cursors.Hand;

        var header = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _song.MaxWidth = 170;
        _song.TextTrimming = TextTrimming.CharacterEllipsis;
        _song.Margin = new Thickness(12, 0, 0, 0);
        _bell.Margin = new Thickness(12, 0, 0, 0);
        _battery.Margin = new Thickness(12, 0, 0, 0);
        foreach (UIElement item in new UIElement[] { _time, _song, _bell, _battery }) header.Children.Add(item);

        // Open panel: the player, the volume, the date.
        _now.TextTrimming = TextTrimming.CharacterEllipsis;
        _now.MaxWidth = 300;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(Button("", () => Media(s => s.TrySkipPreviousAsync())));
        buttons.Children.Add(Button(_play, () => Media(s => s.TryTogglePlayPauseAsync())));
        buttons.Children.Add(Button("", () => Media(s => s.TrySkipNextAsync())));
        var volumeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        volumeRow.Children.Add(Glyph("", 15));
        volumeRow.Children.Add(new Border { Width = 8 });
        volumeRow.Children.Add(_volume);
        _volume.PreviewMouseLeftButtonDown += (_, _) => _dragging = true;
        _volume.PreviewMouseLeftButtonUp += (_, _) => _dragging = false;
        _volume.ValueChanged += (_, e) =>
        {
            if (_settingVolume) return;
            var level = (float)(e.NewValue / 100);
            _ = Task.Run(() => { using var endpoint = new AudioEndpoint(); endpoint.SetVolume(level); });
        };
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        _date.Margin = new Thickness(0, 10, 0, 0);
        _date.Opacity = 0.65;
        _now.HorizontalAlignment = HorizontalAlignment.Center;
        _detail.Children.Add(_now);
        _detail.Children.Add(buttons);
        _detail.Children.Add(volumeRow);
        _detail.Children.Add(_date);

        var stack = new StackPanel { MinWidth = 200 };
        stack.Children.Add(header);
        stack.Children.Add(_detail);
        _pill = new Border
        {
            Margin = new Thickness(16, 2, 16, 18),
            Padding = new Thickness(18, 7, 18, 7),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0B, 0x0B, 0x0E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = stack,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.45, RenderingBias = RenderingBias.Performance }
        };
        Content = _pill;
        _bell.MouseLeftButtonUp += (_, e) => { e.Handled = true; NotificationCenter.Shared.ToggleFrom(_pill); };
        Foreground = Brushes.White;

        _pill.MouseEnter += (_, _) => { _wantOpen = true; _hover.Start(); };
        _pill.MouseLeave += (_, _) => { _wantOpen = false; _hover.Interval = TimeSpan.FromMilliseconds(650); _hover.Start(); };
        _pill.MouseLeftButtonUp += (_, _) => { _wantOpen = !_open; _hover.Interval = TimeSpan.FromMilliseconds(1); _hover.Start(); };
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            _hover.Interval = TimeSpan.FromMilliseconds(220);
            if (_wantOpen != _open && !(_dragging && !_wantOpen)) SetOpen(_wantOpen);
        };
        _tick.Tick += (_, _) => Update();
        SizeChanged += (_, _) => Center();
        SourceInitialized += (_, _) => NoActivate();
        Loaded += (_, _) => { Update(); _tick.Start(); StartMedia(); NotificationFeed.Shared.Changed += Bell; Bell(); };
        Closed += (_, _) =>
        {
            _tick.Stop();
            NotificationFeed.Shared.Changed -= Bell;
            Detach();
        };
    }

    private static TextBlock Label(double size, FontWeight weight) => new()
    { FontSize = size, FontWeight = weight, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Glyph(string text, double size) => new()
    { Text = text, FontFamily = Icons, FontSize = size, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    private static Border Button(string glyph, Action click) => Button(Glyph(glyph, 16), click);

    private static Border Button(UIElement content, Action click)
    {
        var button = new Border
        {
            Width = 44, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(3, 0, 3, 0), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)), Child = content
        };
        button.MouseEnter += (_, _) => button.Background = new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255));
        button.MouseLeave += (_, _) => button.Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return button;
    }

    private void Center()
    {
        var area = SystemParameters.WorkArea;
        Left = SystemParameters.PrimaryScreenWidth / 2 - ActualWidth / 2;
    }

    // Keep the click from taking focus away from the app being used.
    private void NoActivate()
    {
        var handle = new WindowInteropHelper(this).Handle;
        const int style = -20, noActivate = 0x08000000, toolWindow = 0x80;
        SetWindowLong(handle, style, GetWindowLong(handle, style) | noActivate | toolWindow);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);

    private void SetOpen(bool open)
    {
        _open = open;
        _detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            _detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            _ = ReadVolume();
            _ = Refresh();
        }
    }

    private async Task ReadVolume()
    {
        var state = await AudioEndpoint.ReadInBackgroundAsync();
        if (state is null || _dragging) return;
        _settingVolume = true;
        _volume.Value = state.Muted ? 0 : state.Volume * 100;
        _settingVolume = false;
    }

    private void Update()
    {
        var now = DateTime.Now;
        _time.Text = now.ToString(_app.Prefs.Hour12 ? "h:mm tt" : "HH:mm", CultureInfo.CurrentCulture);
        if (_open) _date.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        if ((now - _lastBattery).TotalSeconds < 30) return;
        _lastBattery = now;
        var battery = BatteryStatus.Read();
        _battery.Visibility = battery is null ? Visibility.Collapsed : Visibility.Visible;
        if (battery is not null) _battery.Text = (battery.Charging ? "⚡ " : "") + battery.Percent + "%";
    }

    private void Bell() => NotificationList.SetBadge(_badge, _badgeText, NotificationFeed.Shared.UnreadCount);

    // ---- What is playing ---------------------------------------------------------------------

    private async void StartMedia()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => Dispatcher.BeginInvoke(Attach);
            Attach();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { _song.Text = ""; }
    }

    private void Attach()
    {
        Detach();
        _session = _manager?.GetCurrentSession();
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += Changed;
            _session.PlaybackInfoChanged += Changed;
        }
        _ = Refresh();
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= Changed;
        _session.PlaybackInfoChanged -= Changed;
        _session = null;
    }

    private void Changed(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(() => _ = Refresh());

    private async Task Refresh()
    {
        var session = _session;
        if (session is null) { Show("", UiNothing()); return; }
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            var playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var title = string.IsNullOrWhiteSpace(props.Title) ? UiNothing() : props.Title + (string.IsNullOrWhiteSpace(props.Artist) ? "" : " · " + props.Artist);
            _play.Text = playing ? "" : "";
            Show(playing && !string.IsNullOrWhiteSpace(props.Title) ? "♪ " + props.Title : "", title);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { Show("", UiNothing()); }
    }

    private string UiNothing() => _app.T("Nothing playing", "لا شيء قيد التشغيل");

    private void Show(string pill, string panel)
    {
        _song.Text = pill;
        _song.Visibility = pill.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _now.Text = panel;
    }

    private async void Media(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (_session is not null) await command(_session); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }
}
