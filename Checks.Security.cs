using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>The guards for shared backups, shortcuts and files received from a phone.</summary>
    internal static void CheckSecurityPolicies(TextWriter log)
    {
        void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException("Security check failed: " + what); }
        var b = ((char)92).ToString(); // backslash
        Need(!ShortcutPolicy.Allowed(b + b + "host" + b + "share" + b + "run.exe"), "UNC target allowed");
        Need(!ShortcutPolicy.Allowed("C:" + b + "Temp" + b + "x.ps1") && !ShortcutPolicy.Allowed("C:" + b + "Temp" + b + "x.hta"), "script target allowed");
        Need(!ShortcutPolicy.Allowed("calc.exe"), "relative target allowed");
        Need(ShortcutPolicy.Allowed(Path.Combine(Environment.SystemDirectory, "notepad.exe")) && ShortcutPolicy.Allowed("https://example.com"), "normal targets blocked");

        // A backup that tries to bring a command line and a script into the dock.
        var evil = System.Text.Json.JsonSerializer.Serialize(new
        {
            Shortcuts = new object[]
            {
                new { Name = "A", Target = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c calc" },
                new { Name = "B", Target = Path.Combine(Path.GetTempPath(), "run.bat"), Arguments = (string?)null },
                new { Name = "C", Target = ((char)92).ToString() + ((char)92) + "host" + ((char)92) + "share" + ((char)92) + "a.exe", Arguments = (string?)null }
            }
        });
        var cleaned = JsonNode.Parse(Encoding.UTF8.GetString(ShortcutPolicy.Clean(Encoding.UTF8.GetBytes(evil))))!["Shortcuts"]!.AsArray();
        Need(cleaned.Count == 1 && cleaned[0]!["Arguments"] is null, "backup shortcuts were not cleaned");

        Need(PhoneShare.Defang("invoice.EXE") == "invoice.EXE.txt" && PhoneShare.Defang("photo.jpg") == "photo.jpg", "risky phone files not defanged");
        Need(PhoneShare.SafeName("NUL.txt") == "_NUL.txt" && PhoneShare.SafeName("COM¹.bin") == "_COM¹.bin", "Windows device names were not neutralized");

        // Exporting a backup leaves the note and the private calendar link out.
        var folder = Path.Combine(Path.GetTempPath(), "dockhaven-sec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "feature-settings.json"), """{"Widgets":{"Note":"secret note","CalendarFeedUrl":"https://x/private.ics","WeatherCity":"Oslo"}}""");
            var zip = Path.Combine(folder, "b.zip");
            SettingsBackup.Export(folder, zip);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
            {
                var text = reader.ReadToEnd();
                Need(!text.Contains("secret note") && !text.Contains("private.ics") && text.Contains("Oslo"), "backup export kept private text");
            }
            var previousBackup = File.ReadAllBytes(zip);
            File.WriteAllText(Path.Combine(folder, "feature-settings.json"), "{\"Note\":\"private\", \"CalendarFeedUrl\":\"https://x/private.ics\"");
            var rejected = false;
            try { SettingsBackup.Export(folder, zip); }
            catch (InvalidDataException) { rejected = true; }
            Need(rejected && File.ReadAllBytes(zip).AsSpan().SequenceEqual(previousBackup), "malformed settings were exported or replaced an existing backup");
        }
        finally { Directory.Delete(folder, true); }
        log.WriteLine("PASS Shared backups, shortcuts and phone files are guarded.");
    }
}
