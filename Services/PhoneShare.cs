using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Dockhaven.Services;

/// <summary>
/// Files between the PC and a phone on the same Wi-Fi, with no app and no account: the phone opens a link (from a QR
/// code) in its browser, downloads the files that were put on the shelf and can send files back. The link holds a
/// random secret, the server only runs while the window is open (or 15 minutes after the last request), and it only
/// ever serves the files that were handed to it. Plain HTTP: anyone who can read the Wi-Fi traffic can read the link.
/// </summary>
internal sealed class PhoneShare : IDisposable
{
    private const long MaxUpload = 4L * 1024 * 1024 * 1024;

    private const long MaxSession = 8L * 1024 * 1024 * 1024;
    private static readonly HashSet<string> Risky = new(StringComparer.OrdinalIgnoreCase)
    { ".exe", ".scr", ".com", ".pif", ".lnk", ".url", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".msi", ".msix", ".msp", ".jar", ".reg", ".dll", ".cpl", ".appx" };

    // Only the adapter whose address is in the QR code listens (never every network card), and only a few connections at a time.
    private TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly SemaphoreSlim _slots = new(16);
    private long _received;
    private readonly string _token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    private readonly string[] _files;
    private readonly string _folder;
    private readonly CancellationTokenSource _stop = new();
    private DateTime _lastUse = DateTime.UtcNow;

    /// <summary>The name of a file the phone sent (already saved in the folder).</summary>
    public event Action<string>? Received;

    /// <summary>Folder for files that arrive from the phone.</summary>
    public static string DefaultFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Dockhaven Received");

    public string Folder => _folder;
    public string Url { get; private set; } = "";

    public PhoneShare(IEnumerable<string> files, string? folder = null)
    {
        _files = files.Where(File.Exists).ToArray(); // folders are not sent
        _folder = folder ?? DefaultFolder;
    }

    public int FileCount => _files.Length;

    public void Start(string? address = null)
    {
        var where = address ?? LanAddress();
        _listener = new TcpListener(IPAddress.Parse(where), 0);
        _listener.Start();
        Url = $"http://{where}:{((IPEndPoint)_listener.LocalEndpoint).Port}/{_token}";
        _ = Accept();
        _ = Expire();
    }

