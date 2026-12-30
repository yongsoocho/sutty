using System;

namespace sutty.UI.Services;

/// <summary>Sizes and places the main window at startup, in physical pixels.</summary>
public static class InitialWindowSize
{
    public const int DefaultWidth = 1920;
    public const int DefaultHeight = 1080;

    /// <summary>A saved size is kept. Without one the default is scaled like the rest of the UI.</summary>
    public static (int Width, int Height) Fit(
        int savedWidth, int savedHeight, double scale, int workWidth, int workHeight)
    {
        var chosen = savedWidth > 0 && savedHeight > 0;
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        var width = chosen ? savedWidth : (int)Math.Round(DefaultWidth * scale);
        var height = chosen ? savedHeight : (int)Math.Round(DefaultHeight * scale);
        // The client area leaves room for the window frame.
        return (Math.Min(width, workWidth), Math.Min(height, workHeight - 40));
    }

    /// <summary>Moves a window that reaches past the work area back inside it.</summary>
    public static (int X, int Y) Place(int x, int y, int width, int height,
        int workX, int workY, int workWidth, int workHeight) =>
        (Math.Max(workX, Math.Min(x, workX + workWidth - width)),
         Math.Max(workY, Math.Min(y, workY + workHeight - height)));
}
