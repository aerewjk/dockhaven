using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>Version and copyright.</summary>
internal static class AboutWindow
{
    private static Window? _open;

    internal static string Version
    {
        get
        {
            var text = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
            var plus = text.IndexOf('+');
            return plus > 0 ? text[..plus] : text;
        }
    }

    internal static void Show(App app)
    {
        if (_open is { } existing) { existing.Activate(); return; }
        var arabic = app.Prefs.Arabic;
        string T(string english, string arabicText) => arabic ? arabicText : english;
        var panel = new StackPanel { Margin = new Thickness(24) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Icons/app.png")), Width = 56, Height = 56, FlowDirection = FlowDirection.LeftToRight,
            Margin = new Thickness(0, 0, 14, 0)
        });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Dockhaven", FontSize = 26, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock
        {
            Text = TimeFormat.Digits(T("Version ", "الإصدار ") + Version), Opacity = .7, FlowDirection = arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        });
        header.Children.Add(titles);
        panel.Children.Add(header);
        panel.Children.Add(new TextBlock { Text = "© 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder", FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = arabic ? HorizontalAlignment.Right : HorizontalAlignment.Left });

        var window = new Window
        {
            Title = T("About Dockhaven", "عن Dockhaven"), Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Width = 440, Height = 290, MinWidth = 340, MinHeight = 200, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontSize = 14,
            FontFamily = arabic ? DockWindow.Arabic : new FontFamily("Segoe UI"),
            FlowDirection = arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Language = XmlLanguage.GetLanguage(arabic ? "ar-IQ" : "en-US"), Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/Icons/app.png"))
        };
        var check = new Button { Content = app.T("Check for updates", "التحقق من التحديثات"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            try { await app.CheckForUpdatesAsync(window); }
            finally { check.IsEnabled = true; }
        };
        panel.Children.Add(check);
        window.Closed += (_, _) => _open = null;
        _open = window;
        window.Show();
    }
}