    private async Task Expire()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), _stop.Token);
                if (DateTime.UtcNow - _lastUse > TimeSpan.FromMinutes(15)) { Dispose(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            if (!IsLocal(client) || !_slots.Wait(0)) { client.Dispose(); continue; }
            _ = Task.Run(async () => { try { await Handle(client); } finally { _slots.Release(); } });
        }
    }

    /// <summary>Only phones and PCs on a home or office network (private ranges) may connect, never the internet.</summary>
    private static bool IsLocal(TcpClient client)
    {
        try
        {
            if ((client.Client.RemoteEndPoint as IPEndPoint)?.Address is not { } ip) return false;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            var b = ip.GetAddressBytes();
            return ip.AddressFamily == AddressFamily.InterNetwork && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return false; }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeSpan.FromMinutes(30)); // a big file over slow Wi-Fi
                var stream = client.GetStream();
                using var headTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                headTimeout.CancelAfter(TimeSpan.FromSeconds(10)); // a request line that never arrives holds nothing for long
                var (head, rest) = await ReadHead(stream, headTimeout.Token);
                if (head is null) return;
                var lines = head.Split("\r\n");
                var request = lines[0].Split(' ');
                if (request.Length < 2) return;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1))
                    if (line.IndexOf(':') is > 0 and var colon) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                var (path, query) = request[1].Split('?', 2) is { Length: 2 } parts ? (parts[0], parts[1]) : (request[1], "");
                await Route(stream, request[0], path.Trim('/').Split('/'), query, headers, rest, timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<(string? Head, byte[] Tail)> ReadHead(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        var used = 0;
        while (used < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(used), token);
            if (read == 0) return (null, []);
            used += read;
            var end = buffer.AsSpan(0, used).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return (Encoding.ASCII.GetString(buffer, 0, end), buffer[(end + 4)..used]);
        }
        return (null, []);
    }

    private async Task Route(NetworkStream stream, string method, string[] path, string query, Dictionary<string, string> headers, byte[] rest, CancellationToken token)
    {
        // Every address starts with the secret; anything else looks like nothing is here.
        if (path.Length == 0 || !string.Equals(path[0], _token, StringComparison.Ordinal)) { await Reply(stream, 404, "text/plain", "Not found", token); return; }
        _lastUse = DateTime.UtcNow; // only a request that knew the secret keeps the share open
        if (method == "GET" && path.Length == 1) { await Reply(stream, 200, "text/html; charset=utf-8", Page(), token); return; }
        if (method == "GET" && path.Length == 3 && path[1] == "f" && int.TryParse(path[2], out var index) && index >= 0 && index < _files.Length)
        {
            var info = new FileInfo(_files[index]);
            if (!info.Exists) { await Reply(stream, 404, "text/plain", "Not found", token); return; }
            var head = $"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {info.Length}\r\n"
                + $"Content-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(info.Name)}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), token);
            await using var file = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            await file.CopyToAsync(stream, token);
            return;
        }
        if (method is "PUT" or "POST" && path.Length == 2 && path[1] == "up")
        {
            if (!headers.TryGetValue("Content-Length", out var text) || !long.TryParse(text, out var length) || length < 0 || length > MaxUpload)
            { await Reply(stream, 413, "text/plain", "Too large", token); return; }
            var name = Defang(SafeName(query.Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "name") is { Length: 2 } pair ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "file"));
            if (Interlocked.Add(ref _received, length) > MaxSession)
            {
                Interlocked.Add(ref _received, -length);
                await Reply(stream, 413, "text/plain", "Too large", token);
                return;
            }
            var partial = Path.Combine(_folder, $".dockhaven-{Guid.NewGuid():N}.part");
            string target;
            var ownsPartial = false;
            try
            {
                Directory.CreateDirectory(_folder);
                await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsPartial = true;
                    var take = (int)Math.Min(rest.Length, length);
                    await file.WriteAsync(rest.AsMemory(0, take), token);
                    var left = length - take;
                    var buffer = new byte[81920];
                    while (left > 0)
                    {
                        var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), token);
                        if (read == 0) throw new IOException("The phone stopped sending.");
                        await file.WriteAsync(buffer.AsMemory(0, read), token);
                        left -= read;
                    }
                }
                target = PublishUpload(partial, name);
            }
            catch
            {
                Interlocked.Add(ref _received, -length);
                if (ownsPartial)
                {
                    try { File.Delete(partial); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                throw;
            }
            Received?.Invoke(Path.GetFileName(target));
            await Reply(stream, 200, "text/plain", "ok", token);
            return;
        }
        await Reply(stream, 404, "text/plain", "Not found", token);
    }

    private static async Task Reply(NetworkStream stream, int code, string type, string body, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var status = code switch { 200 => "OK", 404 => "Not Found", 413 => "Payload Too Large", _ => "Error" };
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n"), token);
        await stream.WriteAsync(bytes, token);
    }

    internal static string SafeName(string name)
    {
        name = Path.GetFileName(name.Replace('\\', '/'));
        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        name = name.Length > 150 ? name[^150..] : name;
        name = name.Trim().TrimEnd('.', ' ');
        var prefix = name.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        if (prefix is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (prefix.Length == 4 && (prefix.StartsWith("COM", StringComparison.Ordinal) || prefix.StartsWith("LPT", StringComparison.Ordinal)) &&
                prefix[3] is >= '0' and <= '9' or '¹' or '²' or '³'))
            return "_" + name;
        return name.Length == 0 ? "file" : name;
    }

    /// <summary>A program or script from a phone gets ".txt" added so one click in Downloads cannot run it.</summary>
    internal static string Defang(string name) => Risky.Contains(Path.GetExtension(name)) ? name + ".txt" : name;

    private string PublishUpload(string partial, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var i = 1; ; i++)
        {
            var target = Path.Combine(_folder, i == 1 ? name : $"{stem} ({i}){extension}");
            try { File.Move(partial, target); return target; }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
        }
    }

    private string Page()
    {
        string H(string text) => WebUtility.HtmlEncode(text);
        var arabic = UiText.Current.Language == Models.AppLanguage.Arabic;
        var html = new StringBuilder($"<!doctype html><html dir=\"{(arabic ? "rtl" : "ltr")}\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Dockhaven</title>"
            + "<style>body{font:17px system-ui,sans-serif;margin:0;padding:20px;background:#15161a;color:#fff}h1{font-size:22px}h2{font-size:15px;opacity:.7;margin:26px 0 8px}"
            + "a,label{display:block;padding:14px;margin:6px 0;border-radius:12px;background:#2a2c33;color:#fff;text-decoration:none;word-break:break-all}small{opacity:.6}#s div{padding:6px 2px}</style>"
            + "<h1>Dockhaven</h1>");
        if (_files.Length > 0)
        {
            html.Append($"<h2>{H(UiText.Get("PhoneToPhone"))}</h2>");
            for (var i = 0; i < _files.Length; i++)
            {
                var info = new FileInfo(_files[i]);
                html.Append($"<a href=\"/{_token}/f/{i}\" download>{H(info.Name)}<br><small>{info.Length / 1048576.0:0.#} MB</small></a>");
            }
        }
        html.Append($"<h2>{H(UiText.Get("PhoneToPc"))}</h2><label><input type=\"file\" id=\"f\" multiple hidden>{H(UiText.Get("PhonePick"))}</label><div id=\"s\"></div>"
            + "<script>f.onchange=async()=>{for(const x of f.files){const d=document.createElement('div');d.textContent='… '+x.name;s.append(d);"
            + $"try{{const r=await fetch('/{_token}/up?name='+encodeURIComponent(x.name),{{method:'PUT',body:x}});d.textContent=(r.ok?'✓ ':'✗ ')+x.name}}catch(e){{d.textContent='✗ '+x.name}}}}}}</script>");
        return html.ToString();
    }

    /// <summary>The PC's address on the Wi-Fi or cable that has a way out (not a virtual adapter).</summary>
    internal static string LanAddress()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet)) continue;
            var properties = nic.GetIPProperties();
            if (!properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
            if (properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork) is { } unicast) return unicast.Address.ToString();
        }
        return Dns.GetHostEntry(Dns.GetHostName()).AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? "127.0.0.1";
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _listener.Stop();
    }
}
