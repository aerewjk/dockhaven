using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Files;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckFilesPreview(App app, FilesWindow files, string folder, TextWriter log)
    {
        var list = PreviewVisuals(files).OfType<ItemsControl>()
            .Single(element => element.Focusable && VirtualizingPanel.GetIsVirtualizing(element));
        files.Activate();
        if (!list.Focus()) throw new InvalidOperationException("Could not focus the Files list for preview.");
        Raise(list, Key.Home);
        Raise(list, Key.Space);
        var preview = app.Windows.OfType<FilePreviewWindow>().Single();
        await Until(() => PreviewText(preview) is "Dockhaven" or "Second preview", "Space did not render plain text in Files Preview.");
        var first = PreviewText(preview);
        Raise(preview, preview.FlowDirection == FlowDirection.RightToLeft ? Key.Left : Key.Right);
        await Until(() => PreviewText(preview) is { } text && text != first, "Arrow navigation did not render the next file.");
        Raise(preview, Key.Escape);
        if (app.Windows.OfType<FilePreviewWindow>().Any()) throw new InvalidOperationException("Escape left Files Preview open.");
        log.WriteLine("PASS Files Space preview rendered plain text, moved to the next file and closed on Escape.");

        var png = Path.Combine(folder, "fixture.png");
        using (var output = File.Create(png))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)));
            encoder.Save(output);
        }
        var pdf = Path.Combine(folder, "fixture.pdf");
        WritePreviewPdf(pdf);
        FileEntry Fixture(string path) => new() { Name = Path.GetFileName(path), Path = path, Kind = FileKinds.Of(path) };
        FileEntry[] formats = [Fixture(png), Fixture(pdf)];
        var pictures = new FilePreviewWindow(files, formats, formats[0]);
        pictures.Show();
        try
        {
            await Until(() => PreviewImage(pictures)?.PixelWidth == 2, "Files Preview did not decode the PNG.");
            Raise(pictures, pictures.FlowDirection == FlowDirection.RightToLeft ? Key.Left : Key.Right);
            await Until(() => PreviewImage(pictures)?.PixelWidth > 2, "Files Preview did not render the first PDF page.");
        }
        finally { pictures.Close(); }
        log.WriteLine("PASS Files Preview decoded a PNG and rendered the first page of a PDF.");

        static string? PreviewText(Window window) => PreviewVisuals(window).OfType<TextBox>().SingleOrDefault()?.Text;
        static BitmapSource? PreviewImage(Window window) => PreviewVisuals(window).OfType<Image>().SingleOrDefault()?.Source as BitmapSource;

        static void Raise(FrameworkElement element, Key key) => element.RaiseEvent(new KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(element)!, Environment.TickCount, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        static async Task Until(Func<bool> condition, string error)
        {
            for (var attempt = 0; attempt < 80; attempt++)
            {
                if (condition()) return;
                await Task.Delay(25);
            }
            throw new InvalidOperationException(error);
        }
    }

    private static void WritePreviewPdf(string path)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 180 240] /Resources << >> >>"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (var body in objects)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), Encoding.ASCII);
    }

    private static IEnumerable<DependencyObject> PreviewVisuals(DependencyObject current)
    {
        yield return current;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(current); index++)
            foreach (var child in PreviewVisuals(VisualTreeHelper.GetChild(current, index))) yield return child;
    }
}
