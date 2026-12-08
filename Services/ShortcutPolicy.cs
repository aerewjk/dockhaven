using System.IO;
using System.Text.Json.Nodes;

namespace Dockhaven.Services;

/// <summary>
/// What a dock shortcut or pin may point to. A restored backup (which people share) or a hand-edited settings file must not
/// be able to start a script, a network (UNC) program or an arbitrary command line from the dock.
/// </summary>
internal static class ShortcutPolicy
{
    private static readonly HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase)
    { ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".reg", ".scr", ".pif", ".com", ".cpl", ".jar" };

    internal static bool Allowed(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        if (InstalledApp.IsShellTarget(target)) return true;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return true;
        if (target.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(target)) return false;
        return !Scripts.Contains(Path.GetExtension(target));
    }

    /// <summary>
    /// Cleans a settings file that came from outside: removes shortcuts and pins that are not <see cref="Allowed"/> and empties
    /// every "Arguments" next to a target, so a backup can never carry a command line.
    /// </summary>
    internal static byte[] Clean(byte[] json)
    {
        var root = JsonNode.Parse(json);
        if (root is null) return json;
        Walk(root);
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Walk(JsonNode node)
    {
        switch (node)
        {
            case JsonArray array:
                for (var i = array.Count - 1; i >= 0; i--)
                {
                    if (array[i] is JsonObject item && Target(item) is { } target && !Allowed(target)) { array.RemoveAt(i); continue; }
                    if (array[i] is { } child) Walk(child);
                }
                break;
            case JsonObject obj:
                if (Target(obj) is not null)
                    foreach (var key in obj.Select(p => p.Key).Where(k => k.Equals("Arguments", StringComparison.OrdinalIgnoreCase)).ToList())
                        obj[key] = null;
                foreach (var child in obj.Select(p => p.Value).OfType<JsonNode>().ToList()) Walk(child);
                break;
        }
    }

    private static string? Target(JsonObject obj) =>
        obj.FirstOrDefault(p => p.Key.Equals("Target", StringComparison.OrdinalIgnoreCase)).Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
