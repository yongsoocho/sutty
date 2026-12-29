using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace sutty.UI.Controls;

/// <summary>
/// Holds an invisible sample tag and the tags of one host. A card takes the height of the sample,
/// so more tags than fit on one line do not push the last connection out of it.
/// </summary>
public sealed class TagArea : Panel
{
    private bool _oneLine = true;

    public bool OneLine
    {
        get => _oneLine;
        set
        {
            if (_oneLine == value) return;
            _oneLine = value;
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(availableSize);
        return new Size(Children[1].DesiredSize.Width, Children[_oneLine ? 0 : 1].DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
            child.Arrange(new Rect(0, 0, finalSize.Width, child.DesiredSize.Height));
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, finalSize.Width, finalSize.Height) };
        return finalSize;
    }
}
