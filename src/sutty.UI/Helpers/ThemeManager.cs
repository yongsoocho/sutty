using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using sutty.Setting;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI;

namespace sutty.UI.Helpers;

public sealed record ThemePreset(
    string Name,
    bool IsDark,
    string RailTop,
    string RailBottom,
    IReadOnlyDictionary<string, string> Colors);

public static class ThemeManager
{
    public static IReadOnlyList<ThemePreset> Presets { get; } = ThemeCatalog.Presets
        .Select(definition =>
        {
            var palette = ApplicationPalette.Create(definition);
            return new ThemePreset(definition.Name, definition.IsDark,
                palette.RailTop, palette.RailBottom, palette.Colors);
        }).ToArray();

    public static ThemePreset Find(string name) =>
        Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];

    public static bool IsDark(string name) => Find(name).IsDark;

    public static void Apply(string name, FrameworkElement root)
    {
        var preset = Find(name);
        // Existing control aliases may still hold a brush from either dictionary.
        // Mutate both in place, including dark-to-dark switches, rather than replacing brushes.
        // Control states are XAML aliases of these roles, so they need no mapping here.
        foreach (var themeKey in new[] { "Dark", "Light" })
        {
            var dict = FindPaletteThemeDictionary(themeKey);
            if (dict is null) continue;
            foreach (var (key, hex) in preset.Colors)
                SetBrush(dict, key, hex);
            ApplyAccentBrushes(dict, preset);
            SetBrush(dict, "RailBg", preset.RailTop);
        }

        root.RequestedTheme = preset.IsDark ? ElementTheme.Dark : ElementTheme.Light;
    }

    private static void ApplyAccentBrushes(ResourceDictionary dict, ThemePreset preset)
    {
        var c = preset.Colors;
        SetGradient(dict, "AccentGradient", c["GradientStart"], c["GradientEnd"]);
        SetGradient(dict, "AppLogoGradient", c["GradientStart"], c["GradientEnd"]);
        SetGradient(dict, "AccentGradientHover", c["GradientHoverStart"], c["GradientHoverEnd"]);
        SetGradient(dict, "AccentIndicator", c["GradientStart"], c["GradientEnd"]);
    }

    private static void SetBrush(ResourceDictionary dict, string key, string hex)
    {
        if (dict.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            brush.Color = Parse(hex);
    }

    private static void SetGradient(ResourceDictionary dict, string key, string start, string end)
    {
        if (dict.TryGetValue(key, out var value) && value is LinearGradientBrush gradient && gradient.GradientStops.Count >= 2)
        {
            gradient.GradientStops[0].Color = Parse(start);
            gradient.GradientStops[^1].Color = Parse(end);
        }
    }

    private static ResourceDictionary? FindPaletteThemeDictionary(string themeKey)
    {
        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(themeKey, out var themed) &&
                themed is ResourceDictionary rd && rd.ContainsKey("PanelBg"))
                return rd;
        }
        return null;
    }

    private static Color Parse(string hex) => Color.FromArgb(255,
        Convert.ToByte(hex.Substring(1, 2), 16),
        Convert.ToByte(hex.Substring(3, 2), 16),
        Convert.ToByte(hex.Substring(5, 2), 16));
}
