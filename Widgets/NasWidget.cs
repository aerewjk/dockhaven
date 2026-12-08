using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Network drives (NAS): lists every mapped drive letter, shows whether its share answers and how full it is, and
/// reconnects a dropped one with the remembered mapping. Hidden while no network drive is mapped.
/// </summary>
public sealed class NasWidget : DockWidget
{
    private static readonly System.Windows.Media.Brush Green = Ui.Solid("#FF30D158");
    private static readonly System.Windows.Media.Brush Red = Ui.Solid("#FFFF453A");

    private sealed record Drive(string Letter, string Remote, bool Online, long Total, long Free);

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _caption;
    private readonly StackPanel _list = new();
    private readonly StackPanel _card = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    private IReadOnlyList<Drive> _drives = [];
    private bool _busy;

    public NasWidget()
    {
        var icon = Ui.Icon("IconHardDrive", 15);
        icon.Margin = new Thickness(0, 0, 9, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text("NAS", 12, FontWeights.SemiBold));
        _caption = Ui.Text("", 10, brushKey: "TextSecondary");
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _tile.Visibility = Visibility.Collapsed;
        _popup = new WidgetPopup(_tile);

        var refresh = Ui.IconButton(Ui.Icon("IconRefresh", 12), (_, _) => _ = RefreshAsync(), UiText.Get("NasRefresh"));
        _card.Children.Add(Ui.Header(UiText.Get("NasTitle"), () => _popup.Close(), refresh));
        _card.Children.Add(_list);
        _timer.Tick += (_, _) => _ = RefreshAsync();
        UiText.Current.PropertyChanged += (_, _) => Render();
    }

    public override string Id => WidgetIds.Nas;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        _ = RefreshAsync();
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
        _ = RefreshAsync();
        _timer.Start();
    }

    /// <summary>Mapped drives as Windows remembers them (letter, share path); a dropped drive is still listed here.</summary>
    private static List<(string Letter, string Remote)> Mapped()
    {
        var result = new List<(string, string)>();
        using var key = Registry.CurrentUser.OpenSubKey("Network");
        if (key is null) return result;
        foreach (var letter in key.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            using var sub = key.OpenSubKey(letter);
            if (letter.Length == 1 && sub?.GetValue("RemotePath") is string remote) result.Add((letter.ToUpperInvariant(), remote));
        }
        return result;
    }

    private static async Task<Drive> ProbeAsync(string letter, string remote)
    {
        // A dead NAS can make the first file call wait for tens of seconds, so it runs off the UI thread with a time limit.
        var probe = Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(letter + @":\")) return new Drive(letter, remote, false, 0, 0);
                var info = new DriveInfo(letter);
                return new Drive(letter, remote, true, info.TotalSize, info.AvailableFreeSpace);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new Drive(letter, remote, false, 0, 0);
            }
        });
        var finished = await Task.WhenAny(probe, Task.Delay(TimeSpan.FromSeconds(4)));
        return finished == probe ? probe.Result : new Drive(letter, remote, false, 0, 0);
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var mapped = await Task.Run(Mapped);
            _drives = await Task.WhenAll(mapped.Select(m => ProbeAsync(m.Letter, m.Remote)));
            Render();
        }
        finally
        {
            _busy = false;
        }
    }

    private void Render()
    {
        var visible = _drives.Count > 0;
        if ((_tile.Visibility == Visibility.Visible) != visible)
        {
            _tile.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            RaiseLayoutChanged();
        }
        var offline = _drives.Where(d => !d.Online).ToList();
        _caption.Text = offline.Count == 0
            ? UiText.Format("NasAllOnline", _drives.Count)
            : UiText.Format("NasOffline", string.Join(" ", offline.Select(d => d.Letter + ":")));
        _caption.Foreground = offline.Count == 0 ? Green : Red;
        _list.Children.Clear();
        foreach (var drive in _drives) _list.Children.Add(Row(drive));
    }

    private static string Size(long bytes) => bytes >= 1L << 40
        ? (bytes / (double)(1L << 40)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " TB"
        : (bytes / (double)(1L << 30)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " GB";

    private FrameworkElement Row(Drive drive)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = drive.Online ? Green : Red, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text($"{drive.Letter}:  {drive.Remote}", 12, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(name);
        if (drive.Online && drive.Total > 0)
        {
            var used = 100.0 * (drive.Total - drive.Free) / drive.Total;
            var bar = Ui.Bar(used, 200, 4, Ui.UsageBrush(used));
            bar.Margin = new Thickness(0, 4, 0, 3);
            bar.HorizontalAlignment = HorizontalAlignment.Left;
            lines.Children.Add(bar);
            lines.Children.Add(Ui.Text(UiText.Format("NasFree", Size(drive.Free), Size(drive.Total)), 10.5, brushKey: "TextSecondary"));
        }
        else
        {
            lines.Children.Add(Ui.Text(UiText.Get("NasNoAnswer"), 10.5, brush: Red));
        }
        var content = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(dot, Dock.Left);
        content.Children.Add(dot);
        if (!drive.Online)
        {
            var reconnect = Ui.Pill(UiText.Get("NasReconnect"), (_, e) =>
            {
                e.Handled = true;
                _ = ReconnectAsync(drive);
            }, "IconRefresh");
            DockPanel.SetDock(reconnect, Dock.Right);
            content.Children.Add(reconnect);
        }
        content.Children.Add(lines);
        var button = Ui.Tile(content, (_, _) =>
        {
            if (drive.Online) Ui.Open(drive.Letter + @":\");
        }, 8);
        button.Height = double.NaN;
        button.MinHeight = 46;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 1, 0, 1);
        return button;
    }

    private async Task ReconnectAsync(Drive drive)
    {
        await Task.Run(() =>
        {
            try
            {
                var start = new ProcessStartInfo("net", $"use {drive.Letter}: \"{drive.Remote}\" /persistent:yes")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var process = Process.Start(start);
                process?.WaitForExit(15000);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // "net" could not start; the refresh below simply shows the drive still offline.
            }
        });
        await RefreshAsync();
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            _popup.SetContent(_card, 360);
            _ = RefreshAsync();
        }
        _popup.Toggle();
    }
}
