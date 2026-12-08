using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Clipboard history: remembers the last copied texts (this session only, never written to disk), pin the ones you
/// keep reusing, click one to copy it again. Text copied by password managers (they mark it) is skipped.
/// </summary>
public sealed class ClipboardWidget : DockWidget
{
    private const int MaxUnpinned = 30;
    private const int MaxLength = 20000;
    private const long ImageBudget = 32 * 1024 * 1024;

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();

    private sealed class Clip(string text, BitmapSource? image = null)
    {
        public string Text { get; } = text;
        public BitmapSource? Image { get; } = image;
        public long ImageBytes => Image is { } bitmap ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 : 0;
        public bool Pinned { get; set; }
    }

    private readonly List<Clip> _clips = [];
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _first;
    private readonly TextBlock _caption;
    private readonly StackPanel _list = new();
    private readonly StackPanel _card = new();
    private readonly TextBox _filter = new();
    // shortcut: polls the clipboard sequence number twice a second instead of a clipboard-format listener; switch if it ever shows in CPU use.
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private uint _sequence;

    public ClipboardWidget()
    {
        var icon = Ui.Icon("IconClipboard", 15);
        icon.Margin = new Thickness(0, 0, 9, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _first = Ui.Text("", 12, FontWeights.SemiBold);
        _first.MaxWidth = 140;
        _caption = Ui.Text("", 10, brushKey: "TextSecondary");
        text.Children.Add(_first);
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _popup = new WidgetPopup(_tile);

        var clear = Ui.IconButton(Ui.Icon("IconTrash", 12), (_, _) =>
        {
            _clips.RemoveAll(c => !c.Pinned);
            Render();
        }, UiText.Get("ClipClear"));
        _card.Children.Add(Ui.Header(UiText.Get("ClipTitle"), () => _popup.Close(), clear));
        var app = (App)Application.Current;
        _filter.ToolTip = app.T("Filter clipboard history", "تصفية سجل الحافظة");
        System.Windows.Automation.AutomationProperties.SetName(_filter, (string)_filter.ToolTip);
        _filter.TextChanged += (_, _) => Render();
        _card.Children.Add(_filter);
        var exclusions = new TextBox { Text = app.Prefs.ClipboardExcludedApps, Margin = new Thickness(0, 4, 0, 0) };
        var exclusionLabel = app.T("Exclude apps (EXE names separated by commas)", "استبعاد التطبيقات (أسماء EXE مفصولة بفواصل)");
        exclusions.ToolTip = exclusionLabel;
        System.Windows.Automation.AutomationProperties.SetName(exclusions, exclusionLabel);
        _card.Children.Add(Ui.Text(exclusionLabel, 11));
        _card.Children.Add(exclusions);
        var apply = new Button { Content = app.T("Save exclusions and clear history", "حفظ الاستثناءات ومسح السجل") };
        apply.Click += (_, _) =>
        {
            app.Change(() => app.Prefs.ClipboardExcludedApps = exclusions.Text.Trim());
            _clips.Clear();
            Render();
        };
        _card.Children.Add(apply);
        _list.Margin = new Thickness(0, 2, 0, 0);
        _card.Children.Add(Ui.FadingScroller(_list, 340));
        _timer.Tick += (_, _) => Poll();
        UiText.Current.PropertyChanged += (_, _) => Render();
        Render();
    }

    public override string Id => WidgetIds.Clipboard;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        _sequence = GetClipboardSequenceNumber();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (live) _timer.Start();
        else _timer.Stop();
    }

