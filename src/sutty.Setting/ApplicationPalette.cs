using System.Collections.ObjectModel;
using System.Globalization;

namespace sutty.Setting;

public sealed record ApplicationPalette(
    string RailTop,
    string RailBottom,
    IReadOnlyDictionary<string, string> Colors)
{
    // OKLab distances (x100). Below these, neighboring states read as the same color on screen.
    public const double MinimumHoverDifference = 2.2;
    public const double MinimumSelectionDifference = 3;
    public const double MinimumShellDifference = 2.5;
    public const double MinimumTextStepDifference = 3.5;

    /// <summary>Derives every application role. Theme-specific values belong in ThemeCatalog, not here.</summary>
    public static ApplicationPalette Create(ThemeDefinition theme)
    {
        var bg = theme.Background;
        var fg = theme.Foreground;
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);

        Set("PanelBg", bg);
        Set("AppBg", theme.IsDark
            ? ColorContrast.Mix(bg, "#000000", .14)
            : Separate(bg, fg, .035, MinimumShellDifference, bg));
        Set("SidePanelBg", ColorContrast.Mix(bg, fg, theme.IsDark ? .035 : .015));
        Set("CardBg", ColorContrast.Mix(bg, fg, theme.IsDark ? .055 : .01));
        Set("CardBgHover", Separate(bg, fg, theme.IsDark ? .085 : .055, MinimumHoverDifference, colors["CardBg"]));
        Set("ActiveTabBg", ColorContrast.Mix(bg, fg, theme.IsDark ? .065 : .01));
        Set("InputBg", ColorContrast.Mix(bg, "#000000", theme.IsDark ? .08 : 0));
        Set("PillBg", ColorContrast.Mix(bg, fg, theme.IsDark ? .07 : .045));
        Set("CardBorder", ColorContrast.Mix(bg, fg, .22));
        Set("ShellBorder", ColorContrast.Mix(bg, fg, .15));
        Set("Divider", ColorContrast.Mix(bg, fg, .13));
        Set("OutputGuide", ColorContrast.Mix(bg, fg, .16));
        colors["TerminalBg"] = bg;
        colors["TerminalFg"] = fg;

        var rail = theme.Overrides.GetValueOrDefault("RailBg", colors["AppBg"]);
        var start = theme.GradientStart;
        var buttonText = theme.IsDark ? "#000000" : "#FFFFFF";
        colors["AccentForeground"] = buttonText;
        colors["GradientStart"] = ColorContrast.Ensure(start, [buttonText], 4.5);
        colors["GradientEnd"] = ColorContrast.Ensure(theme.GradientEnd, [buttonText], 4.5);
        colors["GradientHoverStart"] = ColorContrast.Ensure(
            ColorContrast.Mix(colors["GradientStart"], theme.IsDark ? "#FFFFFF" : "#000000", .08), [buttonText], 4.5);
        colors["GradientHoverEnd"] = ColorContrast.Ensure(
            ColorContrast.Mix(colors["GradientEnd"], theme.IsDark ? "#FFFFFF" : "#000000", .08), [buttonText], 4.5);
        NormalizeGradient("GradientStart", "GradientEnd");
        NormalizeGradient("GradientHoverStart", "GradientHoverEnd");

        // Opaque selection fills avoid accent text washing out over an alpha gradient. They sit on the
        // rail, on panels, and inside card-colored drop-downs, so they must stand apart from all three.
        Set("SelectionBg", Separate(rail, start, theme.IsDark ? .12 : .08, MinimumSelectionDifference,
            rail, bg, colors["CardBg"]));
        Set("SelectionBgHover", Separate(colors["SelectionBg"], start, .04, 1.5, colors["SelectionBg"]));
        var green = theme.IsDark ? "#66D9A6" : "#18794E";
        var amber = theme.IsDark ? "#F6C76A" : "#9A6700";
        var red = theme.IsDark ? "#FF7B86" : "#CF222E";
        colors["StatusGreenBg"] = ColorContrast.Mix(colors["PanelBg"], green, .08);
        colors["StatusAmberBg"] = ColorContrast.Mix(colors["PanelBg"], amber, .08);
        colors["StatusRedBg"] = ColorContrast.Mix(colors["PanelBg"], red, .08);
        colors["StatusIdleBg"] = colors["PillBg"];
        string[] surfaces =
        [
            colors["AppBg"], colors["PanelBg"], colors["SidePanelBg"], colors["CardBg"],
            colors["CardBgHover"], colors["ActiveTabBg"], colors["InputBg"], colors["PillBg"],
            colors["SelectionBg"], colors["SelectionBgHover"], colors["StatusGreenBg"],
            colors["StatusAmberBg"], colors["StatusRedBg"], colors["StatusIdleBg"], rail,
        ];
        var primary = theme.Overrides.GetValueOrDefault("TextPrimary", fg);
        colors["TextPrimary"] = ColorContrast.Ensure(primary, surfaces, 7);
        colors["TextFaint"] = ColorContrast.Ensure(ColorContrast.Mix(bg, primary, .59), surfaces, 4.5);
        // Contrast correction pushes both secondary tones to nearly the same color; keep a visible step.
        colors["TextMuted"] = Separate(
            ColorContrast.Ensure(ColorContrast.Mix(bg, primary, .74), surfaces, 5),
            colors["TextPrimary"], 0, MinimumTextStepDifference, colors["TextFaint"]);
        colors["TextPlaceholder"] = colors["TextFaint"];
        colors["StatusIdle"] = colors["TextFaint"];
        colors["AccentBlue"] = ColorContrast.Ensure(theme.Accent, surfaces, 4.5);
        colors["AccentTeal"] = ColorContrast.Ensure(theme.SecondaryAccent, surfaces, 4.5);
        colors["AccentViolet"] = ColorContrast.Ensure(theme.Violet, surfaces, 4.5);
        // Icons and tags on a selection tint follow the gradient, not an unrelated secondary hue.
        colors["SelectionForeground"] = ColorContrast.Ensure(
            theme.Overrides.GetValueOrDefault("SelectionForeground", theme.GradientEnd), surfaces, 4.5);
        // Semantic states must remain recognizable, independent of terminal ANSI mappings.
        colors["StatusGreen"] = ColorContrast.Ensure(green, surfaces, 4.5);
        colors["StatusAmber"] = ColorContrast.Ensure(amber, surfaces, 4.5);
        colors["StatusRed"] = ColorContrast.Ensure(red, surfaces, 4.5);
        colors["InputBorder"] = ColorContrast.Ensure(colors["CardBorder"],
            [colors["InputBg"], colors["CardBg"], colors["CardBgHover"]], 3);
        colors["ControlAccentFill"] = colors["GradientStart"];
        colors["ControlAccentFillHover"] = colors["GradientHoverStart"];

        return new(rail, rail, new ReadOnlyDictionary<string, string>(colors));

        void Set(string role, string derived) => colors[role] = theme.Overrides.GetValueOrDefault(role, derived);

        void NormalizeGradient(string first, string second)
        {
            var a = colors[first];
            var b = colors[second];
            var target = theme.IsDark ? "#FFFFFF" : "#000000";
            for (var adjustment = 0; adjustment <= 255; adjustment++)
            {
                var x = ColorContrast.Mix(a, target, adjustment / 255d);
                var y = ColorContrast.Mix(b, target, adjustment / 255d);
                // Leave a margin for quantized interpolation between sampled pixels.
                if (!Enumerable.Range(0, 101).All(step =>
                        ColorContrast.Ratio(buttonText, ColorContrast.Mix(x, y, step / 100d)) >= 4.6)) continue;
                colors[first] = x;
                colors[second] = y;
                return;
            }
        }
    }

    /// <summary>
    /// Terminal text selection. Uses the accent tint, but backs off when it would wash out the text on it.
    /// </summary>
    public static string TerminalSelection(ThemeDefinition theme)
    {
        const int strongest = 30, faintest = 12;
        for (var percent = strongest; percent > faintest; percent--)
        {
            var candidate = ColorContrast.Mix(theme.Background, theme.Accent, percent / 100d);
            if (ColorContrast.Ratio(theme.Foreground, candidate) >= 4.5) return candidate;
        }
        return ColorContrast.Mix(theme.Background, theme.Accent, faintest / 100d);
    }

    /// <summary>Mixes toward a color, starting at an amount, until the result is visibly apart from its neighbors.</summary>
    private static string Separate(string from, string toward, double amount, double minimum, params string[] neighbors)
    {
        for (; amount < 1; amount += .005)
        {
            var candidate = ColorContrast.Mix(from, toward, amount);
            if (neighbors.All(neighbor => ColorContrast.Difference(candidate, neighbor) >= minimum)) return candidate;
        }
        return toward;
    }
}

