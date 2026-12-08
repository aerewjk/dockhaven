using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dockhaven.Services;

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, byte[] Digest)
{
    private const long MaximumInstallerSize = 256 * 1024 * 1024;
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10}_is1";
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    static ReleaseUpdate() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("Dockhaven-Updater");

    internal static string? Repository { get; } = typeof(ReleaseUpdate).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(item => item.Key == "UpdateRepository")?.Value;

    internal static bool IsRepository(string? repository) => repository is not null &&
        Regex.IsMatch(repository, @"\A[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+\z") &&
        repository.Split('/')[1] is not ("." or "..");

    internal static bool IsInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string location &&
            string.Equals(Path.Combine(location, "Dockhaven.exe"), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    }

    internal static Task<ReleaseUpdate?> CheckAsync(string repository, Version current, bool installed) =>
        CheckAsync(Client, repository, current, installed);

    internal static async Task<ReleaseUpdate?> CheckAsync(HttpClient client, string repository, Version current, bool installed)
    {
        if (!IsRepository(repository)) throw new ArgumentException("Invalid GitHub repository.", nameof(repository));
        using var response = await client.GetAsync($"https://api.github.com/repos/{repository}/releases/latest");
        if (response.StatusCode == HttpStatusCode.NotFound) throw new IOException("The public release feed is unavailable.");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var release = document.RootElement;
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}" || version <= current)
            return null;

        var name = installed ? $"Dockhaven-Setup-{version}.exe" : "Dockhaven.exe";
        var download = new Uri($"https://github.com/{repository}/releases/download/{tag}/{name}");
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded" ||
                !string.Equals(asset.GetProperty("browser_download_url").GetString(), download.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                continue;
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (size is > 0 and <= MaximumInstallerSize && digest is not null &&
                Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z"))
                return new(version, download, size, Convert.FromHexString(digest[7..]));
        }
        throw new InvalidDataException("The release has no verifiable Dockhaven download.");
    }

    internal Task DownloadAsync(string path) => DownloadAsync(Client, path);

    internal async Task DownloadAsync(HttpClient client, string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != Size)
            throw new InvalidDataException("The installer size does not match the release.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long written = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
        {
            written += read;
            if (written > Size) throw new InvalidDataException("The installer exceeds the release size.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
        }
        if (written != Size || !hash.GetHashAndReset().AsSpan().SequenceEqual(Digest))
            throw new InvalidDataException("The installer failed release verification.");
    }
}
