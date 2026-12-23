using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.UI.Helpers;
using Windows.Foundation;

namespace sutty.UI.Controls;

/// <summary>
/// One line of text for a directory. When it does not fit, the middle is replaced by an
/// ellipsis so the last directory stays visible, and the tooltip shows the whole path.
/// Give it a stretched slot: its own width must not depend on its text.
/// </summary>
public sealed class PathTailText : UserControl
{
    private readonly TextBlock _text = new()
    {
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _probe = new() { TextWrapping = TextWrapping.NoWrap };
    private string _path = "";

    public PathTailText()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        Content = _text;
        SizeChanged += (_, _) => Refit();
    }

    /// <summary>The whole path. Empty clears the text and the tooltip.</summary>
    public string Path
    {
        get => _path;
        set
        {
            value ??= "";
            if (_path == value) return;
            _path = value;
            ToolTipService.SetToolTip(this, value.Length == 0 ? null : value);
            Refit();
        }
    }

    /// <summary>Fit the text again, also after a font change.</summary>
    public void Refit()
    {
        _probe.FontFamily = FontFamily;
        _probe.FontSize = FontSize;
        _probe.FontWeight = FontWeight;
        _text.Text = TerminalPathText.FitMiddle(_path, ActualWidth, Measure);
    }

    private double Measure(string text)
    {
        _probe.Text = text;
        _probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _probe.DesiredSize.Width;
    }
}
