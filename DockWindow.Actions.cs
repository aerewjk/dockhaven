using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed partial class DockWindow
{
    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        TrackMenu(menu);
        return menu;
    }

    private void TrackMenu(ContextMenu menu)
    {
        _openMenu = menu;
        menu.FlowDirection = Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        menu.FontFamily = FontFamily;
        menu.Closed -= MenuClosed;
        menu.Closed += MenuClosed;
    }

    private void MenuClosed(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, _openMenu)) _openMenu = null;
        StartHide();
    }

    private void BuildMenu()
    {
        if (ContextMenu is not { } menu) return;
        TrackMenu(menu);
        menu.Items.Clear();
        Add(menu, _app.T("Settings", "الإعدادات"), _app.ShowSettings);
        Add(menu, _app.T("Files", "الملفات"), () => _app.ShowFiles());
        var displayMenu = new MenuItem { Header = _app.T("This display’s dock", "شريط هذه الشاشة") };
        menu.Items.Add(displayMenu);
        foreach (var (edge, english, arabic) in new[] { (Edge.Bottom, "Bottom", "أسفل"), (Edge.Top, "Top", "أعلى"),
            (Edge.Left, "Left", "يسار"), (Edge.Right, "Right", "يمين") })
            Add(displayMenu, _app.T(english, arabic), () => SaveProfile(edge, IconSize));
        foreach (var size in new[] { 32, 42, 54, 64 })
            Add(displayMenu, _app.T($"Icon size {size}", $"حجم الأيقونة {size}"), () => SaveProfile(DockEdge, size));
        Add(displayMenu, Profile?.PinsOnly == true ? _app.T("Show running apps", "إظهار التطبيقات قيد التشغيل")
            : _app.T("Show pinned apps only", "عرض التطبيقات المثبتة فقط"),
            () => SaveProfile(DockEdge, IconSize, Profile?.PinsOnly != true));
        if (Profile is null)
            Add(displayMenu, _app.T("Use separate pins", "استخدام اختصارات منفصلة"), () => SaveProfile(DockEdge, IconSize));
        else
            Add(displayMenu, _app.T("Use shared layout and pins", "استخدام التخطيط والاختصارات المشتركة"),
                () => _app.Change(() => Prefs.MonitorDocks.Remove(Display.Key)));
        Add(menu, _app.T("Notifications", "الإشعارات"), () => NotificationCenter.Shared.Toggle());
        DockUtilities.AddTo(menu, _app, this);
        Add(menu, _app.T("Pin an app or shortcut…", "تثبيت تطبيق أو اختصار…"), PickPin);
        Add(menu, "أوقات الصلاة", () => Prayer.Show(_app));
        // Only while a removable USB drive is connected (kept current by device-change events).
        if (UsbStorage.Count > 0) menu.Items.Add(EjectMenu());
        menu.Items.Add(new Separator());
        Add(menu, _app.T("Exit Dockhaven", "إنهاء Dockhaven"), _app.ExitDock);
    }

    private MenuItem EjectMenu()
    {
        var usb = new MenuItem { Header = _app.T("Safely eject USB", "إخراج USB بأمان") };
        usb.Items.Add(new MenuItem { Header = "…" });
        usb.SubmenuOpened += async (_, _) =>
        {
            usb.Items.Clear();
            usb.Items.Add(new MenuItem { Header = _app.T("Looking for drives…", "جارٍ البحث عن محركات الأقراص…"), IsEnabled = false });
            IReadOnlyList<UsbStorage.Drive> drives;
            try { drives = await Task.Run(UsbStorage.Read); }
            catch (Exception ex) when (ex is System.Management.ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                usb.Items.Clear();
                usb.Items.Add(new MenuItem { Header = _app.T("USB drives could not be listed", "تعذّر عرض محركات USB"), IsEnabled = false });
                return;
            }
            usb.Items.Clear();
            foreach (var drive in drives)
                Add(usb, drive.Label, async () =>
                {
                    var success = await Task.Run(() => UsbStorage.Eject(drive));
                    if (success) UsbStorage.Refresh();
                    MessageBox.Show(success ? _app.T("You can safely remove this drive.", "يمكنك إزالة محرك الأقراص بأمان.") :
                        _app.T("Windows could not eject the drive. Close files and apps using it, then try again.",
                            "تعذّر إخراج محرك الأقراص. أغلق الملفات والتطبيقات التي تستخدمه وحاول مجددًا."), "Dockhaven");
                });
            if (drives.Count == 0)
                usb.Items.Add(new MenuItem { Header = _app.T("No removable USB drives", "لا توجد محركات USB قابلة للإزالة"), IsEnabled = false });
        };
        return usb;
    }

    private void SaveProfile(Edge edge, int size, bool? pinsOnly = null) => _app.Change(() =>
        Prefs.MonitorDocks[Display.Key] = new(edge, size, [.. DockPins], pinsOnly ?? Profile?.PinsOnly ?? false));

    private void BuildAppMenu(ContextMenu menu, Pin pin, bool pinned)
    {
        TrackMenu(menu);
        menu.Items.Clear();
        foreach (var window in Windows(pin))
            Add(menu, window.Title, () => NativeWindowTracker.Activate(window.Handle));
        Add(menu, _app.T("Open new window", "فتح نافذة جديدة"), () => Launch(pin.Target));
        if (Windows(pin).FirstOrDefault() is { ExecutablePath: { } executable } ruleWindow)
            _app.Placement.AddRuleMenu(menu, executable, ruleWindow.Handle);
        var index = DockPins.IndexOf(pin);
        if (pinned)
        {
            if (index > 0) Add(menu, _app.T("Move earlier", "نقل للأمام"), () => MovePin(index, -1));
            if (index >= 0 && index < DockPins.Count - 1) Add(menu, _app.T("Move later", "نقل للخلف"), () => MovePin(index, 1));
            Add(menu, _app.T("Unpin", "إلغاء التثبيت"), () => _app.Change(() => DockPins.Remove(pin)));
        }
        else Add(menu, _app.T("Pin to dock", "تثبيت على الشريط"), () => PinTarget(pin.Target));
        if (Windows(pin).Any())
            Add(menu, _app.T("Close windows", "إغلاق النوافذ"), () =>
            {
                foreach (var window in Windows(pin)) NativeWindowTracker.RequestClose(window.Handle);
            });
    }

    private void MovePin(int index, int direction) => _app.Change(() =>
    {
        var next = index + direction;
        (DockPins[index], DockPins[next]) = (DockPins[next], DockPins[index]);
    });

    private static void Add(ItemsControl menu, string label, Action callback)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => callback();
        menu.Items.Add(item);
    }

    private void PickPin()
    {
        var dialog = new OpenFileDialog { Title = _app.T("Pin an app or shortcut", "تثبيت تطبيق أو اختصار"),
            Filter = _app.T("Apps and shortcuts", "التطبيقات والاختصارات") + "|*.exe;*.lnk;*.url", Multiselect = true };
        if (dialog.ShowDialog() == true)
            foreach (var target in dialog.FileNames) PinTarget(target);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        foreach (var target in files) PinTarget(target);
        e.Handled = true;
    }

    internal void PinTarget(string target, string? name = null)
    {
        if (DockPins.Any(pin => SameApp(pin.Target, target))) return;
        if (!InstalledApp.IsShellTarget(target) && (!Path.IsPathFullyQualified(target) || !File.Exists(target) ||
            !new[] { ".exe", ".lnk", ".url" }.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase))) return;
        _app.Change(() => DockPins.Add(new(name ?? Path.GetFileNameWithoutExtension(target), target)));
    }

    private void Launch(string target)
    {
        if (!ShortcutPolicy.Allowed(target)) return;
        try
        {
            if (InstalledApp.IsShellTarget(target)) InstalledApp.LaunchShellTarget(target);
            else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(_app.T("Windows could not open this shortcut.", "تعذّر على Windows فتح هذا الاختصار."), "Dockhaven");
        }
    }

    internal void OpenStart()
    {
        var settings = _app.FeaturePreferences.Current with { DockGlass = Prefs.Glass };
        if (settings.UseWindowsStart)
        {
            ShowNativeStart();
            return;
        }
        if (_collapsed)
        {
            SetCollapsed(false);
            UpdateLayout();
            StartHide();
        }
        StartMenuWindow.Toggle((FrameworkElement)_items.Children[0], DockEdge, settings,
            DockPins.Select(pin => new StartMenuWindow.Entry(Label(pin), () => Launch(pin.Target), Target: pin.Target)),
            PinTarget, target => DockPins.Any(pin => SameApp(pin.Target, target)));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindow(string name, string? title);

    private static void ShowNativeStart()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar != 0) PostMessage(taskbar, 0x0112, 0xF130, 0);
    }
}
