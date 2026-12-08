using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Shelf: a temporary tray. Drop files or folders on the tile (or in its card), keep them there while you work, then
/// drag them out into another window. Items live for this session only; the files themselves are never moved or copied.
/// </summary>
public sealed class ShelfWidget : DockWidget
{
    private readonly List<string> _items = [];
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _caption;
    private readonly StackPanel _list = new();
    private readonly StackPanel _card = new();
    private Point _dragStart;

    public ShelfWidget()
    {
        var icon = Ui.Icon("IconInbox", 15);
        icon.Margin = new Thickness(0, 0, 9, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(UiText.Get("ShelfTitle"), 12, FontWeights.SemiBold));
        _caption = Ui.Text("", 10, brushKey: "TextSecondary");
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _tile.AllowDrop = true;
        _tile.DragOver += OnDragOver;
        _tile.Drop += OnDrop;
        _popup = new WidgetPopup(_tile);

        var clear = Ui.IconButton(Ui.Icon("IconTrash", 12), (_, _) =>
        {
            _items.Clear();
            Render();
        }, UiText.Get("ShelfClear"));
        _card.Children.Add(Ui.Header(UiText.Get("ShelfTitle"), () => _popup.Close(), clear));
        var hint = Ui.Text(UiText.Get("ShelfHint"), 11, brushKey: "TextSecondary");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 0, 0, 8);
        _card.Children.Add(hint);
        var phoneRow = new StackPanel { Orientation = Orientation.Horizontal };
        phoneRow.Children.Add(Ui.Icon("IconLink", 13));
        phoneRow.Children.Add(new TextBlock { Text = UiText.Get("PhoneLinkButton"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var phone = Ui.Tile(phoneRow, (_, _) =>
        {
            _popup.Close();
            PhoneLink.Show(_items);
        }, 10);
        phone.ToolTip = UiText.Get("PhoneLinkHint");
        phone.Margin = new Thickness(0, 0, 0, 8);
        _card.Children.Add(phone);
        _card.Children.Add(Ui.FadingScroller(_list, 300));
        _card.AllowDrop = true;
        _card.Background = System.Windows.Media.Brushes.Transparent;
        _card.DragOver += OnDragOver;
        _card.Drop += OnDrop;
        UiText.Current.PropertyChanged += (_, _) => Render();
        Render();
    }

    public override string Id => WidgetIds.Shelf;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() => _popup.Close();

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None
            : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            foreach (var path in paths.Where(p => File.Exists(p) || Directory.Exists(p)))
            {
                _items.RemoveAll(item => StringComparer.OrdinalIgnoreCase.Equals(item, path));
                _items.Insert(0, path);
            }
            Render();
        }
        e.Handled = true;
    }

    private void Render()
    {
        _caption.Text = _items.Count > 0 ? UiText.Format("ShelfCount", _items.Count) : UiText.Get("ShelfEmpty");
        _list.Children.Clear();
        foreach (var path in _items.ToList()) _list.Children.Add(Row(path));
    }

    private FrameworkElement Row(string path)
    {
        var name = Ui.Text(Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } leaf ? leaf : path, 12);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(8, 0, 4, 0);
        var remove = Ui.IconButton(Ui.Icon("IconClose", 10, brushKey: "TextSecondary"), (_, e) =>
        {
            e.Handled = true;
            _items.Remove(path);
            Render();
        }, UiText.Get("ClipRemove"), 26, 26);
        DockPanel.SetDock(remove, Dock.Right);
        var icon = Ui.FileIcon(path, 22);
        DockPanel.SetDock(icon, Dock.Left);
        var content = new DockPanel { LastChildFill = true };
        content.Children.Add(remove);
        content.Children.Add(icon);
        content.Children.Add(name);
        var button = Ui.Tile(content, (_, _) =>
        {
            Ui.Open(path);
            _popup.Close();
        }, 8);
        button.Height = double.NaN;
        button.MinHeight = 34;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 1, 0, 1);
        button.ToolTip = path;
        // Dragging a row out hands the real file to whatever window it is dropped on.
        button.PreviewMouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(button);
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(button);
            if (Math.Abs(now.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            DragDrop.DoDragDrop(button, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        };
        return button;
    }

    private void Toggle()
    {
        if (!_popup.IsOpen) _popup.SetContent(_card, 340);
        _popup.Toggle();
    }
}
