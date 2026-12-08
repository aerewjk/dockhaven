using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;

namespace Dockhaven.Services;

internal sealed class Latency : IDisposable
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
    private CancellationTokenSource? _run;
    internal long Value { get; private set; }
    internal event Action? Changed;

    internal Latency() => _timer.Tick += (_, _) => Refresh();

    internal void SetEnabled(bool enabled)
    {
        if (_timer.IsEnabled == enabled) return;
        if (enabled) { _timer.Start(); Refresh(); }
        else { _timer.Stop(); _run?.Cancel(); }
    }

    internal async void Refresh()
    {
        if (!_timer.IsEnabled || _run is not null) return;
        using var run = _run = new CancellationTokenSource();
        try
        {
            var latency = await Probe(run.Token);
            if (!run.IsCancellationRequested && latency != Value)
            {
                Value = latency;
                Changed?.Invoke();
            }
        }
        finally { _run = null; }
    }

    internal static async Task<long> Probe(CancellationToken cancellation)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), TimeSpan.FromMilliseconds(1200), cancellationToken: cancellation);
            if (reply.Status == IPStatus.Success) return Math.Max(1, reply.RoundtripTime);
        }
        catch (OperationCanceledException) { return 0; }
        catch (PingException) { }
        foreach (var ip in new[] { IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8") })
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            budget.CancelAfter(1200);
            using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            var clock = Stopwatch.StartNew();
            try { await socket.ConnectAsync(new IPEndPoint(ip, 443), budget.Token); return Math.Max(1, clock.ElapsedMilliseconds); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return 0; }
            catch (OperationCanceledException) { }
            catch (SocketException) { }
        }
        return 0;
    }

    public void Dispose() => SetEnabled(false);
}