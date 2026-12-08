using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Dockhaven.Services;

internal static class ClipboardOcr
{
    internal static async Task<string> Read(BitmapSource image, Language language)
    {
        var engine = OcrEngine.TryCreateFromLanguage(language);
        if (engine is null) return "";
        var scale = (double)OcrEngine.MaxImageDimension / Math.Max(image.PixelWidth, image.PixelHeight);
        if (scale < 1) image = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
        var pixels = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var stride = checked(pixels.PixelWidth * 4);
        var data = new byte[checked(stride * pixels.PixelHeight)];
        pixels.CopyPixels(data, stride, 0);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(data.AsBuffer(), BitmapPixelFormat.Bgra8,
            pixels.PixelWidth, pixels.PixelHeight, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(line =>
        {
            var words = line.Words;
            if (language.LayoutDirection != LanguageLayoutDirection.Rtl || words.Count < 2 ||
                !line.Text.Any(c => c is >= '\u0621' and <= '\u064a') ||
                words[0].BoundingRect.X >= words[^1].BoundingRect.X) return line.Text;
            // Windows sometimes reports Arabic words in increasing screen X. Keep embedded Latin runs together.
            var logical = new List<string>();
            var latin = new Stack<string>();
            foreach (var word in words.Reverse())
            {
                if (!word.Text.Any(c => c is >= '\u0600' and <= '\u06ff')) { latin.Push(word.Text); continue; }
                while (latin.TryPop(out var token)) logical.Add(token);
                logical.Add(word.Text);
            }
            while (latin.TryPop(out var token)) logical.Add(token);
            return string.Join(" ", logical);
        }));
    }
}
