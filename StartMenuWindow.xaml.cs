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
    private readonly Int32Rect _placement;
    private readonly Edge _edge;
    private readonly Action<string, string>? _pin;
    private readonly Func<string, bool>? _isPinned;
    private Entry[] _apps = [];
    private View _view;
    private ContextMenu? _power;
    private bool _closed;

    internal static void Toggle(FrameworkElement anchor, Edge edge, DockSettings options, IEnumerable<Entry> favorites,
        Action<string, string>? pin = null, Func<string, bool>? isPinned = null)
    {
        if (_open is { } previous)
        {
            previous.Close();
            if (ReferenceEquals(previous._anchor, anchor)) return;
        }

        var elapsed = Stopwatch.StartNew();
        var menu = new StartMenuWindow(anchor, edge, options, favorites, pin, isPinned);
        _open = menu;
        menu.Show();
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
        _favorites = favorites.DistinctBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).Take(6).ToArray();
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
        GpuTransparency.Prepare(this);
        FlowDirection = UiText.Current.FlowDirection;
        var a = anchor.PointToScreen(new Point(0, 0));
        var b = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        var anchorBounds = new Rect(a, b);
        var center = new Point(a.X / 2 + b.X / 2, a.Y / 2 + b.Y / 2);
        var display = Displays.FromPoint(center);
        var scale = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
        _placement = Place(display.Work, anchorBounds, edge, scale);
        Width = _placement.Width / scale;
        Height = _placement.Height / scale;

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
                if (!_closed && !IsActive && _power?.IsOpen != true) Close();
            });
        };
        SetCatalog(AppList.Cached ?? []);
    }

    internal static Int32Rect Place(Int32Rect work, Rect anchor, Edge edge, double scale)
    {
        var gap = (int)Math.Round(8 * scale);
        var width = Math.Min(work.Width, (int)Math.Round(330 * scale));
        var height = Math.Min(work.Height, (int)Math.Round(390 * scale));
        if (edge == Edge.Bottom)
        {
            var spaceAbove = (int)Math.Floor(anchor.Top - gap - work.Y);
            if (spaceAbove > 0) height = Math.Min(height, spaceAbove);
        }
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
        Displays.Move(Displays.Handle(this), _placement);
        GpuTransparency.Apply(this);
        if (_options.DockGlass && ThemeManager.CurrentStyle == ThemeStyles.Glass && !SystemParameters.HighContrast)
        {
            var tint = ThemeManager.CurrentTheme == AppTheme.Light ? Color.FromArgb(0xC0, 250, 250, 253) : Color.FromArgb(0xAD, 18, 20, 27);
            if (GpuTransparency.Frost(this, tint))
                Surface.Background = new SolidColorBrush(Color.FromArgb(0x18, tint.R, tint.G, tint.B));
        }
        if (!_options.Animate || !SystemParameters.ClientAreaAnimation) return;
        var slide = new TranslateTransform();
        Surface.RenderTransform = slide;
        var animation = new DoubleAnimation(_edge is Edge.Bottom or Edge.Right ? 8 : -8, 0, TimeSpan.FromMilliseconds(165)) { EasingFunction = Motion.Out };
        slide.BeginAnimation(_edge is Edge.Left or Edge.Right ? TranslateTransform.XProperty : TranslateTransform.YProperty, animation);
        Surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, animation.Duration) { EasingFunction = Motion.Out });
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
        AllApps.Visibility = searching || _view == View.All ? Visibility.Collapsed : Visibility.Visible;
        RecentApps.Visibility = searching || _view == View.Recent || recent.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Section.Text = UiText.Get(searching ? "AppGridSearch" : _view switch
        {
            View.Recent => "StartRecent",
            View.All => "StartAllApps",
            _ => _favorites.Length > 0 ? "StartFavorites" : "StartAllApps"
        });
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
            else Close();
            e.Handled = true;
        }
        else if (Search.IsKeyboardFocusWithin && e.Key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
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
        await IconLoader.WaitAsync();
        try
        {
            if (_closed || !image.IsLoaded || !ReferenceEquals(image.DataContext, entry)) return;
            if (!Icons.TryGetValue(id, out var icon))
            {
                icon = await Task.Run(() => NotificationApps.LoadIcon(id, 48, exact: true));
                if (Icons.Count >= 96) Icons.Clear();
                Icons[id] = icon;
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
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top, FlowDirection = FlowDirection };
        Add("CcLock", () => LockWorkStation());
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

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LockWorkStation();
}
