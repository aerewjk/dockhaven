using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Internet check: pings 1.1.1.1 and falls back to a TCP connection if it doesn't reply.
/// The router probe uses ICMP only.
/// </summary>
public sealed class InternetWidget : DockWidget
{
    private const int Samples = 40;
    private const int TimeoutMs = 2000;
    private static readonly IPAddress Internet = IPAddress.Parse("1.1.1.1");
    private static readonly System.Windows.Media.Brush Green = Ui.Solid("#FF30D158");
    private static readonly System.Windows.Media.Brush Yellow = Ui.Solid("#FFFFD60A");
    private static readonly System.Windows.Media.Brush Red = Ui.Solid("#FFFF453A");

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly System.Windows.Shapes.Ellipse _dot = new() { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title;
    private readonly TextBlock _caption;
    private readonly StackPanel _card = new();
    private readonly StackPanel _details = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    // -1 marks a failed connectivity check.
    private readonly List<long> _internet = [];
    private bool _viaTcp;
    private long _router = -2;
    private bool _busy;

    public InternetWidget()
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Ui.Text("…", 12, FontWeights.SemiBold);
        _title.FlowDirection = FlowDirection.LeftToRight;
        _caption = Ui.Text(UiText.Get("NetChecking"), 10, brushKey: "TextSecondary");
        text.Children.Add(_title);
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _tile.Width = 96;
        _popup = new WidgetPopup(_tile);
        _dot.Fill = Yellow;
        _card.Children.Add(Ui.Header(UiText.Get("NetTitle"), () => _popup.Close()));
        _card.Children.Add(_details);
        _timer.Tick += (_, _) => _ = CheckAsync();
        UiText.Current.PropertyChanged += (_, _) => Render();
    }

    public override string Id => WidgetIds.Internet;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        _ = CheckAsync();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (!live)
        {
            _timer.Stop();
            return;
        }
        _ = CheckAsync();
        _timer.Start();
    }

    private static async Task<long> PingAsync(IPAddress address)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, TimeoutMs);
            return reply.Status == IPStatus.Success ? Math.Max(1, reply.RoundtripTime) : -1;
        }
        catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException)
        {
            return -1;
        }
    }

    internal static async Task<(long Latency, bool ViaTcp)> ProbeInternetAsync(Task<long> ping, IPEndPoint fallback)
    {
        var latency = await ping;
        if (latency >= 0) return (latency, false);

        using var timeout = new CancellationTokenSource(TimeoutMs);
        var start = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient(fallback.AddressFamily);
            await client.ConnectAsync(fallback, timeout.Token);
            return (Math.Max(1, start.ElapsedMilliseconds), true);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return (-1, false);
        }
    }

    /// <summary>The first IPv4 gateway of a network adapter that is up (the router), or null.</summary>
    private static IPAddress? Gateway() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().GatewayAddresses)
        .Select(g => g.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

    private async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var gateway = await Task.Run(Gateway);
            var internetTask = ProbeInternetAsync(PingAsync(Internet), new IPEndPoint(Internet, 443));
            var routerTask = gateway is null ? Task.FromResult(-2L) : PingAsync(gateway);
            var (latency, viaTcp) = await internetTask;
            _viaTcp = viaTcp;
            _internet.Add(latency);
            if (_internet.Count > Samples) _internet.RemoveAt(0);
            _router = await routerTask;
            Render();
        }
        finally
        {
            _busy = false;
        }
    }

    private void Render()
    {
        if (_internet.Count == 0) return;
        RenderStatus(_internet[^1]);
        if (_popup.IsOpen) BuildDetails();
    }

    internal void RenderStatus(long latency)
    {
        var connected = latency >= 0;
        var status = UiText.Get(connected ? "NetOnline" : "NetOffline");
        _title.Text = $"{Math.Max(0, latency)} ms";
        _caption.Text = status;
        _caption.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        _dot.Fill = Green;
        _dot.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_tile, $"{status}, {_title.Text}");
    }

    private void BuildDetails()
    {
        _details.Children.Clear();
        _details.Children.Add(Line(UiText.Get(_viaTcp ? "NetInternetTcp" : "NetInternet"), _internet.Count > 0 ? _internet[^1] : -1));
        _details.Children.Add(Line(UiText.Get("NetRouter"), _router));
        _details.Children.Add(Chart());
        var ok = _internet.Where(v => v >= 0).ToList();
        var lost = _internet.Count == 0 ? 0 : 100.0 * (_internet.Count - ok.Count) / _internet.Count;
        var summary = ok.Count > 0
            ? UiText.Format("NetSummary", Math.Round(ok.Average()), ok.Max(), Math.Round(lost))
            : UiText.Format("NetSummaryNone", Math.Round(lost));
        var stats = Ui.Text(summary, 11, brushKey: "TextSecondary");
        stats.Margin = new Thickness(0, 8, 0, 0);
        _details.Children.Add(stats);
    }

    private static FrameworkElement Line(string name, long ms)
    {
        var good = ms >= 0;
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = ms == -2 ? Yellow : good ? (ms > 150 ? Yellow : Green) : Red, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var value = Ui.Text(ms == -2 ? "–" : good ? ms + " ms" : UiText.Get("NetLost"), 12, FontWeights.SemiBold);
        DockPanel.SetDock(value, Dock.Right);
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(value);
        row.Children.Add(dot);
        row.Children.Add(Ui.Text(name, 12));
        return row;
    }

    /// <summary>One bar per recent ping, taller for slower replies; a lost ping is a short red bar.</summary>
    private FrameworkElement Chart()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Height = 44, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var ms in _internet)
        {
            var lost = ms < 0;
            var height = lost ? 44 : Math.Clamp(6 + ms / 200.0 * 38, 6, 44);
            panel.Children.Add(new Border
            {
                Width = 6,
                Height = height,
                Margin = new Thickness(0, 0, 2, 0),
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = lost ? Red : ms > 150 ? Yellow : Green,
                Opacity = lost ? 0.55 : 1
            });
        }
        return panel;
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            BuildDetails();
            _popup.SetContent(_card, 340);
        }
        _popup.Toggle();
    }
}
