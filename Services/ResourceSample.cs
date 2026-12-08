using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Dockhaven.Services;

internal static class ResourceSample
{
    private static Window? _window;
    internal static async Task<(double Cpu, long Peak, double Seconds)> Measure(TimeSpan duration, CancellationToken token)
    {
        using var process = Process.GetCurrentProcess();
        var start = process.TotalProcessorTime;
        var peak = process.WorkingSet64;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), token);
            process.Refresh();
            peak = Math.Max(peak, process.WorkingSet64);
        }
        return ((process.TotalProcessorTime - start).TotalSeconds * 100 / clock.Elapsed.TotalSeconds, peak, clock.Elapsed.TotalSeconds);
    }

    internal static async void Show(App app)
    {
        if (_window is not null) { _window.Activate(); return; }
        var cancel = new CancellationTokenSource();
        var result = new TextBlock { Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap,
            Text = app.T("Measuring Dockhaven for 60 seconds. You can switch to the desktop or another app.", "جارٍ قياس أداء الشريط لمدة ٦٠ ثانية. يمكنك الانتقال إلى سطح المكتب أو تطبيق آخر.") };
        var window = _window = new Window { Title = app.T("Dockhaven resource use", "استهلاك موارد الشريط"), Width = 360, SizeToContent = SizeToContent.Height,
            FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Content = result };
        window.Closed += (_, _) => { cancel.Cancel(); cancel.Dispose(); _window = null; };
        window.Show();
        try
        {
            var sample = await Measure(TimeSpan.FromSeconds(60), cancel.Token);
            result.Text = app.T($"Average CPU (one core) {sample.Cpu:F2}%\nPeak sampled working set {sample.Peak / 1048576d:F1} MiB",
                $"متوسط استخدام نواة واحدة {sample.Cpu:F2}%\nذروة الذاكرة المقاسة {sample.Peak / 1048576d:F1} ميبيبايت");
        }
        catch (OperationCanceledException) { }
    }
}
