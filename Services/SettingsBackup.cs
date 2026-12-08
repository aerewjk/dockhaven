using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>Saves your dock settings to one zip file and restores them. Only the settings files are included.</summary>
internal static class SettingsBackup
{
    /// <summary>The only files a backup holds (and the only names a restore accepts).</summary>
    internal static readonly string[] Files = ["settings.json", "feature-settings.json", "desktop-widgets.json", "launchpad.json"];

    public static int Export(string directory, string zipPath)
    {
        var count = 0;
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var name in Files)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;
            // The files can be open in the dock at this moment; reading with sharing avoids a lock error.
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            if (name == "feature-settings.json") target.Write(WithoutPrivate(source));
            else source.CopyTo(target);
            count++;
        }
        return count;
    }

    /// <summary>The note text and the private calendar link stay on this PC: a backup is often shared.</summary>
    private static byte[] WithoutPrivate(Stream source)
    {
        using var memory = new MemoryStream();
        source.CopyTo(memory);
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(memory.ToArray()) is not System.Text.Json.Nodes.JsonObject root) return memory.ToArray();
            Scrub(root);
            return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (JsonException) { return memory.ToArray(); }
    }

    private static void Scrub(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (key.Equals("Note", StringComparison.OrdinalIgnoreCase) || key.Equals("CalendarFeedUrl", StringComparison.OrdinalIgnoreCase)) obj[key] = null;
                else if (obj[key] is { } child) Scrub(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) Scrub(child);
    }

    /// <summary>Restores a backup into <paramref name="directory"/>. The current files are first copied to a "backup-before-restore" folder.</summary>
    public static int Import(string directory, string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var wanted = zip.Entries.Where(entry => Files.Contains(entry.FullName, StringComparer.Ordinal)).ToList();
        if (wanted.Count == 0) throw new InvalidDataException("This file holds no Dockhaven settings.");
        // Check every file is valid JSON before anything is replaced.
        var contents = new Dictionary<string, byte[]>();
        foreach (var entry in wanted)
        {
            if (entry.Length > 8 * 1024 * 1024) throw new InvalidDataException("A settings file is too large.");
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            using var _ = JsonDocument.Parse(memory.ToArray());
            // A backup is shared between people: it must never bring a command line or a script into the dock.
            contents[entry.FullName] = ShortcutPolicy.Clean(memory.ToArray());
        }
        var safety = Path.Combine(directory, "backup-before-restore");
        Directory.CreateDirectory(safety);
        foreach (var (name, bytes) in contents)
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path)) File.Copy(path, Path.Combine(safety, name), overwrite: true);
            File.WriteAllBytes(path, bytes);
        }
        return contents.Count;
    }
}
