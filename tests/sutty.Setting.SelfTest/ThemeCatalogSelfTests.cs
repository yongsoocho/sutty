using sutty.Setting;
using System.Xml.Linq;

internal static class ThemeCatalogSelfTests
{
    public static void Run()
    {
        var catalog = ThemeCatalog.Presets;
        Assert(catalog.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == catalog.Count,
            "unique persisted terminal ids");
        Assert(catalog.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == catalog.Count,
            "unique application theme names");
        VerifyContrastReferenceValues();
        VerifyNativeResourceCoverage(catalog);
        VerifyViewsUseColorRoles();

        foreach (var preset in catalog)
        {
            Assert(preset.AnsiColors.Count == 16 && preset.AnsiColors.All(IsRgb), $"{preset.Name} ANSI palette");
            Assert(new[] { preset.Background, preset.Foreground, preset.Accent, preset.SecondaryAccent, preset.Violet }
                .All(IsRgb), $"{preset.Name} UI palette");
            Assert(preset.Background != preset.Foreground, $"{preset.Name} visible terminal text");
            Assert(preset.Accent != preset.SecondaryAccent, $"{preset.Name} gradient stops");
            Assert(preset.Name.Length <= 64, $"{preset.Name} settings name length");
            VerifyApplicationPalette(preset);

            // Exercise the real settings save/load normalization, not just the catalog lookup.
            var result = SettingsService.Save(new AppSettings
            {
                Theme = preset.Name,
                TerminalTheme = preset.Id.ToLowerInvariant(),
            });
            Assert(result.Succeeded, $"{preset.Name} settings save");
            SettingsService.ResetForTests();
            var loaded = SettingsService.Load();
            Assert(loaded.Theme == preset.Name && loaded.TerminalTheme == preset.Id,
                $"{preset.Name} settings round trip and case normalization");
            Assert(ThemeCatalog.ResolveTerminal(ThemeCatalog.FollowApplication, loaded.Theme).Id == preset.Id,
                $"{preset.Name} follows named application palette");
        }

        Assert(new[] { "DeepField", "DeepFieldLight", "PlumPink", "Aubergine" }.All(id => ThemeCatalog.NormalizeTerminalId(id) == id),
            "current terminal ids survive");
        VerifyRenamedThemes();
        Assert(ThemeCatalog.NormalizeTerminalId("untrusted-theme") == ThemeCatalog.FollowApplication,
            "unknown terminal ids fall back safely");
        Assert(ThemeCatalog.ResolveTerminal("unknown", "Violet Dusk").Id == "VioletDusk",
            "unknown terminal ids follow the named app palette");
        Assert(ThemeCatalog.ResolveTerminal(null, "Ink Blue Light").Id == "InkBlueLight",
            "missing terminal preference follows light palette");
        Assert(ThemeCatalog.ResolveTerminal("GlacierBlue", "Violet Dusk").Id == "GlacierBlue", "independent terminal override");
        var violetDusk = ThemeCatalog.ResolveTerminal(ThemeCatalog.FollowApplication, "Violet Dusk");
        var oliveNeon = ThemeCatalog.ResolveTerminal(ThemeCatalog.FollowApplication, "Olive Neon");
        Assert(violetDusk.IsDark && oliveNeon.IsDark && violetDusk.Background != oliveNeon.Background &&
               !violetDusk.AnsiColors.SequenceEqual(oliveNeon.AnsiColors),
            "dark-to-dark switch changes the actual background and ANSI palette");
        Assert(ThemeCatalog.FindApplication("unknown").Name == "Dark", "unknown application fallback");
        Assert(catalog.Count >= 90 && catalog.Count(preset => !preset.IsDark) >= 25, "dark and light palette coverage");
        Console.WriteLine($"Theme catalog: {catalog.Count} named app/terminal palettes, persistence, and UI contrast passed.");
    }

