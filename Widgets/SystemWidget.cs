using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>CPU, memory and (with an NVIDIA card) video memory load as small rings that turn green → yellow → orange → red as load rises.</summary>
public sealed class SystemWidget : DockWidget
{
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly DispatcherTimer _timer;
    private readonly Dockhaven.DesktopWidgets.RingGauge _cpuBar;
    private readonly Dockhaven.DesktopWidgets.RingGauge _ramBar;
    private readonly TextBlock _cpuText;
    private readonly TextBlock _ramText;
    private readonly FrameworkElement _vramFace;
    private readonly Dockhaven.DesktopWidgets.RingGauge _vramBar;
    private readonly TextBlock _vramText;
    private GpuMemory? _gpu;
    private bool _gpuBusy;
    // shortcut: video memory is read from nvidia-smi (NVIDIA only); switch to DXGI/perf counters if an AMD or Intel card ever matters.
    private bool _gpuUnavailable;
    private ulong _lastIdle;
    private ulong _lastTotal;
    private double _cpu;
    private MemoryStatus _memory;

    public SystemWidget()
    {
        var rows = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        (_cpuBar, _cpuText) = AddRow(rows, "CPU");
        (_ramBar, _ramText) = AddRow(rows, "RAM");
        (_vramBar, _vramText) = AddRow(rows, "VRAM");
        _vramFace = (FrameworkElement)rows.Children[2];
        _vramFace.Visibility = Visibility.Collapsed;
        ((FrameworkElement)rows.Children[1]).Margin = new Thickness(6, 0, 0, 0);
        _vramFace.Margin = new Thickness(6, 0, 0, 0);
        _tile = new Button { Content = rows, Padding = new Thickness(6, 0, 6, 0) };
        _tile.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTileButton");
        _tile.Click += (_, _) => TogglePopup();
        _popup = new WidgetPopup(_tile);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Sample();
        UiText.Current.PropertyChanged += (_, _) => Render();
    }

    public override string Id => WidgetIds.System;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;

    public override void Start()
    {
        Sample();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        _popup.Close();
    }

    public override void ClosePopup() => _popup.Close();

    public override void SetLive(bool live)
    {
        if (!live)
        {
            _timer.Stop();
            return;
        }
        Sample();
        _timer.Start();
    }

