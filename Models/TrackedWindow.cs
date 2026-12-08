namespace Dockhaven.Models;

public sealed record TrackedWindow(nint Handle, string Title, string? ExecutablePath, bool HasNotification = false, string? AppId = null)
{
    internal bool MatchesTarget(string target) =>
        string.Equals(ExecutablePath, target, StringComparison.OrdinalIgnoreCase) ||
        (AppId is not null && Services.InstalledApp.IsShellTarget(target) &&
         target.AsSpan(Services.InstalledApp.ShellPrefix.Length).Equals(AppId, StringComparison.OrdinalIgnoreCase));
}