    private static void VerifyApplicationPalette(ThemeDefinition preset)
    {
        var originalAnsi = preset.AnsiColors.ToArray();
        var palette = ApplicationPalette.Create(preset);
        var colors = palette.Colors;
        string[] surfaceKeys =
        [
            "AppBg", "PanelBg", "SidePanelBg", "CardBg", "CardBgHover", "InputBg", "PillBg",
            "ActiveTabBg", "SelectionBg", "SelectionBgHover",
            "StatusGreenBg", "StatusAmberBg", "StatusRedBg", "StatusIdleBg",
        ];
        string[] textKeys = ["TextPrimary", "TextMuted", "TextFaint", "TextPlaceholder"];
        string[] accentKeys = ["AccentBlue", "AccentTeal", "AccentViolet", "SelectionForeground", "StatusGreen", "StatusAmber", "StatusRed", "StatusIdle"];
        string[] controlKeys =
        [
            "CardBorder", "ShellBorder", "InputBorder", "Divider", "OutputGuide", "TerminalBg", "TerminalFg",
            "AccentForeground", "GradientStart", "GradientEnd", "GradientHoverStart", "GradientHoverEnd",
            "ControlAccentFill", "ControlAccentFillHover",
        ];
        foreach (var key in surfaceKeys.Concat(textKeys).Concat(accentKeys).Concat(controlKeys))
            Assert(colors.TryGetValue(key, out var value) && IsRgb(value), $"{preset.Name} valid {key} role");
        Assert(colors.Values.All(IsRgb) && IsRgb(palette.RailTop) && IsRgb(palette.RailBottom),
            $"{preset.Name} valid derived RGB values");
        var green = Channels(colors["StatusGreen"]);
        var amber = Channels(colors["StatusAmber"]);
        var red = Channels(colors["StatusRed"]);
        Assert(green.G > green.R && green.G > green.B && amber.R > amber.G && amber.G > amber.B &&
               red.R > red.G && red.R > red.B, $"{preset.Name} semantic states preserve recognizable hues");

        var surfaces = surfaceKeys.Select(key => (Name: key, Color: colors[key]))
            .Append(("RailTop", palette.RailTop))
            .Append(("RailBottom", palette.RailBottom));
        foreach (var (surfaceName, surfaceColor) in surfaces)
        {
            foreach (var role in textKeys.Concat(accentKeys))
                AssertContrast(colors[role], surfaceColor, 4.5, $"{preset.Name} {role} on {surfaceName}");
        }
        AssertContrast(colors["InputBorder"], colors["InputBg"], 3, $"{preset.Name} input boundary");
        AssertContrast(colors["InputBorder"], colors["CardBgHover"], 3, $"{preset.Name} hovered input boundary");
        AssertContrast(colors["AccentForeground"], colors["ControlAccentFill"], 4.5, $"{preset.Name} checked control glyph");
        AssertContrast(colors["AccentForeground"], colors["ControlAccentFillHover"], 4.5, $"{preset.Name} hovered checked control glyph");
        VerifyGradient(colors, "GradientStart", "GradientEnd", preset.Name);
        VerifyGradient(colors, "GradientHoverStart", "GradientHoverEnd", preset.Name);
        VerifyVisibleSteps(preset, palette);

        Assert(colors["TerminalBg"].Equals(preset.Background, StringComparison.OrdinalIgnoreCase) &&
               colors["TerminalFg"].Equals(preset.Foreground, StringComparison.OrdinalIgnoreCase),
            $"{preset.Name} terminal and application follow the same source palette");
        Assert(preset.AnsiColors.SequenceEqual(originalAnsi), $"{preset.Name} UI derivation preserves terminal ANSI values");
        var repeated = ApplicationPalette.Create(preset);
        Assert(colors.OrderBy(pair => pair.Key).SequenceEqual(repeated.Colors.OrderBy(pair => pair.Key)) &&
               palette.RailTop == repeated.RailTop && palette.RailBottom == repeated.RailBottom,
            $"{preset.Name} deterministic derived colors");
    }

