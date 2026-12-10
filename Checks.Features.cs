using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.Files;

namespace Dockhaven;

internal static partial class Checks
{
    private static bool HasText(DependencyObject root, string text)
    {
        if (root is TextBlock label && label.Text.Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (HasText(System.Windows.Media.VisualTreeHelper.GetChild(root, i), text)) return true;
        return false;
    }

    private static async Task CheckMigratedFeatures(App app, TextWriter log)
    {
        var folder = Path.Combine(App.DataDirectory, "files-smoke");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "smoke.txt");
        File.WriteAllText(file, "Dockhaven");
        File.WriteAllText(Path.Combine(folder, "second.txt"), "Second preview");
        app.ShowFiles(folder);
        await Task.Delay(350);
        var files = app.Windows.OfType<FilesWindow>().Single();
        if (!files.IsVisible || !files.Title.Contains("files-smoke", StringComparison.OrdinalIgnoreCase) ||
            !HasText(files, "smoke.txt"))
            throw new InvalidOperationException($"Files did not list the test folder: {files.Title}");
        await CheckFilesPreview(app, files, folder, log);
        files.Close();
        log.WriteLine("PASS Files opened from the compact dock's entry point and listed a real test file.");

        if (app.FeaturePreferences.Save(app.FeaturePreferences.Current with { Language = Models.AppLanguage.English, HideDesktopIcons = false }) is { } seedError)
            throw new InvalidOperationException(seedError);
        app.Change(() => { app.Prefs.Arabic = true; app.Prefs.AdvancedDock = true; });
        await Task.Delay(450);
        var dock = app.FeatureDock ?? throw new InvalidOperationException("Full-feature dock was not created.");
        if (!dock.IsVisible || app.Docks.Any(d => d.Display.Primary) ||
            app.Docks.Length != Displays.Read().Length - 1 ||
            Displays.MonitorFromWindow(Displays.Handle(dock), 2) != Displays.Read()[0].Handle ||
            !app.Windows.OfType<TopBarWindow>().Any())
            throw new InvalidOperationException("Full-feature dock, widget bar or display assignment failed.");
        CheckWorkspace(app, dock, log);
        dock.OpenFeatureSettings();
        await Task.Delay(400);
        var settings = app.Windows.OfType<SettingsWindow>().Single();
        CheckRunningAppsSection(app, dock, settings, log);
        CheckSettingsLanguage(FlowDirection.RightToLeft, "عام", "نظام الوقت", "١٢ ساعة");
        settings.EnglishLanguage.IsChecked = true;
        settings.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200);
        CheckSettingsLanguage(FlowDirection.LeftToRight, "General", "Time format", "12-hour");
        if (app.Prefs.Arabic || Services.TimeFormat.Arabic)
            throw new InvalidOperationException("English changes did not reach the compact dock and clock.");
        settings.ArabicLanguage.IsChecked = true;
        settings.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200);
        CheckSettingsLanguage(FlowDirection.RightToLeft, "عام", "نظام الوقت", "١٢ ساعة");
        if (!app.Prefs.Arabic || !Services.TimeFormat.Arabic)
            throw new InvalidOperationException("Arabic changes did not reach the compact dock and clock.");
        CheckRecentStart(app, dock, settings, log);
        settings.Close();
        await CheckPackagedStartPin(app, dock, log);
        await CheckDockClickThrough(dock, log);
        log.WriteLine("PASS Full-feature dock and widget bar started on the primary display. Main Settings reconciled older mixed preferences and switched English → Arabic live without mixed labels.");
        await CheckStableDockGlass(app, dock, log);

        void CheckSettingsLanguage(FlowDirection direction, string general, string time, string twelve)
        {
            if (!settings.IsVisible || settings.SettingsFrame.FlowDirection != direction ||
                !HasText(settings, general) || !settings.TimeFormatLabel.Text.StartsWith(time, StringComparison.Ordinal) ||
                ((ComboBoxItem)settings.TimeFormatBox.Items[1]).Content as string != twelve ||
                settings.AboutButton.Content as string != Services.UiText.Get("SettingsAbout") ||
                settings.DockModeButton.Content as string != Services.UiText.Get("SettingsDockMode"))
                throw new InvalidOperationException($"Full-feature Settings did not switch all tested controls to {direction}.");
        }

        dock.ShowDesktopWidgetGallery();
        await Task.Delay(300);
        var gallery = app.Windows.OfType<DeskGallery>().Single();
        if (!gallery.IsVisible) throw new InvalidOperationException("The desktop widget gallery did not open.");
        gallery.Close();

        AppGridWindow.Toggle();
        await Task.Delay(550);
        var launcher = app.Windows.OfType<AppGridWindow>().Single();
        if (!launcher.IsVisible) throw new InvalidOperationException("The app grid did not open.");
        launcher.Close();

        QuickSearchWindow.Toggle();
        await Task.Delay(350);
        var search = app.Windows.OfType<QuickSearchWindow>().Single();
        if (!search.IsVisible) throw new InvalidOperationException("Quick Search did not open.");
        search.Close();
        log.WriteLine("PASS Desktop widget gallery, App Grid and Quick Search opened.");

        ControlCenter.Shared.Toggle();
        await Task.Delay(300);
        if (!ControlCenter.Shared.IsVisible) throw new InvalidOperationException("Control Center did not open.");
        ControlCenter.Shared.Close(animated: false);
        NotificationCenter.Shared.Toggle();
        await Task.Delay(300);
        if (!NotificationCenter.Shared.IsVisible) throw new InvalidOperationException("Notification Center did not open.");
        NotificationCenter.Shared.Close(animated: false);
        log.WriteLine("PASS Control Center and Notification Center opened.");

        for (var i = 0; i < 2; i++)
        {
            app.Change(() => app.Prefs.AdvancedDock = false);
            await Task.Delay(200);
            if (app.FeatureDock is not null || app.Windows.OfType<TopBarWindow>().Any() ||
                app.Docks.Length != Displays.Read().Length)
                throw new InvalidOperationException("Switching back did not remove the full-feature dock or restore the compact docks.");
            if (i == 0)
            {
                app.Change(() => app.Prefs.AdvancedDock = true);
                await Task.Delay(200);
                if (app.FeatureDock is not { IsVisible: true }) throw new InvalidOperationException("Full-feature dock did not reopen.");
            }
        }
        log.WriteLine("PASS Switching modes twice restored the compact docks and removed the full-feature widget bar.");
    }

    private static void CheckRunningAppsSection(App app, MainWindow dock, SettingsWindow settings, TextWriter log)
    {
        var row = dock.DockContents.Children;
        var section = dock.RunningAppsSection;
        var pins = dock.PinnedApps.Items.Cast<object>().ToArray();
        var original = app.FeaturePreferences.Current;
        try
        {
            foreach (var placement in Enum.GetValues<Models.RunningAppsPlacement>())
            {
                settings.RunningAppsPlacementBox.SelectedIndex = (int)placement;
                settings.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                dock.UpdateLayout();
                var expected = placement switch
                {
                    Models.RunningAppsPlacement.BeforePins => row.IndexOf(dock.PinnedApps) - 1,
                    Models.RunningAppsPlacement.AfterTools => row.IndexOf(dock.StatusText) + 1,
                    Models.RunningAppsPlacement.End => row.Count - 1,
                    _ => row.IndexOf(dock.PinnedApps) + 1
                };
                if (row.IndexOf(section) != expected || app.FeaturePreferences.Current.RunningAppsPlacement != placement
                    || !dock.PinnedApps.Items.Cast<object>().SequenceEqual(pins))
                    throw new InvalidOperationException($"Running apps section failed at {placement} or changed the pinned apps.");
            }
        }
        finally
        {
            settings.RunningAppsPlacementBox.SelectedIndex = (int)original.RunningAppsPlacement;
            settings.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        log.WriteLine("PASS Running apps section moved through all four positions from Settings and kept pinned app order.");
    }

    private static async Task CheckStableDockGlass(App app, MainWindow dock, TextWriter log)
    {
        var preferences = app.FeaturePreferences;
        if (preferences.Save(preferences.Current with { Style = Services.ThemeStyles.Glass, DockGlass = true, LiveDockGlass = true }) is { } error)
            throw new InvalidOperationException(error);
        var surface = dock.DockSurface;
        // The wallpaper fallback is also an ImageBrush. Wait until two screen captures have advanced.
        System.Windows.Media.ImageBrush? frame = null;
        var previous = surface.Background;
        var updates = 0;
        for (var i = 0; i < 25 && updates < 2; i++)
        {
            await Task.Delay(100);
            if (surface.Background is not System.Windows.Media.ImageBrush current || ReferenceEquals(previous, current))
                continue;
            previous = frame = current;
            updates++;
        }
        if (updates < 2) throw new InvalidOperationException("Live Dock Glass did not update its frames.");
        var width = surface.Width;
        surface.Width = width - 8;
        dock.UpdateLayout();
        if (!ReferenceEquals(frame, surface.Background))
            throw new InvalidOperationException("Dock resize replaced the live frame before the next capture.");
        surface.Width = width;
        await Task.Delay(340);
        if (surface.Background is not System.Windows.Media.ImageBrush next || ReferenceEquals(frame, next))
            throw new InvalidOperationException("Live Dock Glass did not continue capturing after resize.");
        log.WriteLine("PASS Live Dock Glass retained its frame through a resize and continued capturing afterward.");
        var saved = preferences.Current;
        var appWindow = new Window { Width = 250, Height = 150, Left = 20, Top = 20, ShowActivated = false };
        try
        {
            appWindow.Show();
            if (preferences.Save(saved with { Style = "black", LiveWallpaper = true }) is { } videoError)
                throw new InvalidOperationException(videoError);
            dock.UpdateAdaptiveGlass(Displays.Handle(appWindow));
            if (surface.Background is not System.Windows.Media.ImageBrush { IsFrozen: true } && surface.Background != Services.Widgets.GlassLook.Frost)
                throw new InvalidOperationException("App focus did not frost the dock over the video wallpaper.");
            dock.UpdateAdaptiveGlass(0);
            if (surface.Background != dock.FindResource("DockMaterial"))
                throw new InvalidOperationException("Returning to the desktop did not restore the dock material.");
            log.WriteLine("PASS Video wallpaper mode frosted the dock for a regular window and restored its desktop appearance.");
        }
        finally
        {
            appWindow.Close();
            preferences.Save(saved);
        }
    }

    private static async Task CheckPackagedStartPin(App app, MainWindow dock, TextWriter log)
    {
        var catalog = await AppList.RefreshAsync();
        var installed = catalog.FirstOrDefault(entry => entry.Id.Contains("WhatsAppDesktop", StringComparison.OrdinalIgnoreCase))
            ?? catalog.FirstOrDefault(entry => entry.Id.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
            ?? catalog.FirstOrDefault(entry => entry.Id.StartsWith("Microsoft.WindowsCalculator_", StringComparison.OrdinalIgnoreCase));
        if (installed is null)
        {
            log.WriteLine("SKIP Start pin: neither WhatsApp nor Windows Calculator is installed.");
            return;
        }

        dock.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var start = app.Windows.OfType<StartMenuWindow>().Single();
        start.Search.Text = installed.Name;
        var entry = start.Results.Items.OfType<StartMenuWindow.Entry>().Single(item => item.Id == installed.Id);
        if (entry.Target is not { } target || !Services.InstalledApp.IsShellTarget(target))
            throw new InvalidOperationException($"{installed.Name} has no packaged-app pin target.");
        var menu = start.OpenAppMenu(entry, start.Results, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        if (!menu.IsOpen) throw new InvalidOperationException($"{installed.Name}'s Start menu commands did not open.");
        var pin = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Services.UiText.Get("AppGridPin")));
        pin.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        var tile = dock.PinnedApps.Items.OfType<Models.DockApp>().Single(item => item.ExecutablePath == target);
        if (app.FeaturePreferences.Current.Shortcuts?.Count(item => item.Target == target) != 1 || tile.Icon is null)
            throw new InvalidOperationException($"{installed.Name} did not persist or show its icon as a dock pin.");
        menu = start.OpenAppMenu(entry, start.Results, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        if (!menu.IsOpen || menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Services.UiText.Get("AppGridPinned"))).IsEnabled)
            throw new InvalidOperationException($"{installed.Name} can be pinned twice.");
        start.Close();
        log.WriteLine($"PASS {installed.Name} pinned from the real Dockhaven Start menu with its app icon and no duplicates.");
    }

    private static async Task CheckDockClickThrough(MainWindow dock, TextWriter log)
    {
        var target = new Border { Background = System.Windows.Media.Brushes.Navy };
        var clicked = false;
        target.MouseLeftButtonDown += (_, _) => clicked = true;
        var probe = new Window { Content = target, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        var dockHandle = Displays.Handle(dock);
        var actual = Displays.Bounds(dockHandle);
        var work = Displays.Read().Single(display => display.Primary).Work;
        var width = dock.Width;
        var dpi = Displays.GetDpiForWindow(dockHandle) / 96.0;
        GetCursorPos(out var oldCursor);
        try
        {
            dock.Width = work.Width / dpi;
            dock.UpdateLayout();
            probe.Show();
            var probeHandle = Displays.Handle(probe);
            var top = work.Y + work.Height / 3;
            SetWindowPos(probeHandle, 0, work.X, top, work.Width, actual.Height + 20, 0x0010);
            SetWindowPos(dockHandle, -1, work.X, top, work.Width, actual.Height, 0x0010);
            SetForegroundWindow(probeHandle);
            await Task.Delay(200);
            dock.UpdateLayout();
            var surface = dock.DockSurface.PointToScreen(new Point());
            var x = work.X + 64;
            var y = (int)Math.Round(surface.Y + dock.DockSurface.ActualHeight * dpi / 2);
            var strip = Displays.Bounds(dockHandle);
            if (x < strip.X || x >= strip.X + strip.Width || y < strip.Y || y >= strip.Y + strip.Height || x >= surface.X)
                throw new InvalidOperationException($"The click fixture missed the transparent strip at {x},{y} (dock {strip}, surface {surface}).");
            var hit = GetAncestor(WindowFromPoint(new(x, y)), 2);
            // The first click can be spent on activating the window under it, so try a few times before failing.
            for (var attempt = 0; attempt < 4 && !clicked; attempt++)
            {
                SetForegroundWindow(probeHandle);
                SetCursorPos(x + attempt, y);
                await Task.Delay(120);
                mouse_event(0x0002, 0, 0, 0, 0);
                await Task.Delay(30);
                mouse_event(0x0004, 0, 0, 0, 0);
                await Task.Delay(250);
            }
            if (!clicked) throw new InvalidOperationException($"The window behind the transparent dock area did not receive the mouse click at {x},{y} (hit {hit:X}, dock {dockHandle:X}, probe {probeHandle:X} at {Displays.Bounds(probeHandle)}).");
            log.WriteLine("PASS a real mouse click in the transparent dock strip reached the application underneath.");
        }
        finally
        {
            SetCursorPos(oldCursor.X, oldCursor.Y);
            probe.Close();
            dock.Width = width;
            SetWindowPos(dockHandle, -1, actual.X, actual.Y, actual.Width, actual.Height, 0x0010);
        }
    }

    private static void CheckRecentStart(App app, MainWindow dock, SettingsWindow settings, TextWriter log)
    {
        var anchor = dock.StartButton;
        dock.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var fullStart = app.Windows.OfType<StartMenuWindow>().Single();
        var monitor = Displays.Read().Single(display => display.Primary);
        var handle = Displays.Handle(fullStart);
        AssertContained(monitor.Work, Displays.Bounds(handle));
        if (Displays.MonitorFromWindow(handle, 2) != monitor.Handle ||
            Displays.GetDpiForWindow(handle) != Displays.GetDpiForWindow(Displays.Handle(dock)))
            throw new InvalidOperationException("The full dock's Start menu did not use its monitor and DPI.");
        string[] shortcutLabels = ["مستكشف الملفات", "لوحة التحكم", "الإعدادات", "إدارة المهام", "التنزيلات", "الطاقة"];
        fullStart.UpdateLayout();
        if (fullStart.FlowDirection != FlowDirection.RightToLeft || fullStart.Shortcuts.Items.Count != shortcutLabels.Length ||
            !fullStart.Shortcuts.Items.Cast<StartMenuWindow.Entry>().Select(entry => entry.Name).SequenceEqual(shortcutLabels) ||
            fullStart.Shortcuts.Items.Cast<StartMenuWindow.Entry>().Any(entry => entry.Glyph is null ||
                fullStart.Shortcuts.ItemContainerGenerator.ContainerFromItem(entry) is not ContentPresenter cell ||
                System.Windows.Media.VisualTreeHelper.GetChildrenCount(cell) == 0 ||
                System.Windows.Media.VisualTreeHelper.GetChild(cell, 0) is not Button { ToolTip: string tip } || tip != entry.Name))
            throw new InvalidOperationException("Start shortcuts did not show their named icons in Arabic RTL.");
        fullStart.Search.Text = "Control Panel";
        if (fullStart.Results.Items.Cast<StartMenuWindow.Entry>()
                .FirstOrDefault(entry => entry is { Name: "لوحة التحكم", Glyph: not null }) is not { Target: { } target } controlPanel)
            throw new InvalidOperationException("Start search did not find Control Panel by its English name in Arabic.");
        var context = fullStart.OpenAppMenu(controlPanel, fullStart.Results, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        var commands = context.Items.OfType<MenuItem>().ToArray();
        if (!context.IsOpen || context.FlowDirection != FlowDirection.RightToLeft ||
            !commands.Select(item => item.Header).SequenceEqual(new[] { "فتح", "تشغيل كمسؤول",
                Services.UiText.Get("AppGridShowLocation"), Services.UiText.Get("AppGridPin") }))
            throw new InvalidOperationException("Start did not show the localized desktop app commands.");
        commands[^1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (app.FeaturePreferences.Current.Shortcuts?.Count(item => item.Target == target) != 1)
            throw new InvalidOperationException("The Start app menu did not persist its dock pin.");
        context.IsOpen = false;
        context = fullStart.OpenAppMenu(controlPanel, fullStart.Results, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        if (context.Items.OfType<MenuItem>().Last() is not { IsEnabled: false } pinned ||
            !Equals(pinned.Header, Services.UiText.Get("AppGridPinned")))
            throw new InvalidOperationException("Start did not disable pinning an already pinned app.");
        fullStart.Close();
        log.WriteLine("PASS Start rendered Arabic RTL shortcuts and app commands, and saved a dock pin without allowing duplicates.");

        var launched = 0;
        StartMenuWindow.Entry[] favorites =
        [
            new("Recent test A", () => launched++),
            new("Recent test B", () => launched++)
        ];

        SetEnabled(true);
        var menu = Open();
        if (menu.RecentApps.IsVisible)
            throw new InvalidOperationException("Recent was visible before launching an app.");
        menu.Run(favorites[0]);
        Open().Run(favorites[1]);
        Open().Run(favorites[0]);
        menu = Open();
        menu.RecentApps.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (launched != 3 || !menu.Results.Items.Cast<StartMenuWindow.Entry>().SequenceEqual(favorites))
            throw new InvalidOperationException("Recent apps did not deduplicate and sort by last launch.");
        menu.Close();

        SetEnabled(false);
        menu = Open();
        if (menu.RecentApps.IsVisible)
            throw new InvalidOperationException("Recent remained visible when disabled.");
        menu.Close();
        log.WriteLine("PASS Recent apps setting applied, launch history showed newest first without duplicates, and disabling hid Recent.");

        void SetEnabled(bool enabled)
        {
            settings.RecentStartToggle.IsChecked = enabled;
            if (!settings.ApplyButton.IsEnabled) throw new InvalidOperationException("Recent setting did not enable Apply.");
            settings.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (app.FeaturePreferences.Current.ShowRecentStartApps != enabled)
                throw new InvalidOperationException("Recent setting did not save.");
        }

        StartMenuWindow Open()
        {
            StartMenuWindow.Toggle(anchor, (Edge)app.FeaturePreferences.Current.Edge, app.FeaturePreferences.Current, favorites);
            return app.Windows.OfType<StartMenuWindow>().Single();
        }
    }
}


