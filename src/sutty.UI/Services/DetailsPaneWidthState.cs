using System;

namespace sutty.UI.Services;

/// <summary>Keeps the user's preferred width independent of temporary layout constraints.</summary>
public sealed class DetailsPaneWidthState
{
    public const double DefaultWidth = 316;
    public const double WideDefaultWidth = 420;
    public const double WideWindowWidth = 1600;

    /// <summary>The width the user chose, or 0 while the default applies.</summary>
    public double PreferredWidth { get; private set; }
    public double AppliedWidth { get; private set; }

    public void Restore(double width)
    {
        if (double.IsFinite(width))
            PreferredWidth = width > 0 ? Math.Clamp(width, 300, 800) : 0;
    }

    /// <param name="windowWidth">Widens the default in a wide window. Zero keeps the normal default.</param>
    public double ApplyLayout(double minimum, double maximum, double windowWidth = 0)
    {
        var width = PreferredWidth > 0 ? PreferredWidth
            : windowWidth >= WideWindowWidth ? WideDefaultWidth : DefaultWidth;
        AppliedWidth = Math.Clamp(width, minimum, maximum);
        return AppliedWidth;
    }

    public bool CaptureResize(double columnWidth)
    {
        if (!double.IsFinite(columnWidth) || columnWidth <= 0 ||
            Math.Abs(columnWidth - AppliedWidth) < 0.5)
            return false;

        AppliedWidth = columnWidth;
        PreferredWidth = Math.Clamp(columnWidth, 300, 800);
        return true;
    }
}