    private static void VerifyRenamedThemes()
    {
        // Every name and terminal id an earlier version saved.
        (string Old, string Id, string Name)[] renamed =
        [
            ("Instagram", "PlumPink", "Plum Pink"), ("ChatGPT", "MonoLight", "Mono Light"),
            ("Claude", "WarmIvory", "Warm Ivory"), ("Ubuntu", "Aubergine", "Aubergine"),
            ("VS Code Dark+", "GraphiteBlue", "Graphite Blue"), ("VSCodeDarkPlus", "GraphiteBlue", "Graphite Blue"),
            ("VS Code Light+", "PaperBlue", "Paper Blue"), ("VSCodeLightPlus", "PaperBlue", "Paper Blue"),
            ("VS Code Dark Modern", "CharcoalSky", "Charcoal Sky"),
            ("VSCodeDarkModern", "CharcoalSky", "Charcoal Sky"),
            ("VS Code Light Modern", "WhiteAzure", "White Azure"),
            ("VSCodeLightModern", "WhiteAzure", "White Azure"), ("VS Code Quiet Light", "SoftLilac", "Soft Lilac"),
            ("VSCodeQuietLight", "SoftLilac", "Soft Lilac"), ("VS Code Abyss", "DeepSeaBlue", "Deep Sea Blue"),
            ("VSCodeAbyss", "DeepSeaBlue", "Deep Sea Blue"),
            ("VS Code Kimbie Dark", "RoastedAmber", "Roasted Amber"),
            ("VSCodeKimbieDark", "RoastedAmber", "Roasted Amber"), ("VS Code Red", "CrimsonDark", "Crimson Dark"),
            ("VSCodeRed", "CrimsonDark", "Crimson Dark"), ("VS Code Tomorrow Night Blue", "RoyalNavy", "Royal Navy"),
            ("VSCodeTomorrowNightBlue", "RoyalNavy", "Royal Navy"), ("Dracula", "VioletDusk", "Violet Dusk"),
            ("Monokai", "OliveNeon", "Olive Neon"), ("Monokai Dimmed", "RustCharcoal", "Rust Charcoal"),
            ("MonokaiDimmed", "RustCharcoal", "Rust Charcoal"), ("Atom One Dark", "SlateBlue", "Slate Blue"),
            ("AtomOneDark", "SlateBlue", "Slate Blue"), ("Atom One Light", "SlateBlueLight", "Slate Blue Light"),
            ("AtomOneLight", "SlateBlueLight", "Slate Blue Light"), ("One Dark Pro", "SlateVivid", "Slate Vivid"),
            ("OneDarkPro", "SlateVivid", "Slate Vivid"),
            ("One Dark Pro Darker", "SlateVividDeep", "Slate Vivid Deep"),
            ("OneDarkProDarker", "SlateVividDeep", "Slate Vivid Deep"), ("GitHub Dark", "InkBlue", "Ink Blue"),
            ("GitHubDark", "InkBlue", "Ink Blue"), ("GitHub Light", "InkBlueLight", "Ink Blue Light"),
            ("GitHubLight", "InkBlueLight", "Ink Blue Light"),
            ("GitHub Dark Dimmed", "InkBlueSoft", "Ink Blue Soft"),
            ("GitHubDarkDimmed", "InkBlueSoft", "Ink Blue Soft"),
            ("Solarized Dark", "TidepoolDark", "Tidepool Dark"), ("SolarizedDark", "TidepoolDark", "Tidepool Dark"),
            ("Solarized Light", "TidepoolLight", "Tidepool Light"),
            ("SolarizedLight", "TidepoolLight", "Tidepool Light"), ("Nord", "GlacierBlue", "Glacier Blue"),
            ("Tokyo Night", "NeonIndigo", "Neon Indigo"), ("TokyoNight", "NeonIndigo", "Neon Indigo"),
            ("Tokyo Night Storm", "IndigoSlate", "Indigo Slate"), ("TokyoNightStorm", "IndigoSlate", "Indigo Slate"),
            ("Tokyo Night Light", "IndigoMist", "Indigo Mist"), ("TokyoNightLight", "IndigoMist", "Indigo Mist"),
            ("Catppuccin Mocha", "PastelDusk", "Pastel Dusk"), ("CatppuccinMocha", "PastelDusk", "Pastel Dusk"),
            ("Catppuccin Macchiato", "PastelTwilight", "Pastel Twilight"),
            ("CatppuccinMacchiato", "PastelTwilight", "Pastel Twilight"),
            ("Catppuccin Frappé", "PastelHaze", "Pastel Haze"), ("CatppuccinFrappe", "PastelHaze", "Pastel Haze"),
            ("Catppuccin Latte", "PastelDawn", "Pastel Dawn"), ("CatppuccinLatte", "PastelDawn", "Pastel Dawn"),
            ("Gruvbox Dark", "HarvestDark", "Harvest Dark"), ("GruvboxDark", "HarvestDark", "Harvest Dark"),
            ("Gruvbox Light", "HarvestLight", "Harvest Light"), ("GruvboxLight", "HarvestLight", "Harvest Light"),
            ("Night Owl", "MidnightHarbor", "Midnight Harbor"), ("NightOwl", "MidnightHarbor", "Midnight Harbor"),
            ("Light Owl", "DaylightHarbor", "Daylight Harbor"), ("LightOwl", "DaylightHarbor", "Daylight Harbor"),
            ("Material", "SteelTeal", "Steel Teal"), ("Material Palenight", "DuskLavender", "Dusk Lavender"),
            ("MaterialPalenight", "DuskLavender", "Dusk Lavender"),
            ("Material Darker", "SteelCarbon", "Steel Carbon"), ("MaterialDarker", "SteelCarbon", "Steel Carbon"),
            ("Material Ocean", "SteelMidnight", "Steel Midnight"),
            ("MaterialOcean", "SteelMidnight", "Steel Midnight"), ("Material Lighter", "SteelPaper", "Steel Paper"),
            ("MaterialLighter", "SteelPaper", "Steel Paper"), ("Ayu Dark", "AmberNight", "Amber Night"),
            ("AyuDark", "AmberNight", "Amber Night"), ("Ayu Light", "AmberDay", "Amber Day"),
            ("AyuLight", "AmberDay", "Amber Day"), ("Ayu Mirage", "AmberDusk", "Amber Dusk"),
            ("AyuMirage", "AmberDusk", "Amber Dusk"), ("Cobalt2", "SapphireGold", "Sapphire Gold"),
            ("SynthWave '84", "NeonSunset", "Neon Sunset"), ("SynthWave84", "NeonSunset", "Neon Sunset"),
            ("Rosé Pine", "RoseDusk", "Rose Dusk"), ("RosePine", "RoseDusk", "Rose Dusk"),
            ("Rosé Pine Moon", "RoseTwilight", "Rose Twilight"), ("RosePineMoon", "RoseTwilight", "Rose Twilight"),
            ("Rosé Pine Dawn", "RoseMorning", "Rose Morning"), ("RosePineDawn", "RoseMorning", "Rose Morning"),
            ("Everforest Dark", "MossDark", "Moss Dark"), ("EverforestDark", "MossDark", "Moss Dark"),
            ("Everforest Light", "MossLight", "Moss Light"), ("EverforestLight", "MossLight", "Moss Light"),
            ("Kanagawa Wave", "SumiIndigo", "Sumi Indigo"), ("KanagawaWave", "SumiIndigo", "Sumi Indigo"),
            ("Kanagawa Dragon", "SumiAsh", "Sumi Ash"), ("KanagawaDragon", "SumiAsh", "Sumi Ash"),
            ("Kanagawa Lotus", "SumiParchment", "Sumi Parchment"),
            ("KanagawaLotus", "SumiParchment", "Sumi Parchment"), ("Horizon", "CoralNight", "Coral Night"),
            ("Horizon Bright", "CoralDay", "Coral Day"), ("HorizonBright", "CoralDay", "Coral Day"),
            ("Andromeda", "ElectricMint", "Electric Mint"), ("Poimandres", "SeafoamNight", "Seafoam Night"),
            ("Poimandres Storm", "SeafoamSlate", "Seafoam Slate"),
            ("PoimandresStorm", "SeafoamSlate", "Seafoam Slate"), ("Vesper", "PeachNoir", "Peach Noir"),
            ("Min Dark", "PlainGraphite", "Plain Graphite"), ("MinDark", "PlainGraphite", "Plain Graphite"),
            ("Min Light", "PlainPaper", "Plain Paper"), ("MinLight", "PlainPaper", "Plain Paper"),
            ("Darcula", "UmberGraphite", "Umber Graphite"),
        ];
        foreach (var (old, id, name) in renamed)
        {
            Assert(ThemeCatalog.Presets.All(preset => preset.Id != old && preset.Name != old), $"{old} is not offered");
            Assert(ThemeCatalog.FindApplication(old).Id == id && ThemeCatalog.ResolveTerminal(old, "Dark").Id == id,
                $"{old} lookup finds {name}");
            // A settings file written before the rename, including hand-edited case.
            foreach (var saved in new[] { old, old.ToLowerInvariant() })
            {
                File.WriteAllText(SettingsService.SettingsPath, $$"""{"Theme":"{{saved}}","TerminalTheme":"{{saved}}"}""");
                SettingsService.ResetForTests();
                var loaded = SettingsService.Load();
                Assert(loaded.Theme == name && loaded.TerminalTheme == id, $"saved {saved} loads as {name}");
                Assert(SettingsService.Save(loaded).Succeeded, $"{name} migrated settings save");
                SettingsService.ResetForTests();
                Assert(SettingsService.Load().Theme == name && !File.ReadAllText(SettingsService.SettingsPath).Contains(saved),
                    $"{saved} is rewritten as {name}");
            }
        }
        Assert(ThemeCatalog.MigrateApplicationName("Glacier Blue") == "Glacier Blue" &&
               ThemeCatalog.MigrateApplicationName("My Theme") == "My Theme", "other names are not migrated");
    }

