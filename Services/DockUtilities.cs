using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Dockhaven.Services;

internal static class DockUtilities
{
    internal static void AddTo(ContextMenu menu, App app, Window owner)
    {
        Add(app.T("Monitor brightness", "سطوع الشاشات"), () => ShowBrightness(app, owner));
        Add(app.T("App audio outputs", "أجهزة إخراج التطبيقات"), () => Dockhaven.Widgets.Ui.Open("ms-settings:apps-volume"));
        Add(app.T("App updates (WinGet)", "تحديثات التطبيقات (WinGet)"), () => ShowUpdates(app, owner));

        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private static Window Panel(App app, Window owner, string title, double width, double height, FrameworkElement content) =>
        new()
        {
            Owner = owner, Title = title, Width = width, Height = height, Content = content, ShowInTaskbar = false,
            FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            FontFamily = owner.FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

    private static void ShowBrightness(App app, Window owner)
    {
        var list = new StackPanel { Margin = new Thickness(16) };
        var window = Panel(app, owner, app.T("Monitor brightness", "سطوع الشاشات"), 400, 340,
            new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        list.Children.Add(new TextBlock { Text = app.T("Reading displays…", "جارٍ قراءة الشاشات…") });
        window.Loaded += async (_, _) =>
        {
            var displays = Displays.Read();
            var controls = await Task.Run(() => MonitorBrightness.Read(displays));
            if (!window.IsVisible) return;
            list.Children.Clear();
            foreach (var control in controls)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
                var title = new TextBlock { Text = control.Name };
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = control.Percent, TickFrequency = 1, IsSnapToTickEnabled = true };
                var apply = new Button { Content = app.T("Apply brightness", "تطبيق السطوع") };
                var status = new TextBlock();
                apply.Click += async (_, _) =>
                {
                    apply.IsEnabled = false;
                    var value = (int)slider.Value;
                    var ok = await Task.Run(() => MonitorBrightness.Set(control, value));
                    status.Text = ok ? app.T("Applied", "تم التطبيق") : app.T("Display did not accept the change.", "تعذّر تغيير سطوع الشاشة.");
                    apply.IsEnabled = true;
                };
                row.Children.Add(title);
                row.Children.Add(slider);
                row.Children.Add(apply);
                row.Children.Add(status);
                list.Children.Add(row);
            }
            if (controls.Count == 0)
                list.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = app.T(
                    "No brightness controls detected. Enable DDC/CI on external monitors and check the connection.", "لم يُعثر على عناصر تحكم بالسطوع. فعّل DDC/CI على الشاشات الخارجية وتحقق من التوصيل.") });
        };
        window.Show();
    }

    private static void ShowUpdates(App app, Window owner)
    {
        var box = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new("Consolas"), FlowDirection = FlowDirection.LeftToRight };
        var id = new TextBox { MinWidth = 180, FlowDirection = FlowDirection.LeftToRight };
        var refresh = new Button { Content = app.T("Check updates", "البحث عن تحديثات") };
        var install = new Button { Content = app.T("Update this app", "تحديث هذا التطبيق") };
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(new TextBlock { Text = app.T("Copy one app ID from the list below into the field.", "انسخ معرّف تطبيق واحد من القائمة إلى الحقل.") });
        footer.Children.Add(id);
        footer.Children.Add(install);
        footer.Children.Add(refresh);
        DockPanel.SetDock(footer, Dock.Top);
        var root = new DockPanel { Margin = new Thickness(12) };
        root.Children.Add(footer);
        root.Children.Add(box);
        var window = Panel(app, owner, app.T("App updates", "تحديثات التطبيقات"), 710, 450, root);

        async Task Check()
        {
            refresh.IsEnabled = install.IsEnabled = false;
            box.Text = app.T("Checking for updates…", "جارٍ البحث عن تحديثات…");
            try
            {
                var start = new ProcessStartInfo("winget.exe")
                {
                    ArgumentList = { "upgrade", "--disable-interactivity" }, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using var process = Process.Start(start) ?? throw new InvalidOperationException();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
                try
                {
                    var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                    var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                    await process.WaitForExitAsync(timeout.Token);
                    box.Text = (await output + Environment.NewLine + await errors).Trim();
                }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill();
                    box.Text = app.T("WinGet timed out.", "انتهت مهلة WinGet.");
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                box.Text = app.T("WinGet could not be opened. Check Windows App Installer.", "تعذّر فتح WinGet. تحقق من مثبّت التطبيقات في Windows.");
            }
            finally { refresh.IsEnabled = install.IsEnabled = true; }
        }

        refresh.Click += async (_, _) => await Check();
        install.Click += (_, _) =>
        {
            var selected = id.Text.Trim();
            if (!Regex.IsMatch(selected, @"^[A-Za-z0-9][A-Za-z0-9._\-]{0,127}$"))
            {
                MessageBox.Show(window, app.T("Enter one valid package ID.", "أدخل معرّف حزمة صالحًا."), "Dockhaven");
                return;
            }
            if (MessageBox.Show(window, app.T($"Run the WinGet update for {selected}?", $"هل تريد تشغيل تحديث WinGet للحزمة {selected}؟"),
                "Dockhaven", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                using var process = Process.Start(new ProcessStartInfo("winget.exe")
                    { UseShellExecute = true, ArgumentList = { "upgrade", "--id", selected, "--exact" } });
            }
            catch (Win32Exception ex) { MessageBox.Show(window, ex.Message, "Dockhaven"); }
        };
        window.Loaded += async (_, _) => await Check();
        window.Show();
    }
}