    /// <summary>A small ring with the percent and the label ("CPU", "RAM") inside.</summary>
    private static (Dockhaven.DesktopWidgets.RingGauge Ring, TextBlock Percent) AddRow(Panel rows, string label)
    {
        var ring = new Dockhaven.DesktopWidgets.RingGauge { Width = 34, Height = 34, Thickness = 3, TrackBrush = Ui.Solid("#47808080") };
        var percent = Ui.Text("", 10.5, FontWeights.Bold);
        percent.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Ui.Text(label, 6.5, FontWeights.SemiBold, brushKey: "TextSecondary");
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, -2, 0, 0);
        var inside = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        inside.Children.Add(percent);
        inside.Children.Add(name);
        var face = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(ring);
        face.Children.Add(inside);
        rows.Children.Add(face);
        return (ring, percent);
    }

    private void Sample()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user; // kernel time includes idle time
            if (_lastTotal != 0 && total > _lastTotal)
            {
                var busy = 1 - (double)(idle - _lastIdle) / (total - _lastTotal);
                _cpu = Math.Clamp(busy * 100, 0, 100);
            }
            _lastIdle = idle;
            _lastTotal = total;
        }

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref memory)) _memory = memory;
        _ = SampleGpuAsync();
        Render();
        if (_popup.IsOpen) BuildPopup();
    }

    private async Task SampleGpuAsync()
    {
        if (_gpuBusy || _gpuUnavailable) return;
        _gpuBusy = true;
        try
        {
            var reading = await Task.Run(ReadGpu);
            if (reading is null) _gpuUnavailable = true;
            _gpu = reading;
            Render();
            if (_popup.IsOpen) BuildPopup();
        }
        finally
        {
            _gpuBusy = false;
        }
    }

    private sealed record GpuMemory(string Name, double UsedMb, double TotalMb)
    {
        public double Percent => TotalMb > 0 ? Math.Clamp(100 * UsedMb / TotalMb, 0, 100) : 0;
    }

    /// <summary>Name and video memory of the first NVIDIA card from nvidia-smi, or null when the tool is missing or fails.</summary>
    private static GpuMemory? ReadGpu()
    {
        try
        {
            var tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(tool)) return null;
            var start = new ProcessStartInfo(tool, "--query-gpu=name,memory.used,memory.total --format=csv,noheader,nounits")
            {
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var process = Process.Start(start);
            if (process is null) return null;
            var line = process.StandardOutput.ReadLine();
            if (!process.WaitForExit(3000)) { process.Kill(); return null; }
            var parts = line?.Split(',', StringSplitOptions.TrimEntries);
            if (parts is not { Length: 3 }
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var used)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var total)) return null;
            return new GpuMemory(parts[0], used, total);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private void Render()
    {
        SetBar(_cpuBar, _cpu);
        SetBar(_ramBar, _memory.MemoryLoad);
        _cpuText.Text = Math.Round(_cpu).ToString(CultureInfo.InvariantCulture);
        _ramText.Text = Math.Round((double)_memory.MemoryLoad).ToString(CultureInfo.InvariantCulture);
        var visible = _gpu is not null;
        if ((_vramFace.Visibility == Visibility.Visible) != visible)
        {
            _vramFace.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            RaiseLayoutChanged();
        }
        if (_gpu is { } gpu)
        {
            SetBar(_vramBar, gpu.Percent);
            _vramText.Text = Math.Round(gpu.Percent).ToString(CultureInfo.InvariantCulture);
        }
        _tile.ToolTip = $"CPU {UiText.Percent(_cpu)} · RAM {Gb(_memory.TotalPhys - _memory.AvailPhys)} / {Gb(_memory.TotalPhys)}"
            + (_gpu is { } g ? $" · VRAM {g.UsedMb / 1024:0.0} / {g.TotalMb / 1024:0.0} GB" : "");
    }

    private static void SetBar(Dockhaven.DesktopWidgets.RingGauge ring, double percent)
    {
        ring.Stroke = Ui.UsageBrush(percent);
        ring.Value = percent;
        ring.InvalidateVisual();
    }

    private void TogglePopup()
    {
        if (!_popup.IsOpen) BuildPopup();
        _popup.Toggle();
    }

    private void BuildPopup()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var close = Ui.IconButton(Ui.Icon("IconClose", 12), (_, _) => _popup.Close(), UiText.Get("Close"));
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Ui.Text(UiText.Get("SysTitle"), 13, FontWeights.SemiBold));
        root.Children.Add(header);

        root.Children.Add(Card(UiText.Get("SysCpu"), UiText.Percent(_cpu), _cpu,
            string.Format(CultureInfo.CurrentCulture, UiText.Get("SysCores"), Environment.ProcessorCount)));
        var used = _memory.TotalPhys - _memory.AvailPhys;
        root.Children.Add(Card(UiText.Get("SysRam"), UiText.Percent(_memory.MemoryLoad), _memory.MemoryLoad,
            string.Format(CultureInfo.CurrentCulture, UiText.Get("SysRamDetail"), Gb(used), Gb(_memory.TotalPhys))));

        if (_gpu is { } card)
            root.Children.Add(Card("VRAM", UiText.Percent(card.Percent), card.Percent,
                $"{card.Name} · {card.UsedMb / 1024:0.0} / {card.TotalMb / 1024:0.0} GB"));

        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var footer = Ui.Text(string.Format(CultureInfo.CurrentCulture, UiText.Get("SysUptime"), (int)uptime.TotalDays, uptime.Hours, uptime.Minutes),
            11, brushKey: "TextSecondary");
        footer.Margin = new Thickness(2, 2, 0, 10);
        root.Children.Add(footer);

        var taskManager = new Button { Content = Ui.Text(UiText.Get("SysTaskManager"), 12, FontWeights.SemiBold), Height = 30, HorizontalAlignment = HorizontalAlignment.Stretch };
        taskManager.SetResourceReference(FrameworkElement.StyleProperty, "WidgetPillButton");
        taskManager.Click += (_, _) =>
        {
            _popup.Close();
            Ui.Open("taskmgr.exe");
        };
        root.Children.Add(taskManager);
        _popup.SetContent(root, 280);
    }

    private static FrameworkElement Card(string title, string value, double percent, string detail)
    {
        var top = new DockPanel();
        var valueText = Ui.Text(value, 15, FontWeights.Bold, brush: Ui.UsageBrush(percent));
        DockPanel.SetDock(valueText, Dock.Right);
        top.Children.Add(valueText);
        top.Children.Add(Ui.Text(title, 12.5, FontWeights.SemiBold));
        var stack = new StackPanel();
        stack.Children.Add(top);
        var bar = Ui.Bar(percent, 236, 6, Ui.UsageBrush(percent));
        bar.Margin = new Thickness(0, 6, 0, 5);
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        stack.Children.Add(bar);
        stack.Children.Add(Ui.Text(detail, 11, brushKey: "TextSecondary"));
        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 6), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "WidgetTileFill");
        return card;
    }


    private static string Gb(ulong bytes) => (bytes / 1073741824d).ToString("0.0", CultureInfo.CurrentCulture) + " GB";

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
}
