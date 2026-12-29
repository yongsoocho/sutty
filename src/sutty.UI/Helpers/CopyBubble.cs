using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using sutty.Setting;
using System;
using System.Numerics;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace sutty.UI.Helpers;

/// <summary>
/// The native twin of .copy-toast in sutty-terminal.css. Keep colors, sizes and timing in step.
/// </summary>
internal static class CopyBubble
{
    private const double Radius = 16;
    private const double TailWidth = 20;
    private const double TailHeight = 8;
    private const double Edge = 4;
    private const double Travel = 5;
    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(220);

    private static Action? _closeCurrent;

    public static void Show(FrameworkElement source, string message, TimeSpan duration)
    {
        _closeCurrent?.Invoke();
        if (!source.IsLoaded || source.XamlRoot is not { } xamlRoot)
            return;

        var (fill, foreground) = Colors();
        // Always two sizes below the terminal text, as in sutty-terminal.js.
        var fontSize = Math.Clamp(SettingsService.Current.TerminalFontSize, 8, 32) - 2;
        var text = new TextBlock
        {
            Text = message,
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic"),
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(foreground),
            MaxWidth = Math.Clamp(xamlRoot.Size.Width - 2 * Edge - 28, 40, 20 * fontSize),
            TextWrapping = TextWrapping.Wrap,
        };
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = Math.Max(2 * Radius + TailWidth, Math.Ceiling(text.DesiredSize.Width) + 28);
        var bodyHeight = Math.Max(2 * Radius, Math.Ceiling(text.DesiredSize.Height) + 14);
        var height = bodyHeight + TailHeight;

        // Below the header button by default, so the tabs above it stay readable.
        var anchor = source.TransformToVisual(null)
            .TransformBounds(new Rect(0, 0, source.ActualWidth, source.ActualHeight));
        var below = anchor.Bottom + height + Edge <= xamlRoot.Size.Height;
        var center = anchor.X + anchor.Width / 2;
        var left = Math.Max(Edge, Math.Min(xamlRoot.Size.Width - width - Edge, center - width / 2));
        var tail = Math.Clamp(center - left, Radius + TailWidth / 2, width - Radius - TailWidth / 2);

        var shape = new Path
        {
            Width = width,
            Height = height,
            Data = Outline(width, bodyHeight, tail, below),
            Fill = new SolidColorBrush(fill),
        };
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = below ? new Thickness(0, TailHeight, 0, 0) : new Thickness(0, 0, 0, TailHeight);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);

        var shadow = new Canvas();
        var transform = new CompositeTransform();
        var bubble = new Grid
        {
            Width = width,
            Height = height,
            IsHitTestVisible = false,
            Opacity = 0,
            RenderTransform = transform,
            RenderTransformOrigin = new Point(tail / width, below ? 0 : 1),
            Children = { shadow, shape, text },
        };
        var popup = new Popup
        {
            XamlRoot = xamlRoot,
            Child = bubble,
            HorizontalOffset = Math.Round(left),
            VerticalOffset = Math.Round(below ? anchor.Bottom + 2 : Math.Max(Edge, anchor.Top - height - 2)),
        };

        // The button's own tooltip would cover the bubble while the pointer rests on it.
        var tooltip = ToolTipService.GetToolTip(source);
        ToolTipService.SetToolTip(source, null);

        Storyboard? animation = null;
        DispatcherQueueTimer? timer = null;
        var closed = false;
        void Close()
        {
            if (closed) return;
            closed = true;
            _closeCurrent = null;
            source.Unloaded -= OnUnloaded;
            xamlRoot.Changed -= OnRootChanged;
            timer?.Stop();
            animation?.Stop();
            popup.IsOpen = false;
            if (ToolTipService.GetToolTip(source) is null)
                ToolTipService.SetToolTip(source, tooltip);
        }
        void OnUnloaded(object sender, RoutedEventArgs args) => Close();
        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Close();

