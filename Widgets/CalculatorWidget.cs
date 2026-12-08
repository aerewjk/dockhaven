using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Quick calculator: type "15% of 2400000" or "200 + 10%"; the answer shows live, Enter copies it and keeps it in the list.</summary>
public sealed class CalculatorWidget : DockWidget
{
    private const int KeepResults = 6;

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _caption;
    private readonly TextBox _input = new();
    private readonly TextBlock _answer;
    private readonly StackPanel _recent = new();
    private readonly StackPanel _card = new();
    private readonly List<(string Expression, string Result)> _history = [];

    public CalculatorWidget()
    {
        var icon = Ui.Icon("IconCalculator", 15);
        _caption = Ui.Text(UiText.Get("CalcHint"), 10, brushKey: "TextSecondary"); // not shown in the tile; its text is the tooltip
        _tile = Ui.Tile(icon, (_, _) => Toggle(), 9);
        _tile.ToolTip = _caption.Text;
        _popup = new WidgetPopup(_tile);

        _input.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        _input.TextChanged += (_, _) => Update();
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
            else if (e.Key == Key.Escape) _popup.Close();
        };
        _answer = Ui.Text("", 24, FontWeights.Bold);
        _answer.Margin = new Thickness(2, 10, 0, 6);
        _answer.TextTrimming = TextTrimming.CharacterEllipsis;
        _card.Children.Add(Ui.Header(UiText.Get("CalcTitle"), () => _popup.Close()));
        _card.Children.Add(_input);
        _card.Children.Add(_answer);
        _card.Children.Add(_recent);
        UiText.Current.PropertyChanged += (_, _) => { _caption.Text = _history.Count > 0 ? _history[0].Result : UiText.Get("CalcHint"); _tile.ToolTip = _caption.Text; _input.Tag = UiText.Get("CalcPlaceholder"); };
        _input.Tag = UiText.Get("CalcPlaceholder");
    }

    public override string Id => WidgetIds.Calculator;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() => _popup.Close();

    private void Update()
    {
        var value = CalcEngine.Evaluate(_input.Text);
        _answer.Text = value is { } v ? "= " + CalcEngine.Format(v) : "";
    }

    private void Commit()
    {
        if (CalcEngine.Evaluate(_input.Text) is not { } value) return;
        var result = CalcEngine.Format(value);
        try
        {
            Clipboard.SetText(result.Replace(",", ""));
            Ui.ShowHud("IconCheck", UiText.Format("CalcCopied", result));
        }
        catch (ExternalException)
        {
            // Clipboard busy: the answer is still kept in the list below.
        }
        _history.RemoveAll(h => h.Expression == _input.Text.Trim());
        _history.Insert(0, (_input.Text.Trim(), result));
        if (_history.Count > KeepResults) _history.RemoveAt(KeepResults);
        _caption.Text = result;
        _tile.ToolTip = result;
        _input.Text = "";
        RenderHistory();
    }

    private void RenderHistory()
    {
        _recent.Children.Clear();
        foreach (var (expression, result) in _history)
        {
            var line = new DockPanel();
            var answer = Ui.Text(result, 12, FontWeights.SemiBold);
            DockPanel.SetDock(answer, Dock.Right);
            line.Children.Add(answer);
            var source = Ui.Text(expression, 11.5, brushKey: "TextSecondary");
            source.TextTrimming = TextTrimming.CharacterEllipsis;
            source.Margin = new Thickness(0, 0, 8, 0);
            line.Children.Add(source);
            // Clicking a past line puts its expression back in the box to edit.
            var button = Ui.Tile(line, (_, _) =>
            {
                _input.Text = expression;
                _input.CaretIndex = _input.Text.Length;
                _input.Focus();
            }, 8);
            button.Height = 28;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _recent.Children.Add(button);
        }
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            RenderHistory();
            _popup.SetContent(_card, 320);
        }
        _popup.Toggle();
        if (_popup.IsOpen) _popup.FocusInput(_input);
    }
}
