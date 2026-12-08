using System.IO;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal static class CustomDockIcons
{
    public static string? PathFor(IReadOnlyDictionary<string, string>? icons, string target) =>
        icons?.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item.Key, target)).Value;

    public static BitmapSource? Find(IReadOnlyDictionary<string, string>? icons, string target) =>
        PathFor(icons, target) is { } path ? Read(path) : null;

    public static BitmapSource? Read(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 128;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            return null;
        }
    }
}
