using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;

namespace sutty.UI.Controls;

/// <summary>
/// One line with exactly three children: the address, a separator and the working directory.
/// The address takes the width it needs and the directory gets the rest. The separator and
/// the directory leave the line while no directory is known.
/// </summary>
public sealed class EndpointPathPanel : Panel
{
    private const double Gap = 8;

    /// <summary>Shows <paramref name="path"/>, or the address alone when it is empty.</summary>
    public void ShowPath(string? path)
    {
        var label = (PathTailText)Children[2];
        label.Path = path ?? "";
        Children[1].Visibility = label.Visibility =
            label.Path.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // A child that was never measured does not ask for a new layout when it appears.
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double used = 0, height = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var gap = used > 0 ? Gap : 0;
            child.Measure(new Size(Math.Max(0, availableSize.Width - used - gap), availableSize.Height));
            used += gap + child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(Math.Min(used, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            if (child.Visibility == Visibility.Collapsed) continue;
            var rest = Math.Max(0, finalSize.Width - x);
            var width = index == Children.Count - 1 ? rest : Math.Min(rest, child.DesiredSize.Width);
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Gap;
        }
        return finalSize;
    }
}
