using System;
using System.Collections.Generic;
using System.Linq;

namespace sutty.UI.Helpers;

/// <summary>Picks the coding fonts offered in Settings from the installed font families.</summary>
public static class TerminalFontCatalog
{
    public static readonly IReadOnlyList<string> CodingFonts =
    [
        "Consolas",
        "Cascadia Mono",
        "Cascadia Code",
        "JetBrains Mono",
        "Fira Code",
        "Source Code Pro",
        "D2Coding",
        "IBM Plex Mono",
    ];

    // GDI reports weights other than regular and bold as families of their own,
    // sometimes abbreviated: "Cascadia Code SemiBold", "IBM Plex Mono Medm".
    private static readonly HashSet<string> WeightWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Thin", "ExtraLight", "ExtLt", "UltraLight", "Light", "SemiLight", "Regular", "Retina",
        "Text", "Medium", "Medm", "SemiBold", "SmBld", "DemiBold", "Bold", "ExtraBold", "Black",
    };

    /// <summary>
    /// Returns the installed coding fonts, one entry per family. An installed font that is
    /// already configured stays first in the list even when it is not a coding font.
    /// </summary>
    public static string[] GetChoices(IReadOnlyList<string> installedFonts, string? currentFont)
    {
        var choices = CodingFonts
            .Where(font => installedFonts.Any(installed => IsSameFamily(installed, font)))
            .ToList();
        var current = currentFont?.Trim();
        if (!string.IsNullOrEmpty(current) &&
            !choices.Contains(current, StringComparer.OrdinalIgnoreCase) &&
            installedFonts.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            choices.Insert(0, current);
        }

        return [.. choices];
    }

    private static bool IsSameFamily(string installed, string family) =>
        installed.StartsWith(family, StringComparison.OrdinalIgnoreCase) &&
        (installed.Length == family.Length ||
         (installed[family.Length] == ' ' &&
          installed[family.Length..]
              .Split(' ', StringSplitOptions.RemoveEmptyEntries)
              .All(WeightWords.Contains)));
}
