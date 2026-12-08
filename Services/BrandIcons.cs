using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>The dock's own pictures for Start (the blue logo), Settings (the grey gear) and File Explorer (the two-tone face).</summary>
internal static class BrandIcons
{
    private static readonly Dictionary<string, ImageSource> Loaded = [];

    public static ImageSource Start => Load("start");
    public static ImageSource Settings => Load("settings");
    public static ImageSource Explorer => Load("files");

    private static ImageSource Load(string name)
    {
        if (Loaded.TryGetValue(name, out var image)) return image;
        var bitmap = new BitmapImage(new Uri($"pack://application:,,,/Assets/Icons/{name}.png", UriKind.Absolute));
        bitmap.Freeze();
        Loaded[name] = bitmap;
        return bitmap;
    }

    /// <summary>The File Explorer picture when <paramref name="path"/> is explorer.exe, otherwise null.</summary>
    public static ImageSource? ForProgram(string path) =>
        string.Equals(System.IO.Path.GetFileName(path), "explorer.exe", StringComparison.OrdinalIgnoreCase) ? Explorer : null;
}