public static class ColorContrast
{
    public static double Ratio(string first, string second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    public static string Mix(string first, string second, double amount)
    {
        var a = Parse(first);
        var b = Parse(second);
        amount = Math.Clamp(amount, 0, 1);
        return $"#{Channel(a.R, b.R):X2}{Channel(a.G, b.G):X2}{Channel(a.B, b.B):X2}";
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
    }

    public static string Ensure(string color, IReadOnlyList<string> backgrounds, double minimum)
    {
        if (backgrounds.All(bg => Ratio(color, bg) >= minimum)) return color;
        var target = new[] { "#000000", "#FFFFFF" }
            .MaxBy(candidate => backgrounds.Min(bg => Ratio(candidate, bg)))!;
        // Search quantized sRGB values, so the returned hex actually meets the threshold.
        for (var step = 1; step <= 255; step++)
        {
            var candidate = Mix(color, target, step / 255.0);
            if (backgrounds.All(bg => Ratio(candidate, bg) >= minimum)) return candidate;
        }
        throw new InvalidOperationException("Palette surfaces cannot share a readable foreground.");
    }

    /// <summary>Perceptual OKLab distance, scaled by 100. About 2 is a just noticeable step between surfaces.</summary>
    public static double Difference(string first, string second)
    {
        var a = Oklab(first);
        var b = Oklab(second);
        return 100 * Math.Sqrt(Math.Pow(a.L - b.L, 2) + Math.Pow(a.A - b.A, 2) + Math.Pow(a.B - b.B, 2));
    }

    /// <summary>OKLab colorfulness; 0 is neutral gray.</summary>
    public static double Chroma(string hex)
    {
        var color = Oklab(hex);
        return Math.Sqrt(color.A * color.A + color.B * color.B);
    }

    private static (double L, double A, double B) Oklab(string hex)
    {
        var color = Parse(hex);
        var (red, green, blue) = (Linear(color.R), Linear(color.G), Linear(color.B));
        var l = Math.Cbrt(.4122214708 * red + .5363325363 * green + .0514459929 * blue);
        var m = Math.Cbrt(.2119034982 * red + .6806995451 * green + .1073969566 * blue);
        var s = Math.Cbrt(.0883024619 * red + .2817188376 * green + .6299787005 * blue);
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
            .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }

    private static double Luminance(string hex)
    {
        var color = Parse(hex);
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    private static double Linear(byte channel)
    {
        var value = channel / 255.0;
        return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
    }

    private static (byte R, byte G, byte B) Parse(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#') throw new ArgumentException("Expected #RRGGBB.", nameof(hex));
        return (byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }
}