    private void Poll()
    {
        var sequence = GetClipboardSequenceNumber();
        if (sequence == _sequence) return;
        _sequence = sequence;
        try
        {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || ExcludedOwner()) return;
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= MaxLength) Add(new Clip(text));
                return;
            }
            if (_clips.Count(clip => clip.Image is not null && clip.Pinned) >= 6 || !Clipboard.ContainsImage()
                || Clipboard.GetImage() is not { PixelWidth: > 0, PixelHeight: > 0 } bitmap) return;
            var bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;
            if (bytes + _clips.Where(clip => clip.Pinned).Sum(clip => clip.ImageBytes) > ImageBudget) return;
            var pixels = new FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var stride = pixels.PixelWidth * 4;
            var data = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            var snapshot = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96, pixels.Format, null, data, stride);
            snapshot.Freeze();
            Add(new Clip(((App)Application.Current).T("Image", "صورة") + $" · {snapshot.PixelWidth} × {snapshot.PixelHeight}", snapshot));
        }
        catch (ExternalException)
        {
            // Another app holds the clipboard right now; the next copy is caught normally.
        }
    }

    private static bool ExcludedOwner()
    {
        var names = ((App)Application.Current).Prefs.ClipboardExcludedApps
            .Split([',', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0) return false;
        WindowPlacement.GetWindowThreadProcessId(GetClipboardOwner(), out var pid);
        if (pid == 0) return true;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return names.Any(name => string.Equals(System.IO.Path.GetFileNameWithoutExtension(name), process.ProcessName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    private void Add(Clip added)
    {
        var existing = added.Image is null ? _clips.FirstOrDefault(c => c.Image is null && c.Text == added.Text) : null;
        var clip = existing ?? added;
        if (existing is not null) _clips.Remove(existing);
        _clips.Insert(0, clip);
        foreach (var old in _clips.Where(c => !c.Pinned).Skip(MaxUnpinned).ToList()) _clips.Remove(old);
        var imageBytes = _clips.Sum(c => c.ImageBytes);
        var imageCount = _clips.Count(c => c.Image is not null);
        foreach (var old in _clips.Where(c => c.Image is not null && !c.Pinned).Reverse().ToArray())
        {
            if (imageBytes <= ImageBudget && imageCount <= 6) break;
            _clips.Remove(old);
            imageBytes -= old.ImageBytes;
            imageCount--;
        }
        Render();
    }

    private static string OneLine(string text)
    {
        var line = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length > 90 ? line[..90] + "…" : line;
    }

    private void Render()
    {
        _first.Text = _clips.Count > 0 ? OneLine(_clips[0].Text) : UiText.Get("ClipTitle");
        _caption.Text = _clips.Count > 0 ? UiText.Format("ClipCount", _clips.Count) : UiText.Get("ClipEmptyShort");
        _list.Children.Clear();
        if (_clips.Count == 0)
        {
            var empty = Ui.Text(UiText.Get("ClipEmpty"), 11.5, brushKey: "TextSecondary");
            empty.TextWrapping = TextWrapping.Wrap;
            _list.Children.Add(empty);
            return;
        }
        // Pinned clips stay on top, each group newest first.
        foreach (var clip in _clips.OrderByDescending(c => c.Pinned)
                     .Where(c => c.Text.Contains(_filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            _list.Children.Add(Row(clip));
    }

    private FrameworkElement Row(Clip clip)
    {
        var text = Ui.Text(OneLine(clip.Text), 12, clip.Pinned ? FontWeights.SemiBold : FontWeights.Normal);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxHeight = 34;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        var pin = Ui.IconButton(Ui.Icon(clip.Pinned ? "IconUnpin" : "IconPin", 11, brushKey: clip.Pinned ? "TextPrimary" : "TextSecondary"), (_, e) =>
        {
            e.Handled = true;
            clip.Pinned = !clip.Pinned;
            Render();
        }, UiText.Get(clip.Pinned ? "ClipUnpin" : "ClipPin"), 26, 26);
        var remove = Ui.IconButton(Ui.Icon("IconClose", 10, brushKey: "TextSecondary"), (_, e) =>
        {
            e.Handled = true;
            _clips.Remove(clip);
            Render();
        }, UiText.Get("ClipRemove"), 26, 26);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(pin);
        buttons.Children.Add(remove);
        DockPanel.SetDock(buttons, Dock.Right);
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(buttons);
        if (clip.Image is not null)
        {
            var app = (App)Application.Current;
            var ocr = new Button { Content = "OCR", ToolTip = app.T("Copy text from image", "نسخ النص من الصورة") };
            System.Windows.Automation.AutomationProperties.SetName(ocr, (string)ocr.ToolTip);
            ocr.Click += (_, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu { PlacementTarget = ocr, FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
                foreach (var language in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages)
                {
                    var choice = new MenuItem { Header = language.DisplayName };
                    choice.Click += async (_, _) =>
                    {
                        try
                        {
                            var value = await ClipboardOcr.Read(clip.Image, language);
                            if (string.IsNullOrWhiteSpace(value)) { Ui.ShowHud("IconClipboard", app.T("No text found", "لم يتم العثور على نص")); return; }
                            Clipboard.SetText(value);
                            Ui.ShowHud("IconCheck", UiText.Get("ClipCopiedHud"));
                        }
                        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException)
                        { Ui.ShowHud("IconClipboard", app.T("Could not copy text", "تعذّر نسخ النص")); }
                    };
                    menu.Items.Add(choice);
                }
                if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = app.T("Install an OCR language in Windows Settings", "ثبّت لغة للتعرف على النص في إعدادات ويندوز"), IsEnabled = false });
                menu.IsOpen = true;
            };
            buttons.Children.Insert(0, ocr);
            var thumbnail = new Image { Source = clip.Image, Width = 44, Height = 34, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(thumbnail, Dock.Left);
            row.Children.Add(thumbnail);
        }
        row.Children.Add(text);
        var button = Ui.Tile(row, (_, _) => CopyBack(clip), 8);
        button.Height = double.NaN;
        button.MinHeight = 34;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 1, 0, 1);
        button.ToolTip = clip.Text.Length > 400 ? clip.Text[..400] + "…" : clip.Text;
        return button;
    }

    private void CopyBack(Clip clip)
    {
        try
        {
            if (clip.Image is { } image) Clipboard.SetImage(image);
            else Clipboard.SetText(clip.Text);
        }
        catch (ExternalException)
        {
            // Clipboard busy; the card stays open so the click can be repeated.
            return;
        }
        _sequence = GetClipboardSequenceNumber();
        _clips.Remove(clip);
        _clips.Insert(0, clip);
        Render();
        Ui.ShowHud("IconCheck", UiText.Get("ClipCopiedHud"));
        _popup.Close();
    }

    private void Toggle()
    {
        if (!_popup.IsOpen) _popup.SetContent(_card, 340);
        _popup.Toggle();
    }
}
