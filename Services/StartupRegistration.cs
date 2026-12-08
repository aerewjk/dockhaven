using System.IO;
using System.Security;

namespace Dockhaven.Services;

public sealed class StartupRegistration
{
    public (bool Enabled, string? Error) Read()
    {
        try { return (Dockhaven.Preferences.StartsAtLogin(), null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return (false, UiText.Get("StartupReadError"));
        }
    }

    public string? SetEnabled(bool enabled)
    {
        try { Dockhaven.Preferences.SetStartup(enabled); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return UiText.Get("StartupWriteError");
        }
    }
}