        bubble.Loaded += (_, _) =>
        {
            if (closed) return;
            AddShadow(shadow, shape, width, height);
            FrameworkElementAutomationPeer.CreatePeerForElement(text)
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            if (new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                animation = Animate(bubble, transform, duration, below ? -Travel : Travel);
                animation.Completed += (_, _) => Close();
                animation.Begin();
                return;
            }
            bubble.Opacity = 1;
            timer = source.DispatcherQueue.CreateTimer();
            timer.Interval = duration;
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Close();
            timer.Start();
        };
        source.Unloaded += OnUnloaded;
        xamlRoot.Changed += OnRootChanged;
        _closeCurrent = Close;
        popup.IsOpen = true;
    }

    private static (Windows.UI.Color Fill, Windows.UI.Color Foreground) Colors()
    {
        var settings = SettingsService.Current;
        var palette = TerminalThemeCatalog.Resolve(settings.TerminalTheme, settings.Theme).Palette;
        var surface = ColorContrast.Mix(palette.Background, palette.Foreground, .055);
        var accent = ColorContrast.Ensure(palette.Cursor, [palette.Background, surface], 3);
        var foreground = ColorContrast.Ratio("#000000", accent) >= ColorContrast.Ratio("#FFFFFF", accent)
            ? "#000000" : "#FFFFFF";
        return (Parse(accent), Parse(foreground));

        static Windows.UI.Color Parse(string hex)
        {
            var rgb = Convert.ToInt32(hex[1..], 16);
            return Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
    }

    /// <summary>The body and its curved tail as one outline, so fill and shadow have no seam.</summary>
    private static PathGeometry Outline(double width, double body, double tail, bool below)
    {
        // Drawn with the tail at the bottom; mirrored when the bubble sits below its button.
        var height = body + TailHeight;
        Point At(double x, double y) => new(x, below ? height - y : y);
        var sweep = below ? SweepDirection.Counterclockwise : SweepDirection.Clockwise;
        var figure = new PathFigure { StartPoint = At(Radius, 0), IsClosed = true };
        void Line(double x, double y) => figure.Segments.Add(new LineSegment { Point = At(x, y) });
        void Corner(double x, double y) => figure.Segments.Add(new ArcSegment
        {
            Point = At(x, y),
            Size = new Size(Radius, Radius),
            SweepDirection = sweep,
        });
        void Curve(double x1, double y1, double x2, double y2, double x, double y) =>
            figure.Segments.Add(new BezierSegment { Point1 = At(x1, y1), Point2 = At(x2, y2), Point3 = At(x, y) });

        Line(width - Radius, 0);
        Corner(width, Radius);
        Line(width, body - Radius);
        Corner(width - Radius, body);
        Line(tail + 10, body);
        Curve(tail + 4, body, tail + 3, height, tail, height);
        Curve(tail - 3, height, tail - 4, body, tail - 10, body);
        Line(Radius, body);
        Corner(0, body - Radius);
        Line(0, Radius);
        Corner(Radius, 0);
        return new PathGeometry { Figures = { figure } };
    }

    private static void AddShadow(UIElement host, Shape shape, double width, double height)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var layers = compositor.CreateContainerVisual();
        var mask = shape.GetAlphaMask();
        foreach (var (offset, blur, opacity) in new[] { (1f, 2f, .3f), (5f, 20f, .4f) })
        {
            var drop = compositor.CreateDropShadow();
            drop.Color = Windows.UI.Color.FromArgb(255, 0, 0, 0);
            drop.Offset = new Vector3(0, offset, 0);
            drop.BlurRadius = blur;
            drop.Opacity = opacity;
            drop.Mask = mask;
            var layer = compositor.CreateSpriteVisual();
            layer.Size = new Vector2((float)width, (float)height);
            layer.Shadow = drop;
            layers.Children.InsertAtTop(layer);
        }
        ElementCompositionPreview.SetElementChildVisual(host, layers);
    }

    private static Storyboard Animate(
        UIElement bubble, CompositeTransform transform, TimeSpan duration, double travel)
    {
        var storyboard = new Storyboard();
        Add(bubble, "Opacity", 0, 1);
        Add(transform, "TranslateY", travel, 0);
        Add(transform, "ScaleX", .96, 1);
        Add(transform, "ScaleY", .96, 1);
        return storyboard;

        void Add(DependencyObject target, string property, double hidden, double shown)
        {
            var frames = new DoubleAnimationUsingKeyFrames();
            Key(TimeSpan.Zero, hidden, null);
            Key(FadeIn, shown, new QuadraticEase { EasingMode = EasingMode.EaseOut });
            Key(FadeIn + duration, shown, null);
            Key(FadeIn + duration + FadeOut, hidden, new QuadraticEase { EasingMode = EasingMode.EaseIn });
            Storyboard.SetTarget(frames, target);
            Storyboard.SetTargetProperty(frames, property);
            storyboard.Children.Add(frames);

            void Key(TimeSpan time, double value, EasingFunctionBase? ease) =>
                frames.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(time),
                    Value = value,
                    EasingFunction = ease,
                });
        }
    }
}
