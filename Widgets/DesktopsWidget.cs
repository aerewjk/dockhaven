using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Virtual desktops ("Spaces"): the tile shows "2 / 3"; the card switches desktops, adds one or opens Task View.</summary>
public sealed class DesktopsWidget : DockWidget
{
    private const byte VkLWin = 0x5B, VkControl = 0x11, VkLeft = 0x25, VkRight = 0x27, VkTab = 0x09, VkD = 0x44;
    private const uint KeyUp = 0x2;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _title;
    private readonly TextBlock _caption;
    private readonly StackPanel _card = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private string _last = "";

    public DesktopsWidget()
    {
        var icon = Ui.Icon("IconLayout", 15);
        icon.Margin = new Thickness(0, 0, 9, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Ui.Text("", 12, FontWeights.SemiBold);
        _caption = Ui.Text(UiText.Get("DeskTitle"), 10, brushKey: "TextSecondary");
        text.Children.Add(_title);
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _popup = new WidgetPopup(_tile);
        _timer.Tick += (_, _) => Update();
        UiText.Current.PropertyChanged += (_, _) => { _last = ""; Update(); };
        BuildCard();
    }

    public override string Id => WidgetIds.Desktops;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        Update();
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
        Update();
        _timer.Start();
    }

    private void Update()
    {
        var read = VirtualDesktops.Read();
        var text = read is { } r ? $"{r.Current} / {r.Count}" : "–";
        if (text == _last) return;
        _last = text;
        _title.Text = read is { } n ? UiText.Format("DeskNumber", n.Current, n.Count) : UiText.Get("DeskTitle");
    }

    private static void Press(params byte[] keys)
    {
        foreach (var key in keys) keybd_event(key, 0, 0, 0);
        foreach (var key in keys.Reverse()) keybd_event(key, 0, KeyUp, 0);
    }

    private void BuildCard()
    {
        _card.Children.Add(Ui.Header(UiText.Get("DeskTitle"), () => _popup.Close()));
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-2, 0, -2, 0) };
        void Add(string label, string icon, Action action)
        {
            var pill = Ui.Pill(UiText.Get(label), (_, _) =>
            {
                _popup.Close();
                // Let the card disappear before the keys go out so the shortcut reaches the desktop, not the card.
                _tile.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { action(); Update(); });
            }, icon);
            pill.Margin = new Thickness(2);
            grid.Children.Add(pill);
        }
        Add("DeskPrevious", "IconChevronLeft", () => Press(VkLWin, VkControl, VkLeft));
        Add("DeskNext", "IconChevronRight", () => Press(VkLWin, VkControl, VkRight));
        Add("DeskNew", "IconPlus", () => Press(VkLWin, VkControl, VkD));
        Add("DeskTaskView", "IconLayout", () => Press(VkLWin, VkTab));
        _card.Children.Add(grid);
    }

    private void Toggle()
    {
        if (!_popup.IsOpen) _popup.SetContent(_card, 300);
        _popup.Toggle();
    }
}
