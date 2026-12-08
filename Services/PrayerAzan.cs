using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Dockhaven.Services;

/// <summary>
/// The azan at the time of Dhuhr and Maghrib. The Sunni azan is a CC0 recording that is part of the app; it is copied next
/// to the settings the first time it is played, because the player needs a real file. For the Shia methods the app plays
/// "azan-shia.mp3" from the settings folder when you have put one there (a recording you have the right to use), and the
/// built-in azan otherwise.
/// </summary>
internal static class PrayerAzan
{
    /// <summary>The prayers the azan plays for.</summary>
    internal static readonly string[] Prayers = ["Dhuhr", "Maghrib"];

    private static MediaPlayer? _player;

    internal static bool IsPlaying => _player is not null;

    private static string ShiaFile => Path.Combine(App.DataDirectory, "azan-shia.mp3");

    /// <summary>The file to play and where in it the azan starts.</summary>
    internal static (string Path, double Start) EnsureFile()
    {
        if (PrayerTimes.IsShia && File.Exists(ShiaFile) && new FileInfo(ShiaFile).Length > 100_000) return (ShiaFile, 5);
        var path = Path.Combine(App.DataDirectory, "azan-sunni.mp3");
        if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) return (path, 0);
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Audio/azan-sunni.mp3", UriKind.Absolute))
            ?? throw new FileNotFoundException("The azan recording is missing.");
        using var source = stream.Stream;
        Directory.CreateDirectory(App.DataDirectory);
        using var target = File.Create(path);
        source.CopyTo(target);
        return (path, 0);
    }

    /// <summary>Plays the azan; <paramref name="ended"/> runs when it finishes or is stopped.</summary>
    internal static void Play(Action ended, double volume = 0.9)
    {
        Stop();
        try
        {
            var player = new MediaPlayer { Volume = volume };
            player.MediaEnded += (_, _) => { if (ReferenceEquals(_player, player)) Stop(); ended(); };
            player.MediaFailed += (_, e) => { AppLog.Write("Azan could not be played: " + e.ErrorException.Message); if (ReferenceEquals(_player, player)) Stop(); ended(); };
            var (file, start) = EnsureFile();
            if (start > 0) player.MediaOpened += (_, _) => player.Position = TimeSpan.FromSeconds(start); // some recordings start with a few quiet seconds
            player.Open(new Uri(file));
            _player = player;
            player.Play();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("Azan could not be started: " + ex.Message);
            ended();
        }
    }

    internal static void Stop()
    {
        var player = _player;
        _player = null;
        player?.Close();
    }
}
