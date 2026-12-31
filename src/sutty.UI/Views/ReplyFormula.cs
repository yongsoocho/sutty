using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using sutty.UI.Helpers;
using System;
using System.Text;
using System.Text.RegularExpressions;

namespace sutty.UI.Views;

// Native controls only. Unrecognized or incomplete notation stays readable as source.
internal sealed class ReplyFormula(string source, FrameworkElement owner)
{
    private int _position;
    private int _nodes;

    private TextBlock Text(string value, double size) => new()
    {
        Text = value, FontFamily = new FontFamily("Cambria Math, Segoe UI Symbol"),
        FontSize = size, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Foreground = ThemeResources.Brush(owner, "TextPrimary")
    };

    private Border Frame(FrameworkElement child, Thickness edge) => new()
    {
        Child = child, BorderBrush = ThemeResources.Brush(owner, "TextPrimary"),
        BorderThickness = edge, Padding = new Thickness(4, 1, 4, 1),
        VerticalAlignment = VerticalAlignment.Center
    };

    internal FrameworkElement Render(bool display)
    {
        double size = display ? 18 : 15;
        try
        {
            if (source.Length > 2048) throw new FormatException();
            var result = Sequence(0, size);
            if (_position == source.Length) return result;
        }
        catch (FormatException) { }
        return Text(source, size);
    }

    private FrameworkElement Argument(int depth, double size)
    {
        if (_position >= source.Length) throw new FormatException();
        if (source[_position] != '{') return Text(source[_position++].ToString(), size);
        _position++;
        var value = Sequence(depth + 1, size);
        if (_position >= source.Length || source[_position++] != '}') throw new FormatException();
        return value;
    }

    private FrameworkElement Sequence(int depth, double size)
    {
        if (depth > 10) throw new FormatException();
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center };
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            row.Children.Add(Text(plain.ToString(), size));
            plain.Clear();
        }
        while (_position < source.Length && source[_position] != '}')
        {
            if (_nodes > 128) throw new FormatException();
            var c = source[_position++];
            if (c == '{') { Flush(); _position--; row.Children.Add(Argument(depth, size)); _nodes++; continue; }
            if (c is '^' or '_')
            {
                Flush();
                var script = Argument(depth, Math.Max(10, size * 0.72));
                script.Margin = c == '^' ? new Thickness(0,0,1,size * .55) : new Thickness(0,size * .55,1,0);
                row.Children.Add(script);
                _nodes++;
                continue;
            }
            if (c != '\\') { plain.Append(c == '-' ? '−' : c); continue; }
            var start = _position;
            while (_position < source.Length && char.IsAsciiLetter(source[_position])) _position++;
            if (start == _position) { if (_position < source.Length) plain.Append(source[_position++]); continue; }
            var name = source[start.._position];
            if (name is "frac" or "dfrac" or "tfrac" or "sqrt" or "boxed" or "text" or "mathrm")
            {
                Flush();
                _nodes++;
                while (_position < source.Length && source[_position] == ' ') _position++;
                var arg = Argument(depth, size);
                if (name == "sqrt")
                {
                    row.Children.Add(Text("√", size * 1.25));
                    row.Children.Add(Frame(arg, new Thickness(0,1,0,0)));
                }
                else if (name == "boxed") row.Children.Add(Frame(arg, new Thickness(1)));
                else if (name is "text" or "mathrm") row.Children.Add(arg);
                else
                {
                    var fraction = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    fraction.Children.Add(Frame(arg, new Thickness(0,0,0,1)));
                    fraction.Children.Add(Argument(depth, size));
                    row.Children.Add(fraction);
                }
                continue;
            }
            plain.Append(name switch
            {
                "pm" => " ± ", "mp" => " ∓ ", "times" => " × ", "cdot" => " · ", "div" => " ÷ ",
                "ne" or "neq" => " ≠ ", "le" or "leq" => " ≤ ", "ge" or "geq" => " ≥ ",
                "approx" => " ≈ ", "infty" => "∞", "to" or "rightarrow" => "→", "Rightarrow" => "⇒",
                "alpha" => "α", "beta" => "β", "gamma" => "γ", "delta" => "δ", "Delta" => "Δ",
                "theta" => "θ", "pi" => "π", "sigma" => "σ", "lambda" => "λ", "mu" => "μ",
                "sum" => "∑", "int" => "∫", "prod" => "∏", "partial" => "∂", "in" => "∈",
                "quad" => "    ", "qquad" => "        ", "left" or "right" => "",
                "sin" or "cos" or "tan" or "lim" or "log" or "ln" => name,
                _ => "\\" + name
            });
        }
        Flush();
        return row;
    }
}
