using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using static Dockhaven.Files.FileKinds;

namespace Dockhaven.Files;

internal sealed class FilePreviewWindow : Window
{
    private const int TextLimit = 16_384;
    private const int ImageEdge = 1_600;
    private const long DocumentByteLimit = 64 * 1024 * 1024;
    private readonly FileEntry[] _files;
    private readonly TextBlock _heading;
    private readonly Border _body;
    private readonly Button _previous, _next, _play;
    private CancellationTokenSource? _load;
    private MediaElement? _media;
    private int _index;
    private bool _playing;

    internal FilePreviewWindow(FilesWindow owner, FileEntry[] files, FileEntry selected)
    {
        _files = files;
        _index = Array.IndexOf(files, selected);
        Owner = owner;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(820, owner.ActualWidth);
        Height = Math.Min(620, owner.ActualHeight);
        MinWidth = 320;
        MinHeight = 220;
        FlowDirection = owner.FlowDirection;
        Language = owner.Language;
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        _heading = FilesWindow.Text("", 16, FontWeights.SemiBold);
        _heading.Margin = new Thickness(2, 0, 12, 0);
        _body = new Border { Margin = new Thickness(0, 12, 0, 0), ClipToBounds = true };
        _previous = PreviewButton("‹", L("Önceki dosya", "Previous file", "الملف السابق"), () => Move(-1));
        _next = PreviewButton("›", L("Sonraki dosya", "Next file", "الملف التالي"), () => Move(1));
        _play = PreviewButton(PlayLabel, PlayLabel, TogglePlayback);
        _play.Width = double.NaN;
        _play.MinWidth = 80;
        var toolbar = new DockPanel();
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _previous, _next, _play }) controls.Children.Add(button);
        DockPanel.SetDock(controls, Dock.Right);
        toolbar.Children.Add(controls);
        toolbar.Children.Add(_heading);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(_body);
        Content = root;

        Loaded += (_, _) => LoadFile();
        Closed += (_, _) => StopPreview();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            var rtl = FlowDirection == FlowDirection.RightToLeft;
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Left: Move(rtl ? 1 : -1); break;
                case Key.Right: Move(rtl ? -1 : 1); break;
                default: return;
            }
            e.Handled = true;
        };
    }

    private static string PlayLabel => L("Oynat", "Play", "تشغيل");
    private static string Unavailable => L("Önizleme kullanılamıyor", "Preview unavailable", "المعاينة غير متاحة");

    private static Button PreviewButton(string content, string name, Action action)
    {
        var button = new Button { Content = content, Margin = new Thickness(2, 0, 0, 0), Width = 34, Height = 32 };
        button.SetResourceReference(StyleProperty, "WidgetIconButton");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private void Move(int step)
    {
        var index = _index + step;
        if (index < 0 || index >= _files.Length) return;
        _index = index;
        LoadFile();
    }

    private void StopPreview()
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
        if (_media is { } media)
        {
            _media = null;
            media.Close();
        }
        _playing = false;
        _play.Content = PlayLabel;
        AutomationProperties.SetName(_play, PlayLabel);
        _play.Visibility = Visibility.Collapsed;
    }

    private async void LoadFile()
    {
        StopPreview();
        var file = _files[_index];
        Title = L("Önizleme", "Preview", "معاينة") + " — " + file.Name;
        _heading.Text = file.Name;
        _heading.ToolTip = file.Name;
        _previous.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _files.Length - 1;
        _body.Child = Message(L("Yükleniyor…", "Loading…", "جارٍ التحميل…"));
        _load = new CancellationTokenSource();
        var token = _load.Token;
        try
        {
            if (Path.GetExtension(file.Path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".wmv" or ".mp3" or ".wav" or ".m4a" or ".aac" or ".wma" or ".flac")
            {
                ShowMedia(file);
                return;
            }

            var result = await Task.Run(() => Read(file, token), token);
            if (token.IsCancellationRequested) return;
            _body.Child = result switch
            {
                BitmapSource picture => new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly },
                string text => TextPreview(text),
                _ => Message(Unavailable)
            };
            if (Path.GetExtension(file.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && result is BitmapSource)
                _heading.Text = file.Name + " · " + L("İlk sayfa", "First page", "الصفحة الأولى");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                   or InvalidOperationException or FormatException or COMException)
        {
            if (!token.IsCancellationRequested)
            {
                StopPreview();
                _body.Child = Message(Unavailable);
            }
        }
    }

    private static async Task<object?> Read(FileEntry file, CancellationToken token)
    {
        var extension = Path.GetExtension(file.Path).ToLowerInvariant();
        var pdf = extension == ".pdf";
        var image = extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".ico" or ".webp";
        var text = file.Kind == FileKind.Code || extension is ".txt" or ".log" or ".csv";
        if (!image && !text && !pdf) return null;

        using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (text)
        {
            using var reader = new StreamReader(stream);
            var chars = new char[TextLimit + 1];
            var count = await reader.ReadBlockAsync(chars.AsMemory(), token);
            return new string(chars, 0, Math.Min(count, TextLimit)) + (count > TextLimit ? Environment.NewLine + "…" : "");
        }

        if (stream.Length > DocumentByteLimit) return null;
        if (pdf)
        {
            using var source = stream.AsRandomAccessStream();
            var document = await PdfDocument.LoadFromStreamAsync(source).AsTask(token);
            if (document.PageCount == 0) return null;
            using var page = document.GetPage(0);
            using var output = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions();
            if (page.Size.Width >= page.Size.Height) options.DestinationWidth = ImageEdge;
            else options.DestinationHeight = ImageEdge;
            await page.RenderToStreamAsync(output, options).AsTask(token);
            output.Seek(0);
            using var raster = output.AsStreamForRead();
            return Bitmap(raster);
        }

        return Bitmap(stream);
    }

    private static BitmapSource Bitmap(Stream stream)
    {
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        var landscape = frame.PixelWidth >= frame.PixelHeight;
        var edge = Math.Max(frame.PixelWidth, frame.PixelHeight);
        stream.Position = 0;
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.StreamSource = stream;
        picture.CacheOption = BitmapCacheOption.OnLoad;
        if (edge > ImageEdge)
        {
            if (landscape) picture.DecodePixelWidth = ImageEdge;
            else picture.DecodePixelHeight = ImageEdge;
        }
        picture.EndInit();
        picture.Freeze();
        return picture;
    }

    private static FrameworkElement TextPreview(string value)
    {
        var box = new TextBox
        {
            Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"),
            FontSize = 13, Padding = new Thickness(10), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        box.SetResourceReference(ForegroundProperty, "TextPrimary");
        return box;
    }

    private static TextBlock Message(string caption)
    {
        var message = FilesWindow.Text(caption, 14, brushKey: "TextSecondary");
        message.HorizontalAlignment = HorizontalAlignment.Center;
        return message;
    }

    private void ShowMedia(FileEntry file)
    {
        var media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform };
        media.MediaFailed += (_, _) =>
        {
            if (!ReferenceEquals(_media, media)) return;
            StopPreview();
            _body.Child = Message(Unavailable);
        };
        media.MediaEnded += (_, _) =>
        {
            if (!ReferenceEquals(_media, media)) return;
            SetPlayback(false);
            media.Position = TimeSpan.Zero;
        };
        _media = media;
        // The user starts playback explicitly, so stepping through files stays silent.
        _body.Child = new Grid { Children = { Message(file.Kind == FileKind.Audio ? FileKinds.Name(FileKind.Audio) : ""), media } };
        _play.Visibility = Visibility.Visible;
        media.Source = new Uri(file.Path, UriKind.Absolute);
    }

    private void TogglePlayback() => SetPlayback(!_playing);

    private void SetPlayback(bool play)
    {
        if (_media is null) return;
        if (play) _media.Play();
        else _media.Pause();
        _playing = play;
        var text = play ? L("Duraklat", "Pause", "إيقاف مؤقت") : PlayLabel;
        _play.Content = text;
        AutomationProperties.SetName(_play, text);
    }
}
