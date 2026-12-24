using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.Core.Terminal;
using sutty.UI.Helpers;
using sutty.UI.Views;
using System;
using System.Linq;
using Windows.Foundation;

namespace sutty.UI.Controls;

/// <summary>
/// Places split panes and their boundaries. A layout change only moves and resizes the
/// children, so a terminal that stays in its pane is never taken out of the window.
/// </summary>
public sealed class PanePanel : Panel
{
    internal Func<double, double, PaneArrangement>? ArrangementProvider { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height;
        Place(width, height, (child, bounds) => child.Measure(new Size(bounds.Width, bounds.Height)));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, finalSize.Height, (child, bounds) =>
            child.Arrange(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height)));
        return finalSize;
    }

    private void Place(double width, double height, Action<UIElement, PaneRect> apply)
    {
        if (ArrangementProvider?.Invoke(width, height) is not { } arrangement) return;
        foreach (var child in Children)
        {
            if (child is PaneView view && arrangement.Panes.TryGetValue(view.PaneId, out var pane))
                apply(child, pane);
            else if (child is PaneBoundaryHandle handle)
            {
                var boundary = arrangement.Boundaries.FirstOrDefault(item => item.SplitId == handle.SplitId);
                if (boundary.SplitId == handle.SplitId) handle.Boundary = boundary;
                apply(child, boundary.Bounds);
            }
        }
    }
}

/// <summary>The line between two panes. Drag it, or use the arrow keys while it has focus.</summary>
public sealed class PaneBoundaryHandle : UserControl
{
    private const double KeyboardStep = 24;
    private double? _grabOffset;

    internal long SplitId { get; }
    internal PaneBoundary Boundary { get; set; }

    /// <summary>The size asked for the side before the boundary.</summary>
    internal event EventHandler<double>? ResizeRequested;

    internal PaneBoundaryHandle(PaneBoundary boundary)
    {
        SplitId = boundary.SplitId;
        Boundary = boundary;
        var vertical = boundary.Direction == PaneSplitDirection.Right;
        var line = new Border { Style = (Style)Application.Current.Resources["PaneBoundaryLine"] };
        if (vertical) line.Width = 1;
        else line.Height = 1;
        Content = new Grid
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Children = { line },
        };
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        ProtectedCursor = InputSystemCursor.Create(
            vertical ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.SizeNorthSouth);
        RefreshLanguage();
    }

    internal void RefreshLanguage() => AutomationProperties.SetName(this,
        Loc.T("분할 영역 크기 조절", "Resize split panes"));

    private double Along(Point point) =>
        Boundary.Direction == PaneSplitDirection.Right ? point.X : point.Y;

    private double FirstExtent => Boundary.Direction == PaneSplitDirection.Right
        ? Boundary.Bounds.X - Boundary.Area.X : Boundary.Bounds.Y - Boundary.Area.Y;

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
        _grabOffset = Along(e.GetCurrentPoint(Parent as UIElement).Position) - FirstExtent;
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_grabOffset is not { } offset) return;
        ResizeRequested?.Invoke(this, Along(e.GetCurrentPoint(Parent as UIElement).Position) - offset);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        _grabOffset = null;
        ReleasePointerCapture(e.Pointer);
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _grabOffset = null;
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        var vertical = Boundary.Direction == PaneSplitDirection.Right;
        var step = e.Key switch
        {
            Windows.System.VirtualKey.Left when vertical => -KeyboardStep,
            Windows.System.VirtualKey.Right when vertical => KeyboardStep,
            Windows.System.VirtualKey.Up when !vertical => -KeyboardStep,
            Windows.System.VirtualKey.Down when !vertical => KeyboardStep,
            _ => 0,
        };
        if (step == 0) return;
        ResizeRequested?.Invoke(this, FirstExtent + step);
        e.Handled = true;
    }
}
