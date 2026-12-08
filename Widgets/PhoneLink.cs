using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>The window with the QR code: scan it with the phone's camera to send files to it and receive files from it.</summary>
internal static class PhoneLink
{
    private static Window? _open;
    private static PhoneShare? _share;

    public static void Show(IEnumerable<string> files)
    {
        _open?.Close();
        var share = new PhoneShare(files);
        try { share.Start(); }
        catch (SocketException)
        {
            MessageBox.Show(UiText.Get("PhoneLinkFailed"), "Dockhaven", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _share = share;
        var arabic = UiText.Current.Language == Models.AppLanguage.Arabic;
        var png = new PngByteQRCode(new QRCodeGenerator().CreateQrCode(share.Url, QRCodeGenerator.ECCLevel.M)).GetGraphic(10);
        var image = new BitmapImage();
        using (var stream = new MemoryStream(png))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
        }
        image.Freeze();

        var panel = new StackPanel { Margin = new Thickness(20), Width = 260 };
        panel.Children.Add(new TextBlock { Text = UiText.Get("PhoneLinkTitle"), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(new Border
        {
            Background = Brushes.White, Padding = new Thickness(8), CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Image { Source = image, Width = 220, Height = 220, FlowDirection = FlowDirection.LeftToRight }
        });
        panel.Children.Add(new TextBlock
        {
            Text = share.FileCount > 0 ? UiText.Format("PhoneLinkFiles", share.FileCount) : UiText.Get("PhoneLinkNoFiles"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontWeight = FontWeights.SemiBold
        });
        panel.Children.Add(new TextBlock { Text = UiText.Get("PhoneLinkHint"), TextWrapping = TextWrapping.Wrap, Opacity = .75, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(new TextBox
        {
            Text = share.Url, IsReadOnly = true, FontSize = 11, Margin = new Thickness(0, 10, 0, 0), FlowDirection = FlowDirection.LeftToRight
        });
        var received = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        panel.Children.Add(received);
        var folder = new Button { Content = UiText.Get("PhoneLinkOpenFolder"), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Left };
        folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(share.Folder);
            Process.Start(new ProcessStartInfo(share.Folder) { UseShellExecute = true });
        };
        panel.Children.Add(folder);

        var window = new Window
        {
            Title = UiText.Get("PhoneLinkTitle"), Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
            FlowDirection = arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/Icons/app.png"))
        };
        share.Received += name => window.Dispatcher.BeginInvoke(() =>
        {
            received.Visibility = Visibility.Visible;
            received.Text = UiText.Format("PhoneLinkGot", name);
        });
        window.Closed += (_, _) =>
        {
            share.Dispose();
            if (ReferenceEquals(_share, share)) { _share = null; _open = null; }
        };
        _open = window;
        window.Show();
    }
}
