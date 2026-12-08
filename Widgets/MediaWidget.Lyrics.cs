using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>The lyrics face of the music card: the lines scroll with the song, a click on a line jumps there.</summary>
public sealed partial class MediaWidget
{
    private Grid? _lyricsView;
    private ScrollViewer? _lyricsScroll;
    private StackPanel? _lyricsList;
    private TextBlock? _lyricsStatus;
    private Button? _lyricsButton;
    private bool _lyricsOpen;
    private string? _lyricsKey;
    private Lyrics.Line[] _lyricLines = [];
    private readonly List<TextBlock> _lyricBlocks = [];
    private int _lyricIndex = -2;

    private Grid BuildLyrics()
    {
        var back = Ui.IconButton(Ui.Icon("IconChevronLeft", 12), (_, _) => ShowLyrics(false), UiText.Get("MediaLyricsBack"), 28, 26);
        var title = Ui.Text(UiText.Get("MediaLyrics"), 13, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(title);
        _lyricsList = new StackPanel();
        _lyricsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _lyricsList };
        _lyricsStatus = Ui.Text("", 12, brushKey: "TextSecondary");
        _lyricsStatus.TextWrapping = TextWrapping.Wrap;
        _lyricsStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _lyricsStatus.VerticalAlignment = VerticalAlignment.Center;
        var view = new Grid { Visibility = Visibility.Collapsed };
        view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        view.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_lyricsScroll, 1);
        Grid.SetRow(_lyricsStatus, 1);
        view.Children.Add(header);
        view.Children.Add(_lyricsScroll);
        view.Children.Add(_lyricsStatus);
        return _lyricsView = view;
    }

    private void ShowLyrics(bool on)
    {
        if (_front is null || _lyricsView is null || on == _lyricsOpen) return;
        if (_flipped) Flip(animate: false);
        _lyricsOpen = on;
        if (on)
        {
            _lyricsView.Height = _front.ActualHeight; // the card keeps its size
            _front.Visibility = Visibility.Hidden;
            _lyricsView.Visibility = Visibility.Visible;
            WheelHook(true);
            LoadLyrics();
        }
        else
        {
            _front.Visibility = Visibility.Visible;
            _lyricsView.Visibility = Visibility.Collapsed;
            WheelHook(false);
        }
    }

    /// <summary>Called whenever the card is filled: shows or hides the button, and follows a song change.</summary>
    private void RefreshLyrics()
    {
        if (_lyricsButton is null) return;
        _lyricsButton.Visibility = Lyrics.Enabled ? Visibility.Visible : Visibility.Collapsed;
        if (_lyricsOpen && !Lyrics.Enabled) ShowLyrics(false);
        else if (_lyricsOpen) LoadLyrics();
    }

    private async void LoadLyrics()
    {
        var title = _title.Text;
        var artist = _artist.Text;
        var key = $"{title}|{artist}";
        if (key == _lyricsKey) return;
        _lyricsKey = key;
        _lyricLines = [];
        _lyricBlocks.Clear();
        _lyricIndex = -2;
        _lyricsList!.Children.Clear();
        _lyricsStatus!.Text = UiText.Get("MediaLyricsSearching");
        if (_session is null || string.IsNullOrWhiteSpace(title)) { _lyricsStatus.Text = UiText.Get("MediaLyricsNone"); return; }
        double length = 0;
        try { if (_session.GetTimelineProperties() is { } t) length = (t.EndTime - t.StartTime).TotalSeconds; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        var lines = await Lyrics.FindAsync(title, artist, _album, length);
        if (key != _lyricsKey) return; // another song started meanwhile
        _lyricLines = lines;
        if (lines.Length == 0)
        {
            _lyricsKey = null; // look again next time (it may only have been the network)
            _lyricsStatus.Text = UiText.Get("MediaLyricsNone");
            return;
        }
        _lyricsStatus.Text = "";
        var synced = lines[0].Seconds >= 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var block = Ui.Text(line.Text.Length > 0 ? line.Text : "♪", 15, FontWeights.SemiBold);
            block.TextWrapping = TextWrapping.Wrap;
            block.Margin = new Thickness(2, 5, 2, 5);
            block.Opacity = synced ? 0.45 : 0.9;
            if (synced)
            {
                block.Cursor = Cursors.Hand;
                var seconds = line.Seconds;
                block.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await SeekTo(TimeSpan.FromSeconds(seconds)); };
            }
            _lyricBlocks.Add(block);
            _lyricsList.Children.Add(block);
        }
    }

    /// <summary>Lights the line being sung and keeps it in the middle.</summary>
    private void FollowLyrics(double position)
    {
        if (!_lyricsOpen || _lyricLines.Length == 0 || _lyricLines[0].Seconds < 0) return;
        var index = Lyrics.IndexAt(_lyricLines, position + 0.4);
        if (index == _lyricIndex) return;
        if (_lyricIndex >= 0 && _lyricIndex < _lyricBlocks.Count) _lyricBlocks[_lyricIndex].Opacity = 0.45;
        _lyricIndex = index;
        if (index < 0) return;
        var block = _lyricBlocks[index];
        block.Opacity = 1;
        _lyricsScroll!.UpdateLayout();
        var top = block.TranslatePoint(new Point(0, 0), _lyricsList!).Y;
        _lyricsScroll.ScrollToVerticalOffset(Math.Max(0, top + block.ActualHeight / 2 - _lyricsScroll.ViewportHeight / 2));
    }
}