    private static void VerifyGradient(IReadOnlyDictionary<string, string> colors, string startKey, string endKey, string theme)
    {
        for (var step = 0; step <= 20; step++)
        {
            var background = ColorContrast.Mix(colors[startKey], colors[endKey], step / 20d);
            AssertContrast(colors["AccentForeground"], background, 4.5, $"{theme} {startKey} gradient sample {step}");
        }

        // Near-complementary stops meet in a gray, muddy middle. Neutral themes are gray on purpose.
        var weakest = Math.Min(ColorContrast.Chroma(colors[startKey]), ColorContrast.Chroma(colors[endKey]));
        if (weakest < .02) return;
        var middle = Enumerable.Range(0, 21)
            .Min(step => ColorContrast.Chroma(ColorContrast.Mix(colors[startKey], colors[endKey], step / 20d)));
        Assert(middle >= weakest * .75,
            $"{theme} {startKey} gradient keeps its color through the middle ({middle / weakest:F2} >= 0.75); " +
            "pick a gradientEnd closer in hue in ThemeCatalog");
    }

    private static void VerifyVisibleSteps(ThemeDefinition preset, ApplicationPalette palette)
    {
        var colors = palette.Colors;
        AssertApart(colors["CardBgHover"], colors["CardBg"], 2, "hovered card");
        foreach (var (name, surface) in new[]
                 { ("rail", palette.RailTop), ("panel", colors["PanelBg"]), ("drop-down", colors["CardBg"]) })
            AssertApart(colors["SelectionBg"], surface, 2.5, $"selection on {name}");
        AssertApart(colors["SelectionBgHover"], colors["SelectionBg"], .5, "hovered selection");
        // Some palettes leave little room between a selected row and another hovered row. The selection
        // line then tells them apart, so it must be visible on the selection fill.
        if (ColorContrast.Difference(colors["SelectionBg"], colors["CardBgHover"]) < 2)
            foreach (var fill in new[] { "SelectionBg", "SelectionBgHover" })
                foreach (var stop in new[] { "GradientStart", "GradientEnd" })
                    AssertContrast(colors[stop], colors[fill], 3, $"{preset.Name} selection line {stop} on {fill}");
        AssertApart(colors["TextMuted"], colors["TextFaint"], ApplicationPalette.MinimumTextStepDifference, "muted and faint text");
        AssertApart(colors["TextPrimary"], colors["TextMuted"], ApplicationPalette.MinimumTextStepDifference, "primary and muted text");
        AssertApart(colors["SelectionForeground"], colors["StatusRed"], 8, "selected icon and failure red");
        if (!preset.IsDark)
            AssertApart(colors["AppBg"], colors["PanelBg"], ApplicationPalette.MinimumShellDifference, "shell and panel");

        // A strong tint may cost contrast only when the source foreground has none to spare.
        var selection = ApplicationPalette.TerminalSelection(preset);
        var available = ColorContrast.Ratio(preset.Foreground, preset.Background);
        AssertContrast(preset.Foreground, selection, available >= 5 ? 4.5 : available * .75, $"{preset.Name} selected terminal text");
        AssertApart(selection, preset.Background, 2.5, "terminal selection");

        void AssertApart(string first, string second, double minimum, string name)
        {
            var difference = ColorContrast.Difference(first, second);
            Assert(difference >= minimum, $"{preset.Name} {name} are visibly apart ({difference:F2} >= {minimum:F1})");
        }
    }

