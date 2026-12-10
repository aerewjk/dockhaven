using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

public partial class StartMenuWindow : Window
{
    internal sealed record Entry(string Name, Action Open, string? Id = null, ImageSource? Icon = null,
        string? Aliases = null, Geometry? Glyph = null, string? Target = null);
    private enum View { Home, All, Recent }
    private const int PinnedColumns = 6, RecommendedCount = 6;
    private Dictionary<string, string> StartPins => ((App)Application.Current).Prefs.StartPins;

    private static readonly List<(string Name, string? Id)> RecentEntries = [];
    private static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim IconLoader = new(1);
    private static StartMenuWindow? _open;
    private readonly FrameworkElement _anchor;
    private readonly Entry[] _favorites;
    private readonly Entry[] _settings;
    private readonly Entry _powerShortcut;
    private readonly DockSettings _options;
    private readonly Edge _edge;
    private readonly Action<string, string>? _pin;
    private readonly Func<string, bool>? _isPinned;
    private Entry[] _apps = [];
    private View _view;
    private ContextMenu? _power;
    private bool _closed, _dismissing;
    private bool? _tiles;

    internal static void Toggle(FrameworkElement anchor, Edge edge, DockSettings options, IEnumerable<Entry> favorites,
        Action<string, string>? pin = null, Func<string, bool>? isPinned = null)
    {
        if (_open is { } previous)
        {
            if (ReferenceEquals(previous._anchor, anchor))
            {
                previous.Dismiss();
                return;
            }
            previous.Close();
        }

        var elapsed = Stopwatch.StartNew();
        var menu = new StartMenuWindow(anchor, edge, options, favorites, pin, isPinned);
        _open = menu;
        menu.Show();
        // WPF can apply its initial size again when showing the HWND on a different-DPI monitor.
        menu.PlaceAtAnchor();
        menu.Activate();
        menu.Search.Focus();
        menu.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render,
            () => Trace.WriteLine($"Start menu first render: {elapsed.Elapsed.TotalMilliseconds:F0} ms."));
        if (DateTime.UtcNow - AppList.CachedAt > TimeSpan.FromMinutes(5)) menu.LoadApps();
    }

    private StartMenuWindow(FrameworkElement anchor, Edge edge, DockSettings options, IEnumerable<Entry> favorites,
        Action<string, string>? pin, Func<string, bool>? isPinned)
    {
        _anchor = anchor;
        _edge = edge;
        _options = options;
        _pin = pin;
        _isPinned = isPinned;
        _favorites = favorites.DistinctBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Entry[] shortcuts =
        [
            Shortcut("StartExplorer", "explorer.exe", "IconFolderOpen", "File Explorer files مستكشف الملفات Dosya Gezgini"),
            Shortcut("StartControlPanel", "control.exe", "IconMonitor", "Control Panel لوحة التحكم Denetim Masası"),
            Shortcut("Settings", "ms-settings:", "IconSettings", "Settings الإعدادات Ayarlar"),
            Shortcut("StartTaskManager", "taskmgr.exe", "IconActivity", "Task Manager إدارة المهام Görev Yöneticisi"),
            Shortcut("StartDownloads", "shell:Downloads", "IconArrowDown", "Downloads التنزيلات İndirilenler")
        ];
        _settings =
        [
            .. shortcuts,
            Shortcut("StartDisplay", "ms-settings:display", "IconMonitor", "screen monitor شاشة دقة"),
            Shortcut("StartNetwork", "ms-settings:network-status", "IconWifi", "internet Wi-Fi wifi واي فاي اتصال"),
            Shortcut("StartBluetooth", "ms-settings:bluetooth", "IconBluetooth", "devices أجهزة بلوتوث"),
            Shortcut("StartSound", "ms-settings:sound", "IconVolume", "audio speakers volume صوت سماعات"),
            Shortcut("StartUpdate", "ms-settings:windowsupdate", "IconRefresh", "update تحديث")
        ];

        InitializeComponent();
        Results.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(Results, source) is not ListBoxItem { Content: Entry entry } row) return;
            OpenAppMenu(entry, row, PlacementMode.MousePoint);
            e.Handled = true;
        };
        _powerShortcut = new Entry(UiText.Get("StartPower"), () => { }, Glyph: (Geometry)FindResource("StartPowerGlyph"));
        Shortcuts.ItemsSource = shortcuts.Append(_powerShortcut).ToArray();
        UserName.Text = Environment.UserName;
        ShowUser();
        GpuTransparency.Prepare(this);
        FlowDirection = UiText.Current.FlowDirection;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            () => { if (!_closed && IsVisible) PlaceAtAnchor(); });

        Search.TextChanged += (_, _) => Refresh();
        Results.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: Entry entry })
                Run(entry);
        };
        Results.SelectionChanged += (_, _) =>
        {
            if (Results.SelectedItem is { } item) Results.ScrollIntoView(item);
        };
        Deactivated += (_, _) =>
        {
            if (_closed || (_anchor.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed)) return;
            // A context menu can take focus while WPF is still opening its native popup.
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (!_closed && !IsActive && _power?.IsOpen != true) Dismiss();
            });
        };
        SetCatalog(AppList.Cached ?? []);
    }

    private void PlaceAtAnchor()
    {
        if (PresentationSource.FromVisual(_anchor) is null) return;
        var hwnd = Displays.Handle(this);
        var a = _anchor.PointToScreen(new Point(0, 0));
        var b = _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight));
        var display = Displays.FromPoint(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        Displays.MoveToDisplay(hwnd, display);
        var scale = Math.Max(96u, Displays.MonitorDpi(display, hwnd)) / 96d;
        var placement = Place(display.Work, new Rect(a, b), _edge, scale);
        Width = placement.Width / scale;
        Height = placement.Height / scale;
        if (Displays.Bounds(hwnd) != placement) Displays.Move(hwnd, placement);
    }

    internal static Int32Rect Place(Int32Rect work, Rect anchor, Edge edge, double scale)
    {
        var gap = (int)Math.Round(8 * scale);
        var width = Math.Min(work.Width, (int)Math.Round(820 * scale));
        // About 82% of the work area, 720 to 1100 DIP, but never more than the screen or the room beside the dock.
        var height = Math.Min(work.Height, Math.Clamp((int)(work.Height * 0.82), (int)Math.Round(720 * scale), (int)Math.Round(1100 * scale)));
        var room = edge switch
        {
            Edge.Bottom => (int)Math.Floor(anchor.Top - gap - work.Y),
            Edge.Top => (int)Math.Floor(work.Y + work.Height - anchor.Bottom - gap),
            _ => 0
        };
        if (room > 0) height = Math.Min(height, room);
        var centerX = (anchor.Left + anchor.Right - width) / 2;
        var centerY = (anchor.Top + anchor.Bottom - height) / 2;
        var x = edge switch { Edge.Left => anchor.Right + gap, Edge.Right => anchor.Left - width - gap, _ => centerX };
        var y = edge switch { Edge.Top => anchor.Bottom + gap, Edge.Bottom => anchor.Top - height - gap, _ => centerY };
        return new Int32Rect(
            Math.Clamp((int)Math.Round(x), work.X, work.X + work.Width - width),
            Math.Clamp((int)Math.Round(y), work.Y, work.Y + work.Height - height),
            width, height);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        PlaceAtAnchor();
        GpuTransparency.Apply(this);
        if (_options.DockGlass && ThemeManager.CurrentStyle == ThemeStyles.Glass && !SystemParameters.HighContrast)
        {
            var tint = ThemeManager.CurrentTheme == AppTheme.Light ? Color.FromArgb(0xC0, 250, 250, 253) : Color.FromArgb(0xAD, 18, 20, 27);
            if (GpuTransparency.Frost(this, tint))
            {
                // Windows draws the frosted window's own rounded edge and shadow, so the card fills it edge to edge.
                Surface.Background = new SolidColorBrush(Color.FromArgb(0x18, tint.R, tint.G, tint.B));
                Surface.BorderThickness = new Thickness(0);
                Surface.CornerRadius = new CornerRadius(8);
                BottomBar.CornerRadius = new CornerRadius(0, 0, 8, 8);
                Shadow.Visibility = Visibility.Collapsed;
                Card.Margin = new Thickness(0);
            }
        }
        if (Animated) Animate(true, null);
    }

    private bool Animated => _options.Animate && SystemParameters.ClientAreaAnimation;

    /// <summary>Fades and slides the card in from the dock side (or back out), with a slight zoom.</summary>
    private void Animate(bool opening, Action? done)
    {
        var horizontal = _edge is Edge.Left or Edge.Right;
        var mirrored = FlowDirection == FlowDirection.RightToLeft; // RTL flips X, so flip it back to keep the dock side
        var toward = _edge is Edge.Bottom or Edge.Right ? 14.0 : -14.0;
        if (horizontal && mirrored) toward = -toward;
        var origin = _edge switch { Edge.Left => new Point(0, 0.5), Edge.Right => new Point(1, 0.5), Edge.Top => new Point(0.5, 0), _ => new Point(0.5, 1) };
        if (mirrored) origin.X = 1 - origin.X;
        var slide = new TranslateTransform();
        var zoom = new ScaleTransform();
        Card.RenderTransformOrigin = origin;
        Card.RenderTransform = new TransformGroup { Children = { zoom, slide } };
        var time = TimeSpan.FromMilliseconds(opening ? 200 : 140);
        var ease = opening ? Motion.Out : Motion.In;
        DoubleAnimation Tween(double from, double to) => new(from, to, time) { EasingFunction = ease };
        var fade = Tween(opening ? 0 : 1, opening ? 1 : 0);
        if (done is not null) fade.Completed += (_, _) => done();
        slide.BeginAnimation(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty, Tween(opening ? toward : 0, opening ? 0 : toward * 0.7));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(opening ? 0.98 : 1, opening ? 1 : 0.98));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(opening ? 0.98 : 1, opening ? 1 : 0.98));
        Card.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Closes the way the user dismisses it (Esc, clicking away, the Start button again): animated when allowed.
    /// Launching and code use <see cref="Window.Close"/>, which closes at once.</summary>
    private void Dismiss()
    {
        if (_closed || _dismissing) return;
        if (!Animated) { Close(); return; }
        _dismissing = true;
        if (ReferenceEquals(_open, this)) _open = null; // a new Start can open while this one fades
        IsHitTestVisible = false;
        if (_power is { IsOpen: true }) _power.IsOpen = false;
        Animate(false, () => { if (!_closed) Close(); });
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _closed = true;
        if (_power is { IsOpen: true }) _power.IsOpen = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (ReferenceEquals(_open, this)) _open = null;
        base.OnClosed(e);
    }

    private async void LoadApps()
    {
        try
        {
            var apps = await AppList.RefreshAsync();
            if (!_closed) SetCatalog(apps);
        }
        catch (Exception ex) { Trace.TraceWarning("Start menu app catalog: {0}", ex.Message); }
    }

    private void SetCatalog(IReadOnlyList<InstalledApp> apps)
    {
        _apps = apps.Select(app => new Entry(app.Name, app.Launch, app.Id, Target: app.PinTarget))
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Refresh();
    }

    private static Entry Shortcut(string name, string target, string glyph, string aliases) =>
        new(UiText.Get(name), () => Ui.Open(target), Aliases: aliases, Glyph: (Geometry)Application.Current.FindResource(glyph),
            Target: target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.Combine(Environment.SystemDirectory, target) : null);

    internal static string SearchForm(string value)
    {
        if (!value.Any(c => c >= '\u0600' && c <= '\u06ff')) return value;
        var result = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c == 'ـ') continue;
            result.Append(c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                >= '٠' and <= '٩' => (char)('0' + c - '٠'),
                >= '۰' and <= '۹' => (char)('0' + c - '۰'),
                _ => c
            });
        }
        return result.ToString();
    }

    internal static int Rank(Entry item, string query)
    {
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        query = SearchForm(query);
        if (query.Length == 0) return -1;
        var name = SearchForm(item.Name);
        if (compare.Compare(name, query, options) == 0) return 0;
        if (compare.IsPrefix(name, query, options)) return 1;
        if (compare.IndexOf(name, query, options) >= 0) return 2;
        return item.Aliases is { } aliases && compare.IndexOf(SearchForm(aliases), query, options) >= 0 ? 3 : -1;
    }

    private void Refresh()
    {
        var query = Search.Text.Trim();
        var searching = query.Length > 0;
        var recent = _options.ShowRecentStartApps
            ? RecentEntries.Select(item => item.Id is { } id
                ? _apps.FirstOrDefault(app => app.Id == id)
                : _favorites.FirstOrDefault(app => app.Name == item.Name)).OfType<Entry>().ToArray()
            : [];
        var home = !searching && _view == View.Home;
        AllApps.Visibility = searching || _view == View.All ? Visibility.Collapsed : Visibility.Visible;
        Back.Visibility = home || searching ? Visibility.Collapsed : Visibility.Visible;
        RecentPanel.Visibility = home && recent.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentApps.Visibility = home && recent.Length > RecommendedCount ? Visibility.Visible : Visibility.Collapsed;
        Recommended.ItemsSource = home ? recent.Take(RecommendedCount).ToArray() : null;
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Section.Text = UiText.Get(searching ? "AppGridSearch" : _view switch
        {
            View.Recent => "StartRecent",
            View.All => "StartAllApps",
            _ => _favorites.Length > 0 ? "StartPinned" : "StartAllApps"
        });
        // Pinned apps are a grid of big icons; search results, all apps and recent apps are a list.
        var tiles = home && _favorites.Length > 0;
        if (tiles != _tiles)
        {
            _tiles = tiles;
            Results.ItemsPanel = (ItemsPanelTemplate)FindResource(tiles ? "TilePanel" : "RowPanel");
            Results.ItemTemplate = (DataTemplate)FindResource(tiles ? "TileTemplate" : "RowTemplate");
        }
        Results.ItemsSource = searching
            ? _settings.Concat(_favorites).Concat(_apps)
                .Select(entry => (Entry: entry, Rank: Rank(entry, query))).Where(hit => hit.Rank >= 0)
                .OrderBy(hit => hit.Rank).Select(hit => hit.Entry).DistinctBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
            : _view == View.Recent ? recent : _view == View.All ? _apps
                : _favorites.Length == 0 ? _apps : _favorites;
        Empty.Visibility = Results.Items.Count == 0 && (searching || AppList.Cached is not null) ? Visibility.Visible : Visibility.Collapsed;
        Results.SelectedIndex = searching && Results.Items.Count > 0 ? 0 : -1;
    }

    private void BrowseApps(object sender, RoutedEventArgs e) { _view = View.All; Refresh(); Search.Focus(); }
    private void BrowseRecent(object sender, RoutedEventArgs e) { _view = View.Recent; Refresh(); Search.Focus(); }
    private void BrowseHome(object sender, RoutedEventArgs e) { _view = View.Home; Refresh(); Search.Focus(); }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            if (Keyboard.FocusedElement is Button { DataContext: Entry shortcut } button &&
                !ReferenceEquals(shortcut, _powerShortcut))
            {
                OpenAppMenu(shortcut, button, PlacementMode.Bottom);
                e.Handled = true;
            }
            else if ((Search.IsKeyboardFocusWithin || Results.IsKeyboardFocusWithin) &&
                Results.SelectedItem is Entry entry &&
                Results.ItemContainerGenerator.ContainerFromItem(entry) is ListBoxItem row)
            {
                OpenAppMenu(entry, row, PlacementMode.Bottom);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (Search.Text.Length > 0) Search.Clear();
            else if (_view != View.Home) { _view = View.Home; Refresh(); Search.Focus(); }
            else Dismiss();
            e.Handled = true;
        }
        else if (Search.IsKeyboardFocusWithin && Results.Items.Count > 0 && (e.Key is Key.Up or Key.Down || (_tiles == true && e.Key is Key.Left or Key.Right)))
        {
            // In the pinned grid the arrows move by tile (Left/Right) and by row (Up/Down); in RTL the grid runs right to left.
            var row = _tiles == true ? PinnedColumns : 1;
            var forward = FlowDirection == FlowDirection.RightToLeft ? Key.Left : Key.Right;
            var step = e.Key switch { Key.Down => row, Key.Up => -row, _ => e.Key == forward ? 1 : -1 };
            Results.SelectedIndex = Results.SelectedIndex < 0 ? 0 : Math.Clamp(Results.SelectedIndex + step, 0, Results.Items.Count - 1);
            e.Handled = true;
        }
        else if ((Search.IsKeyboardFocusWithin || Results.IsKeyboardFocusWithin) && e.Key == Key.Enter
            && (Results.SelectedItem ?? (Results.Items.Count > 0 ? Results.Items[0] : null)) is Entry item)
        {
            Run(item);
            e.Handled = true;
        }
    }

    internal void Run(Entry item, Action? launch = null)
    {
        if (_options.ShowRecentStartApps && (item.Id is not null || _favorites.Contains(item)))
        {
            var recent = (item.Name, item.Id);
            RecentEntries.Remove(recent);
            RecentEntries.Insert(0, recent);
            if (RecentEntries.Count > 12) RecentEntries.RemoveAt(12);
        }
        Close();
        (launch ?? item.Open)();
    }

    internal ContextMenu OpenAppMenu(Entry entry, FrameworkElement anchor, PlacementMode placement)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = placement, FlowDirection = FlowDirection, FontFamily = FontFamily };
        Add("AppGridOpen", () => Run(entry));
        if (entry.Target is { } target && Path.IsPathFullyQualified(target) && File.Exists(target) &&
            target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var app = new InstalledApp(entry.Name, entry.Id ?? "", target);
            Add("AppGridRunAsAdmin", () => Run(entry, app.LaunchAsAdministrator));
            Add("AppGridShowLocation", () => { Close(); app.ShowFileLocation(); });
        }
        if (_pin is { } pin && entry.Target is { } pinTarget)
        {
            var pinned = _isPinned?.Invoke(pinTarget) == true;
            Add(pinned ? "AppGridPinned" : "AppGridPin", () => pin(pinTarget, entry.Name), !pinned);
        }
        if (entry.Id is { } id && StartPins.ContainsKey(id))
        {
            var app = (App)Application.Current;
            var unpin = new MenuItem { Header = app.T("Unpin from Start", "إلغاء التثبيت من ابدأ") };
            unpin.Click += (_, _) => { app.Change(() => StartPins.Remove(id)); Refresh(); };
            menu.Items.Add(unpin);
        }
        OpenContextMenu(menu, anchor);
        return menu;

        void Add(string key, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = UiText.Get(key), IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private void OpenContextMenu(ContextMenu menu, FrameworkElement anchor)
    {
        if (_closed || PresentationSource.FromVisual(anchor) is null) return;
        if (_power is { IsOpen: true }) _power.IsOpen = false;
        _power = menu;
        menu.IsOpen = true;
    }

    private void IconChanged(object sender, RoutedEventArgs e) => LoadIcon((Image)sender);
    private void IconContextChanged(object sender, DependencyPropertyChangedEventArgs e) => LoadIcon((Image)sender);

    private async void LoadIcon(Image image)
    {
        var entry = image.DataContext as Entry;
        image.Source = entry?.Icon;
        if (!image.IsLoaded || entry?.Id is not { } id || image.Source is not null) return;
        // Loaded at the screen's real pixel size so big tiles stay sharp at 150% and up.
        var pixels = (int)Math.Ceiling(image.Width * VisualTreeHelper.GetDpi(image).DpiScaleX);
        var key = $"{id}|{pixels}";
        await IconLoader.WaitAsync();
        try
        {
            if (_closed || !image.IsLoaded || !ReferenceEquals(image.DataContext, entry)) return;
            if (!Icons.TryGetValue(key, out var icon))
            {
                icon = await Task.Run(() => NotificationApps.LoadIcon(id, pixels, exact: true));
                if (Icons.Count >= 160) Icons.Clear();
                Icons[key] = icon;
            }
            if (!_closed && ReferenceEquals(image.DataContext, entry)) image.Source = icon;
        }
        catch (Exception ex) { Trace.TraceWarning("Start menu icon: {0}", ex.Message); }
        finally { IconLoader.Release(); }
    }

    private void OpenShortcut(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var entry = (Entry)button.DataContext;
        if (ReferenceEquals(entry, _powerShortcut)) OpenPower(button);
        else Run(entry);
    }

    private void ShortcutRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { DataContext: Entry entry } button || ReferenceEquals(entry, _powerShortcut)) return;
        OpenAppMenu(entry, button, PlacementMode.MousePoint);
        e.Handled = true;
    }

    private void OpenPower(Button button)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top, FlowDirection = FlowDirection, FontFamily = FontFamily };
        Add("CcLock", () => LockWorkStation());
        Add("StartSleep", () => SetSuspendState(false, false, false));
        Add("StartRestart", () => ConfirmPower(true));
        Add("StartShutdown", () => ConfirmPower(false));
        OpenContextMenu(menu, button);
        return;

        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = UiText.Get(key) };
            item.Click += (_, _) => { if (!_closed) Close(); action(); };
            menu.Items.Add(item);
        }
    }

    private static void ConfirmPower(bool restart)
    {
        if (MessageBox.Show(UiText.Get(restart ? "StartConfirmRestart" : "StartConfirmShutdown"), UiText.Get("StartPower"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No,
                UiText.Current.FlowDirection == FlowDirection.RightToLeft ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0)
            != MessageBoxResult.Yes) return;
        try
        {
            Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), restart ? "/r /t 0" : "/s /t 0")
                { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex) { Trace.TraceWarning("Power command failed: {0}", ex.Message); }
    }

    // A domain name lookup can be slow away from the network, so it never holds up opening Start.
    private async void ShowUser()
    {
        var (name, picture) = CurrentUser.IsValueCreated ? CurrentUser.Value : await Task.Run(() => CurrentUser.Value);
        if (_closed) return;
        UserName.Text = name;
        if (picture is null) return;
        UserPicture.Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        UserPicture.Visibility = Visibility.Visible;
    }

    /// <summary>The signed-in user's display name (or account name) and Windows account picture, read once.</summary>
    private static readonly Lazy<(string Name, ImageSource? Picture)> CurrentUser = new(() =>
    {
        var name = Environment.UserName;
        var buffer = new System.Text.StringBuilder(256);
        var size = (uint)buffer.Capacity;
        if (GetUserNameEx(3 /* NameDisplay */, buffer, ref size) && buffer.Length > 0) name = buffer.ToString();
        ImageSource? picture = null;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value);
            if ((key?.GetValue("Image192") ?? key?.GetValue("Image96")) is string path && File.Exists(path))
            {
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.DecodePixelWidth = 96;
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                picture = bitmap;
            }
        }
        catch (Exception ex) { Trace.TraceWarning("Start menu account picture: {0}", ex.Message); }
        return (name, picture);
    });

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetUserNameEx(int format, System.Text.StringBuilder name, ref uint size);
}
