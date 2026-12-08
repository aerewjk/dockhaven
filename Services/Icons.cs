using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal static class Icons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static ImageSource? Get(string target)
    {
        if (Cache.TryGetValue(target, out var stored)) return stored;
        if (Cache.Count >= 128) Cache.Clear();
        ImageSource? source = InstalledApp.IsShellTarget(target) ? ApplicationIconProvider.GetForFile(target) : BrandIcons.ForProgram(target);
        if (Path.IsPathFullyQualified(target) && File.Exists(target)
            && SHGetFileInfo(target, 0, out var info, (uint)Marshal.SizeOf<IconInfo>(), 0x100) != 0 && info.Icon != 0)
        {
            try
            {
                source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
            }
            finally { DestroyIcon(info.Icon); }
        }
        Cache[target] = source;
        return source;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconInfo
    {
        internal nint Icon;
        internal int Index;
        internal uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] internal string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfo(string path, uint attributes, out IconInfo info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