    // Colors in views must come from roles, or a theme switch cannot reach them.
    private static void VerifyViewsUseColorRoles()
    {
        var ui = Path.Combine(FindRepositoryRoot(), "src", "sutty.UI");
        foreach (var file in new[] { "Views", "Controls" }
                     .SelectMany(folder => Directory.GetFiles(Path.Combine(ui, folder), "*.xaml", SearchOption.AllDirectories)))
        {
            var literal = XDocument.Load(file).Descendants().Attributes()
                .FirstOrDefault(attribute => attribute.Value.Length is 4 or 5 or 7 or 9 && attribute.Value[0] == '#' &&
                                             attribute.Value.Skip(1).All(Uri.IsHexDigit));
            Assert(literal is null, $"{Path.GetFileName(file)} uses color roles, not {literal}");

            // An item style without the WinUI base falls back to an older template that draws no selection line.
            foreach (var list in XDocument.Load(file).Descendants()
                         .Where(element => element.Name.LocalName is "ListView" or "ComboBox" &&
                                           (string?)element.Attribute("SelectionMode") != "None"))
                foreach (var style in list.Elements().Where(element => element.Name.LocalName.EndsWith(".ItemContainerStyle"))
                             .Elements().Where(element => element.Name.LocalName == "Style"))
                    Assert(((string?)style.Attribute("BasedOn"))?.Contains($"Default{(string?)style.Attribute("TargetType")}Style") == true,
                        $"{Path.GetFileName(file)} {(string?)style.Attribute("TargetType")} style keeps the WinUI selection line");
        }

        // A dialog opens in its own popup and does not inherit the window's theme.
        foreach (var file in Directory.GetFiles(Path.Combine(ui, "Views"), "*.cs")
                     .Where(file => Path.GetFileName(file) != "ThemedDialogExtensions.cs"))
            Assert(!File.ReadAllText(file).Contains(".ShowAsync()", StringComparison.Ordinal),
                $"{Path.GetFileName(file)} opens dialogs with ShowThemedAsync");
    }

