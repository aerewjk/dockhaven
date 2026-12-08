using System.Globalization;

namespace Dockhaven.Widgets;

/// <summary>
/// Tiny calculator for the dock: + - * / ^ ( ) sqrt() and percents ("15% of 2400000", "200 + 10%" = 220).
/// Commas are thousands separators, "x" and "×" multiply, Arabic-Indic digits are accepted.
/// </summary>
internal static class CalcEngine
{
    /// <summary>The value of <paramref name="text"/>, or null when it is empty or not a valid expression.</summary>
    public static double? Evaluate(string text)
    {
        var parser = new Parser(Normalize(text));
        try
        {
            var value = parser.ParseAll();
            return double.IsFinite(value) ? value : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Format(double value)
    {
        var rounded = Math.Round(value, 10);
        return rounded.ToString("#,0.##########", CultureInfo.InvariantCulture);
    }

    private static string Normalize(string text)
    {
        var chars = new List<char>();
        foreach (var c in text)
        {
            if (c is >= '٠' and <= '٩') chars.Add((char)('0' + (c - '٠')));
            else if (c is >= '۰' and <= '۹') chars.Add((char)('0' + (c - '۰')));
            else if (c is '×' or 'x' or 'X') chars.Add('*');
            else if (c is '÷') chars.Add('/');
            else if (c is '−' or '–') chars.Add('-');
            else if (c is ',' or '٬' || char.IsWhiteSpace(c)) { if (char.IsWhiteSpace(c)) chars.Add(' '); }
            else chars.Add(char.ToLowerInvariant(c));
        }
        return new string(chars.ToArray());
    }

    private sealed class Parser(string text)
    {
        private int _pos;

        public double ParseAll()
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException();
            var (value, _) = Expression();
            Skip();
            if (_pos != text.Length) throw new FormatException();
            return value;
        }

        private void Skip()
        {
            while (_pos < text.Length && text[_pos] == ' ') _pos++;
        }

        private bool Take(char c)
        {
            Skip();
            if (_pos < text.Length && text[_pos] == c)
            {
                _pos++;
                return true;
            }
            return false;
        }

        private bool TakeWord(string word)
        {
            Skip();
            if (string.CompareOrdinal(text, _pos, word, 0, word.Length) != 0) return false;
            _pos += word.Length;
            return true;
        }

        // The flag marks a bare percent ("10%"): after + or - it means a share of the left side.
        private (double Value, bool Percent) Expression()
        {
            var (left, _) = Term();
            while (true)
            {
                var plus = Take('+');
                if (!plus && !Take('-')) return (left, false);
                var (right, percent) = Term();
                if (percent) right = left * right;
                left = plus ? left + right : left - right;
            }
        }

        private (double Value, bool Percent) Term()
        {
            var (left, percent) = Power();
            while (true)
            {
                var times = Take('*');
                if (!times && !Take('/')) return (left, percent);
                var (right, _) = Power();
                if (!times && right == 0) throw new FormatException();
                left = times ? left * right : left / right;
                percent = false;
            }
        }

        private (double Value, bool Percent) Power()
        {
            var (value, percent) = Unary();
            if (!Take('^')) return (value, percent);
            var (exponent, _) = Power();
            return (Math.Pow(value, exponent), false);
        }

        private (double Value, bool Percent) Unary()
        {
            if (Take('-'))
            {
                var (value, percent) = Unary();
                return (-value, percent);
            }
            Take('+');
            var (primary, _) = Primary();
            Skip();
            if (!Take('%')) return (primary, false);
            var share = primary / 100;
            // "15% of 2400000" is the share applied to what follows.
            if (TakeWord("of"))
            {
                var (of, _) = Unary();
                return (share * of, false);
            }
            return (share, true);
        }

        private (double Value, bool Percent) Primary()
        {
            Skip();
            if (Take('('))
            {
                var (inner, _) = Expression();
                if (!Take(')')) throw new FormatException();
                return (inner, false);
            }
            if (TakeWord("sqrt"))
            {
                if (!Take('(')) throw new FormatException();
                var (inner, _) = Expression();
                if (!Take(')') || inner < 0) throw new FormatException();
                return (Math.Sqrt(inner), false);
            }
            var start = _pos;
            while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] == '.')) _pos++;
            if (start == _pos || !double.TryParse(text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new FormatException();
            return (number, false);
        }
    }
}