    private static void VerifyContrastReferenceValues()
    {
        Assert(Math.Abs(ColorContrast.Ratio("#000000", "#FFFFFF") - 21) < 0.000001,
            "black and white WCAG reference contrast");
        Assert(Math.Abs(ColorContrast.Ratio("#777777", "#777777") - 1) < 0.000001,
            "identical colors reference contrast");
        Assert(Math.Abs(ColorContrast.Ratio("#777777", "#FFFFFF") - 4.478089) < 0.000001,
            "sRGB gamma correction reference contrast");
        Assert(Math.Abs(ColorContrast.Difference("#000000", "#FFFFFF") - 100) < 0.001 &&
               ColorContrast.Difference("#777777", "#777777") == 0, "OKLab black, white, and identical distances");
        Assert(ColorContrast.Chroma("#777777") < 0.001 && Math.Abs(ColorContrast.Chroma("#FF0000") - 0.2577) < 0.001,
            "OKLab gray and red reference chroma");
        Assert(ColorContrast.Mix("#000000", "#FFFFFF", 0.5).Equals("#808080", StringComparison.OrdinalIgnoreCase),
            "sRGB gradient interpolation reference color");
    }

    private static void VerifyNativeResourceCoverage(IReadOnlyList<ThemeDefinition> catalog)
    {
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var path = Path.Combine(FindRepositoryRoot(), "src", "sutty.UI", "Styles", "Palette.xaml");
        var document = XDocument.Load(path);
        var dictionaries = document.Descendants(ui + "ResourceDictionary")
            .Where(element => (string?)element.Attribute(xaml + "Key") is "Dark" or "Light").ToArray();
        Assert(dictionaries.Length == 2, "native dark/light theme dictionaries exist");
        // WinUI resolves plain dictionary entries before ThemeDictionaries. A repeated key would pin
        // one color in every theme while the derived palette still looks correct.
        var pinned = document.Root!.Elements().Select(element => (string?)element.Attribute(xaml + "Key")).OfType<string>()
            .Intersect(dictionaries.Elements().Select(element => (string?)element.Attribute(xaml + "Key")).OfType<string>()).ToArray();
        Assert(pinned.Length == 0, $"no theme role is pinned outside the theme dictionaries: {string.Join(", ", pinned)}");
        string[] gradientRoles = ["GradientStart", "GradientEnd", "GradientHoverStart", "GradientHoverEnd"];
        var roles = ApplicationPalette.Create(catalog[0]).Colors.Keys.Except(gradientRoles).ToArray();
        var keySets = new List<string[]>();
        foreach (var dictionary in dictionaries)
        {
            var name = (string)dictionary.Attribute(xaml + "Key")!;
            var keyed = dictionary.Elements().Where(element => element.Attribute(xaml + "Key") is not null).ToArray();
            Assert(keyed.Select(element => (string)element.Attribute(xaml + "Key")!).Distinct().Count() == keyed.Length,
                $"native {name} has unique resource keys");
            var resources = keyed.ToDictionary(element => (string)element.Attribute(xaml + "Key")!, StringComparer.Ordinal);
            keySets.Add(resources.Keys.Order(StringComparer.Ordinal).ToArray());
            foreach (var role in roles)
                Assert(resources.TryGetValue(role, out var resource) && resource.Name == ui + "SolidColorBrush",
                    $"native {name} provides mutable {role} brush");
            foreach (var alias in keyed.Where(element => element.Name == ui + "StaticResource"))
            {
                var target = (string?)alias.Attribute("ResourceKey");
                Assert(target is not null && resources.TryGetValue(target, out var role) && role.IsBefore(alias) &&
                       role.Name != ui + "StaticResource",
                    $"native {name} alias {alias.Attribute(xaml + "Key")?.Value} points directly to an earlier role");
            }

            // Startup fallbacks must match the palette that replaces them, and only roles may own a color.
            var theme = catalog.Single(candidate => candidate.Name == name);
            var palette = ApplicationPalette.Create(theme);
            foreach (var brush in keyed.Where(element => element.Name == ui + "SolidColorBrush"))
            {
                var key = (string)brush.Attribute(xaml + "Key")!;
                var color = (string?)brush.Attribute("Color");
                if (color == "Transparent") continue;
                var expected = key == "RailBg" ? palette.RailTop : palette.Colors.GetValueOrDefault(key);
                Assert(expected is not null, $"native {name} {key} aliases a role instead of owning {color}");
                Assert(string.Equals(color, expected, StringComparison.OrdinalIgnoreCase),
                    $"native {name} {key} fallback {color} matches the derived {expected}");
            }
            // The selection line carries the difference between selected and hovered rows in close palettes.
            foreach (var key in new[]
                     {
                         "ListViewItemSelectionIndicatorBrush", "ListViewItemSelectionIndicatorPointerOverBrush",
                         "TreeViewItemSelectionIndicatorForeground", "TreeViewItemSelectionIndicatorForegroundPointerOver",
                         "ComboBoxItemPillFillBrush",
                     })
                Assert(resources.TryGetValue(key, out var line) && (string?)line.Attribute("ResourceKey") == "AccentIndicator",
                    $"native {name} {key} draws the theme's selection line");
            foreach (var key in new[] { "AccentGradient", "AppLogoGradient", "AccentGradientHover", "AccentIndicator" })
                Assert(resources.TryGetValue(key, out var resource) && resource.Name == ui + "LinearGradientBrush" &&
                       resource.Elements(ui + "GradientStop").Count() == 2, $"native {name} mutable {key} gradient");
        }
        Assert(keySets[0].SequenceEqual(keySets[1]), "native dark/light dictionaries expose identical resource keys");
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "src", "sutty.UI", "Styles", "Palette.xaml")))
                    return directory.FullName;
        }
        throw new DirectoryNotFoundException("Theme self-tests require the source repository's Palette.xaml.");
    }

    private static void AssertContrast(string foreground, string background, double minimum, string name)
    {
        var ratio = ColorContrast.Ratio(foreground, background);
        Assert(ratio + 0.000001 >= minimum, $"{name} contrast {ratio:F3} >= {minimum:F1}");
    }

    private static bool IsRgb(string value) => value.Length == 7 && value[0] == '#' &&
        value.Skip(1).All(Uri.IsHexDigit);

    private static (byte R, byte G, byte B) Channels(string color) =>
        (Convert.ToByte(color[1..3], 16), Convert.ToByte(color[3..5], 16), Convert.ToByte(color[5..7], 16));

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Theme self-test failed: {name}.");
    }
}
