using System.Collections.ObjectModel;

namespace sutty.Setting;

/// <summary>
/// A shared palette identity for app chrome, terminal ANSI colors, and persisted settings.
/// Everything theme-specific lives here: ApplicationPalette derives roles without knowing any theme id.
/// </summary>
/// <param name="GradientStart">First signature gradient stop; also tints selection surfaces.</param>
/// <param name="GradientEnd">Second stop. Must blend with the first without a gray midpoint (self-tested).</param>
/// <param name="Overrides">Hand-tuned application roles that replace the derived value.</param>
public sealed record ThemeDefinition(
    string Id,
    string Name,
    bool IsDark,
    string Background,
    string Foreground,
    string Accent,
    string SecondaryAccent,
    string Violet,
    string GradientStart,
    string GradientEnd,
    IReadOnlyList<string> AnsiColors,
    IReadOnlyDictionary<string, string> Overrides);

/// <summary>
/// Familiar editor palettes adapted to Sutty's gradient UI. Names and terminal ids are persisted:
/// when one changes, add the old value to RenamedThemes so saved preferences keep their palette.
/// Palette sources are in docs/THEMES.md and licenses in THIRD_PARTY_NOTICES.txt.
/// </summary>
public static class ThemeCatalog
{
    public const string FollowApplication = "FollowApplication";

    // Saved value -> current id: every earlier theme name and terminal id. Keys ignore case.
    private static readonly Dictionary<string, string> RenamedThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Instagram"] = "PlumPink",
        ["ChatGPT"] = "MonoLight",
        ["Claude"] = "WarmIvory",
        ["Ubuntu"] = "Aubergine",
        ["VS Code Dark+"] = "GraphiteBlue",
        ["VSCodeDarkPlus"] = "GraphiteBlue",
        ["VS Code Light+"] = "PaperBlue",
        ["VSCodeLightPlus"] = "PaperBlue",
        ["VS Code Dark Modern"] = "CharcoalSky",
        ["VSCodeDarkModern"] = "CharcoalSky",
        ["VS Code Light Modern"] = "WhiteAzure",
        ["VSCodeLightModern"] = "WhiteAzure",
        ["VS Code Quiet Light"] = "SoftLilac",
        ["VSCodeQuietLight"] = "SoftLilac",
        ["VS Code Abyss"] = "DeepSeaBlue",
        ["VSCodeAbyss"] = "DeepSeaBlue",
        ["VS Code Kimbie Dark"] = "RoastedAmber",
        ["VSCodeKimbieDark"] = "RoastedAmber",
        ["VS Code Red"] = "CrimsonDark",
        ["VSCodeRed"] = "CrimsonDark",
        ["VS Code Tomorrow Night Blue"] = "RoyalNavy",
        ["VSCodeTomorrowNightBlue"] = "RoyalNavy",
        ["Dracula"] = "VioletDusk",
        ["Monokai"] = "OliveNeon",
        ["Monokai Dimmed"] = "RustCharcoal",
        ["MonokaiDimmed"] = "RustCharcoal",
        ["Atom One Dark"] = "SlateBlue",
        ["AtomOneDark"] = "SlateBlue",
        ["Atom One Light"] = "SlateBlueLight",
        ["AtomOneLight"] = "SlateBlueLight",
        ["One Dark Pro"] = "SlateVivid",
        ["OneDarkPro"] = "SlateVivid",
        ["One Dark Pro Darker"] = "SlateVividDeep",
        ["OneDarkProDarker"] = "SlateVividDeep",
        ["GitHub Dark"] = "InkBlue",
        ["GitHubDark"] = "InkBlue",
        ["GitHub Light"] = "InkBlueLight",
        ["GitHubLight"] = "InkBlueLight",
        ["GitHub Dark Dimmed"] = "InkBlueSoft",
        ["GitHubDarkDimmed"] = "InkBlueSoft",
        ["Solarized Dark"] = "TidepoolDark",
        ["SolarizedDark"] = "TidepoolDark",
        ["Solarized Light"] = "TidepoolLight",
        ["SolarizedLight"] = "TidepoolLight",
        ["Nord"] = "GlacierBlue",
        ["Tokyo Night"] = "NeonIndigo",
        ["TokyoNight"] = "NeonIndigo",
        ["Tokyo Night Storm"] = "IndigoSlate",
        ["TokyoNightStorm"] = "IndigoSlate",
        ["Tokyo Night Light"] = "IndigoMist",
        ["TokyoNightLight"] = "IndigoMist",
        ["Catppuccin Mocha"] = "PastelDusk",
        ["CatppuccinMocha"] = "PastelDusk",
        ["Catppuccin Macchiato"] = "PastelTwilight",
        ["CatppuccinMacchiato"] = "PastelTwilight",
        ["Catppuccin Frappé"] = "PastelHaze",
        ["CatppuccinFrappe"] = "PastelHaze",
        ["Catppuccin Latte"] = "PastelDawn",
        ["CatppuccinLatte"] = "PastelDawn",
        ["Gruvbox Dark"] = "HarvestDark",
        ["GruvboxDark"] = "HarvestDark",
        ["Gruvbox Light"] = "HarvestLight",
        ["GruvboxLight"] = "HarvestLight",
        ["Night Owl"] = "MidnightHarbor",
        ["NightOwl"] = "MidnightHarbor",
        ["Light Owl"] = "DaylightHarbor",
        ["LightOwl"] = "DaylightHarbor",
        ["Material"] = "SteelTeal",
        ["Material Palenight"] = "DuskLavender",
        ["MaterialPalenight"] = "DuskLavender",
        ["Material Darker"] = "SteelCarbon",
        ["MaterialDarker"] = "SteelCarbon",
        ["Material Ocean"] = "SteelMidnight",
        ["MaterialOcean"] = "SteelMidnight",
        ["Material Lighter"] = "SteelPaper",
        ["MaterialLighter"] = "SteelPaper",
        ["Ayu Dark"] = "AmberNight",
        ["AyuDark"] = "AmberNight",
        ["Ayu Light"] = "AmberDay",
        ["AyuLight"] = "AmberDay",
        ["Ayu Mirage"] = "AmberDusk",
        ["AyuMirage"] = "AmberDusk",
        ["Cobalt2"] = "SapphireGold",
        ["SynthWave '84"] = "NeonSunset",
        ["SynthWave84"] = "NeonSunset",
        ["Rosé Pine"] = "RoseDusk",
        ["RosePine"] = "RoseDusk",
        ["Rosé Pine Moon"] = "RoseTwilight",
        ["RosePineMoon"] = "RoseTwilight",
        ["Rosé Pine Dawn"] = "RoseMorning",
        ["RosePineDawn"] = "RoseMorning",
        ["Everforest Dark"] = "MossDark",
        ["EverforestDark"] = "MossDark",
        ["Everforest Light"] = "MossLight",
        ["EverforestLight"] = "MossLight",
        ["Kanagawa Wave"] = "SumiIndigo",
        ["KanagawaWave"] = "SumiIndigo",
        ["Kanagawa Dragon"] = "SumiAsh",
        ["KanagawaDragon"] = "SumiAsh",
        ["Kanagawa Lotus"] = "SumiParchment",
        ["KanagawaLotus"] = "SumiParchment",
        ["Horizon"] = "CoralNight",
        ["Horizon Bright"] = "CoralDay",
        ["HorizonBright"] = "CoralDay",
        ["Andromeda"] = "ElectricMint",
        ["Poimandres"] = "SeafoamNight",
        ["Poimandres Storm"] = "SeafoamSlate",
        ["PoimandresStorm"] = "SeafoamSlate",
        ["Vesper"] = "PeachNoir",
        ["Min Dark"] = "PlainGraphite",
        ["MinDark"] = "PlainGraphite",
        ["Min Light"] = "PlainPaper",
        ["MinLight"] = "PlainPaper",
        ["Darcula"] = "UmberGraphite",
    };

    private const string DefaultDarkAnsi = "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF";
    private const string DefaultLightAnsi = "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5";
    private const string TidepoolAnsi = "073642 DC322F 859900 B58900 268BD2 D33682 2AA198 EEE8D5 002B36 CB4B16 586E75 657B83 839496 6C71C4 93A1A1 FDF6E3";
    private const string IndigoAnsi = "15161E F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF A9B1D6 414868 F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF C0CAF5";
    private const string SlateVividAnsi = "3F4451 E05561 8CC265 D18F52 4AA5F0 C162DE 42B3C2 D7DAE0 4F5666 FF616E A5E075 F0A45D 4DC4FF DE73FF 4CD1E0 E6E6E6";
    private const string NavyAnsi = "111111 FF9DA4 D1F1A9 FFEEAD BBDAFF EBBBFF 99FFFF CCCCCC 333333 FF7882 B8F171 FFE580 80BAFF D778FF 78FFFF FFFFFF";
    private const string SteelAnsi = "000000 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF EEFFFF 546E7A F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF";

    public static IReadOnlyList<ThemeDefinition> Presets { get; } = Array.AsReadOnly<ThemeDefinition>(
    [
        Create("DeepField", "Dark", true, "0A0D10", "9FB0C0", "2BC7B5", "5BDCCB", "78A9EE",
            "111827 FF6B7A 66D9A6 F6C76A 72A7FF C792EA 6EE7D8 D7E2F0 637083 FF8793 83E6BB FFDC8A 93BDFF DDB3F4 99F6E4 FFFFFF",
            gradientStart: "2E7CD6", gradientEnd: "14A79C", overrides: new()
            {
                ["AppBg"] = "#0B0E11", ["RailBg"] = "#0E1216", ["SidePanelBg"] = "#10141A",
                ["CardBg"] = "#12171D", ["CardBgHover"] = "#161C22", ["ActiveTabBg"] = "#151B22",
                ["InputBg"] = "#0C1015", ["PillBg"] = "#12171D", ["TextPrimary"] = "#E8EDF2",
                ["SelectionForeground"] = "#5BDCCB",
            }),
        Create("DeepFieldLight", "Light", false, "FFFFFF", "48545F", "0FA396", "0B7C72", "2570C8", DefaultLightAnsi,
            gradientStart: "2570C8", overrides: new()
            {
                ["AppBg"] = "#EDF0F3", ["RailBg"] = "#E4E9EE", ["SidePanelBg"] = "#F7F9FA",
                ["CardBg"] = "#FFFFFF", ["CardBgHover"] = "#E4E9EE", ["ActiveTabBg"] = "#FFFFFF",
                ["PillBg"] = "#EDF0F3", ["TextPrimary"] = "#1C2530",
            }),
        Create("PlumPink", "Plum Pink", true, "191122", "F8EFFB", "AE72FF", "FF509D", "E695FF",
            "251930 FF7189 66DFAD FFC86A 91A6FF F77BDC 67D9F0 EADDF2 95849F FF97A8 93F1CA FFDB96 B3C0FF FFA1E2 98EFFA FFFFFF"),
        Create("MonoLight", "Mono Light", false, "FFFFFF", "212121", "171717", "555555", "454545", DefaultLightAnsi,
            overrides: new() { ["SelectionForeground"] = "#171717" }),
        Create("WarmIvory", "Warm Ivory", false, "FAF7F0", "352F29", "B54F2B", "914120", "945338",
            "302B26 B63830 367044 865811 315E99 884A78 176B70 635B52 766C61 C33D27 447634 94521E 4165A5 994A73 147077 81776C"),
        Create("GraphiteBlue", "Graphite Blue", true, "1E1E1E", "D4D4D4", "569CD6", "4EC9B0", "C586C0", DefaultDarkAnsi),
        Create("PaperBlue", "Paper Blue", false, "FFFFFF", "000000", "0451A5", "008577", "AF00DB", DefaultLightAnsi),
        Create("CharcoalSky", "Charcoal Sky", true, "1F1F1F", "CCCCCC", "4DAAFC", "4EC9B0", "C586C0", DefaultDarkAnsi),
        Create("WhiteAzure", "White Azure", false, "FFFFFF", "3B3B3B", "005FB8", "008577", "8250DF", DefaultLightAnsi),
        Create("SoftLilac", "Soft Lilac", false, "F5F5F5", "333333", "705697", "448C27", "7A3E9D", DefaultLightAnsi,
            gradientEnd: "4B69C6"),
        Create("DeepSeaBlue", "Deep Sea Blue", true, "000C18", "6688CC", "80BAFF", "99FFFF", "D778FF", NavyAnsi),
        Create("RoastedAmber", "Roasted Amber", true, "221A0F", "D3AF86", "F79A32", "8AB1B0", "98676A", DefaultDarkAnsi,
            gradientEnd: "F06431", overrides: new() { ["SelectionForeground"] = "#F79A32" }),
        Create("CrimsonDark", "Crimson Dark", true, "390000", "F8F8F8", "FF6262", "9DF39F", "FEC758", DefaultDarkAnsi,
            gradientEnd: "FEC758"),
        Create("RoyalNavy", "Royal Navy", true, "002451", "FFFFFF", "BBDAFF", "99FFFF", "EBBBFF", NavyAnsi),
        Create("VioletDusk", "Violet Dusk", true, "282A36", "F8F8F2", "BD93F9", "8BE9FD", "FF79C6",
            "21222C FF5555 50FA7B F1FA8C BD93F9 FF79C6 8BE9FD F8F8F2 6272A4 FF6E6E 69FF94 FFFFA5 D6ACFF FF92DF A4FFFF FFFFFF"),
        Create("OliveNeon", "Olive Neon", true, "272822", "F8F8F2", "F92672", "AE81FF", "66D9EF",
            "333333 C4265E 86B42B B3B42B 6A7EC8 8C6BC8 56ADBC E3E3DD 666666 F92672 A6E22E E2E22E 819AFF AE81FF 66D9EF F8F8F2"),
        Create("RustCharcoal", "Rust Charcoal", true, "1E1E1E", "C5C8C6", "CE6700", "9872A2", "6089B4",
            "1E1E1E C7444A 98A64A D0B344 6089B4 9872A2 5C9A9A C5C8C6 666666 D8797C B3BE68 E5CE78 81A2BE B294BB 8ABEB7 F8F8F2"),
        Create("SlateBlue", "Slate Blue", true, "282C34", "ABB2BF", "61AFEF", "56B6C2", "C678DD",
            "1E2127 E06C75 98C379 E5C07B 61AFEF C678DD 56B6C2 ABB2BF 5C6370 E06C75 98C379 E5C07B 61AFEF C678DD 56B6C2 FFFFFF"),
        Create("SlateBlueLight", "Slate Blue Light", false, "FAFAFA", "383A42", "4078F2", "0184BC", "A626A4",
            "383A42 E45649 50A14F C18401 4078F2 A626A4 0184BC A0A1A7 696C77 E45649 50A14F C18401 4078F2 A626A4 0184BC F0F0F0"),
        Create("SlateVivid", "Slate Vivid", true, "282C34", "ABB2BF", "61AFEF", "56B6C2", "C678DD", SlateVividAnsi),
        Create("SlateVividDeep", "Slate Vivid Deep", true, "23272E", "ABB2BF", "61AFEF", "56B6C2", "C678DD", SlateVividAnsi),
        Create("InkBlue", "Ink Blue", true, "0D1117", "C9D1D9", "58A6FF", "3FB950", "BC8CFF",
            "484F58 FF7B72 3FB950 D29922 58A6FF BC8CFF 39C5CF B1BAC4 6E7681 FFA198 56D364 E3B341 79C0FF D2A8FF 56D4DD F0F6FC",
            gradientEnd: "BC8CFF"),
        Create("InkBlueLight", "Ink Blue Light", false, "FFFFFF", "24292F", "0969DA", "1A7F37", "8250DF",
            "24292F CF222E 116329 4D2D00 0969DA 8250DF 1B7C83 6E7781 57606A A40E26 1A7F37 633C01 218BFF A475F9 3192AA 8C959F",
            gradientEnd: "8250DF"),
        Create("InkBlueSoft", "Ink Blue Soft", true, "22272E", "ADBAC7", "539BF5", "57AB5A", "B083F0",
            "545D68 F47067 57AB5A C69026 539BF5 B083F0 39C5CF 909DAB 636E7B FF938A 6BC46D DAAB44 6CB6FF DCBDFB 56D4DD CDD9E5",
            gradientEnd: "B083F0"),
        Create("TidepoolDark", "Tidepool Dark", true, "002B36", "93A1A1", "268BD2", "2AA198", "6C71C4", TidepoolAnsi),
        Create("TidepoolLight", "Tidepool Light", false, "FDF6E3", "657B83", "268BD2", "2AA198", "6C71C4", TidepoolAnsi),
        Create("GlacierBlue", "Glacier Blue", true, "2E3440", "D8DEE9", "88C0D0", "8FBCBB", "B48EAD",
            "3B4252 BF616A A3BE8C EBCB8B 81A1C1 B48EAD 88C0D0 E5E9F0 4C566A BF616A A3BE8C EBCB8B 81A1C1 B48EAD 8FBCBB ECEFF4"),
        Create("NeonIndigo", "Neon Indigo", true, "1A1B26", "A9B1D6", "7AA2F7", "7DCFFF", "BB9AF7", IndigoAnsi),
        Create("IndigoSlate", "Indigo Slate", true, "24283B", "A9B1D6", "7AA2F7", "73DACA", "BB9AF7", IndigoAnsi),
        Create("IndigoMist", "Indigo Mist", false, "D5D6DB", "343B58", "34548A", "0F4B6E", "5A4A78",
            "0F0F14 8C4351 485E30 8F5E15 34548A 5A4A78 0F4B6E 9699A3 9699A3 8C4351 485E30 8F5E15 34548A 5A4A78 0F4B6E D5D6DB"),
        Create("PastelDusk", "Pastel Dusk", true, "1E1E2E", "CDD6F4", "CBA6F7", "89DCEB", "F5C2E7",
            "45475A F38BA8 A6E3A1 F9E2AF 89B4FA F5C2E7 94E2D5 BAC2DE 585B70 F38BA8 A6E3A1 F9E2AF 89B4FA F5C2E7 94E2D5 A6ADC8"),
        Create("PastelTwilight", "Pastel Twilight", true, "24273A", "CAD3F5", "C6A0F6", "91D7E3", "F5BDE6",
            "494D64 ED8796 A6DA95 EED49F 8AADF4 F5BDE6 8BD5CA B8C0E0 5B6078 ED8796 A6DA95 EED49F 8AADF4 F5BDE6 8BD5CA A5ADCB"),
        Create("PastelHaze", "Pastel Haze", true, "303446", "C6D0F5", "CA9EE6", "99D1DB", "F4B8E4",
            "51576D E78284 A6D189 E5C890 8CAAEE F4B8E4 81C8BE B5BFE2 626880 E78284 A6D189 E5C890 8CAAEE F4B8E4 81C8BE A5ADCE"),
        Create("PastelDawn", "Pastel Dawn", false, "EFF1F5", "4C4F69", "8839EF", "179299", "EA76CB",
            "5C5F77 D20F39 40A02B DF8E1D 1E66F5 EA76CB 179299 ACB0BE 6C6F85 D20F39 40A02B DF8E1D 1E66F5 EA76CB 179299 BCC0CC"),
        Create("HarvestDark", "Harvest Dark", true, "282828", "EBDBB2", "FABD2F", "8EC07C", "D3869B",
            "282828 CC241D 98971A D79921 458588 B16286 689D6A A89984 928374 FB4934 B8BB26 FABD2F 83A598 D3869B 8EC07C EBDBB2"),
        Create("HarvestLight", "Harvest Light", false, "FBF1C7", "3C3836", "AF3A03", "427B58", "8F3F71",
            "FBF1C7 CC241D 98971A D79921 458588 B16286 689D6A 7C6F64 928374 9D0006 79740E B57614 076678 8F3F71 427B58 3C3836",
            gradientEnd: "8F3F71"),
        Create("MidnightHarbor", "Midnight Harbor", true, "011627", "D6DEEB", "82AAFF", "7FDBCA", "C792EA",
            "011627 EF5350 22DA6E ADDB67 82AAFF C792EA 21C7A8 FFFFFF 575656 EF5350 22DA6E FAD430 82AAFF C792EA 7FDBCA FFFFFF"),
        Create("DaylightHarbor", "Daylight Harbor", false, "FBFBFB", "403F53", "4876D6", "08916A", "994CC3",
            "403F53 DE3D3B 08916A E0AF02 4876D6 994CC3 0C969B 90A7B2 989FB1 DE3D3B 08916A E0AF02 4876D6 994CC3 0C969B D6DEEB"),
        Create("SteelTeal", "Steel Teal", true, "263238", "EEFFFF", "82AAFF", "80CBC4", "C792EA",
            "263238 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF EEFFFF 546E7A F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        Create("DuskLavender", "Dusk Lavender", true, "292D3E", "A6ACCD", "C792EA", "89DDFF", "F07178",
            "292D3E F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF A6ACCD 676E95 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        Create("SteelCarbon", "Steel Carbon", true, "212121", "EEFFFF", "82AAFF", "80CBC4", "C792EA", SteelAnsi),
        Create("SteelMidnight", "Steel Midnight", true, "0F111A", "BABED8", "82AAFF", "80CBC4", "C792EA", SteelAnsi),
        Create("SteelPaper", "Steel Paper", false, "FAFAFA", "546E7A", "6182B8", "39ADB5", "9C3EDA",
            "000000 E53935 91B859 E2931D 6182B8 9C3EDA 39ADB5 90A4AE 546E7A E53935 91B859 E2931D 6182B8 945EB8 39ADB5 FFFFFF"),
        Create("AmberNight", "Amber Night", true, "0B0E14", "BFBDB6", "E6B450", "39BAE6", "D2A6FF",
            "01060E F07178 AAD94C FFB454 59C2FF D2A6FF 95E6CB BFBDB6 565B66 F07178 AAD94C FFB454 59C2FF D2A6FF 95E6CB F3F4F5",
            gradientEnd: "F07178", overrides: new() { ["SelectionForeground"] = "#E6B450" }),
        Create("AmberDay", "Amber Day", false, "F8F9FA", "5C6166", "BF7F00", "399EE6", "A37ACC",
            "5C6166 F07171 86B300 F2AE49 399EE6 A37ACC 4CBF99 ABB0B6 8A9199 F07171 86B300 F2AE49 399EE6 A37ACC 4CBF99 F8F9FA",
            gradientEnd: "F07171", overrides: new() { ["SelectionForeground"] = "#BF7F00" }),
        Create("AmberDusk", "Amber Dusk", true, "1F2430", "CCCAC2", "FFCC66", "73D0FF", "D4BFFF",
            "191E2A F28779 D5FF80 FFD173 73D0FF D4BFFF 95E6CB CCCAC2 707A8C F28779 D5FF80 FFD173 73D0FF D4BFFF 95E6CB F3F4F5",
            gradientEnd: "F28779", overrides: new() { ["SelectionForeground"] = "#FFCC66" }),
        Create("SapphireGold", "Sapphire Gold", true, "193549", "FFFFFF", "FFC600", "00BBFF", "FF9D00",
            "000000 FF0000 3AD900 FFC600 0088FF FF628C 80FCFF FFFFFF 555555 FF628C A5FF90 FFFF00 9EFFFF FF9D00 80FCFF FFFFFF",
            gradientEnd: "FF9D00"),
        Create("NeonSunset", "Neon Sunset", true, "262335", "F0EFF1", "FF7EDB", "36F9F6", "B893CE",
            "241B2F FE4450 72F1B8 F97E72 03EDF9 FF7EDB 36F9F6 F0EFF1 614D85 FE4450 72F1B8 FFEA00 03EDF9 FF7EDB 36F9F6 FFFFFF",
            gradientEnd: "F97E72", overrides: new() { ["SelectionForeground"] = "#FF7EDB" }),
        Create("Aubergine", "Aubergine", true, "300A24", "EEEEEC", "E95420", "AD7FA8", "729FCF",
            "2E3436 CC0000 4E9A06 C4A000 3465A4 75507B 06989A D3D7CF 555753 EF2929 8AE234 FCE94F 729FCF AD7FA8 34E2E2 EEEEEC"),
        Create("RoseDusk", "Rose Dusk", true, "191724", "E0DEF4", "EBBCBA", "9CCFD8", "C4A7E7",
            "26233A EB6F92 31748F F6C177 9CCFD8 C4A7E7 EBBCBA E0DEF4 908CAA EB6F92 31748F F6C177 9CCFD8 C4A7E7 EBBCBA E0DEF4",
            gradientEnd: "C4A7E7"),
        Create("RoseTwilight", "Rose Twilight", true, "232136", "E0DEF4", "EA9A97", "9CCFD8", "C4A7E7",
            "393552 EB6F92 3E8FB0 F6C177 9CCFD8 C4A7E7 EA9A97 E0DEF4 908CAA EB6F92 3E8FB0 F6C177 9CCFD8 C4A7E7 EA9A97 E0DEF4",
            gradientEnd: "C4A7E7"),
        Create("RoseMorning", "Rose Morning", false, "FAF4ED", "575279", "D7827E", "56949F", "907AA9",
            "F2E9E1 B4637A 286983 EA9D34 56949F 907AA9 D7827E 575279 797593 B4637A 286983 EA9D34 56949F 907AA9 D7827E 575279",
            gradientEnd: "907AA9"),
        Create("MossDark", "Moss Dark", true, "2D353B", "D3C6AA", "A7C080", "7FBBB3", "D699B6",
            "343F44 E67E80 A7C080 DBBC7F 7FBBB3 D699B6 83C092 D3C6AA 859289 E67E80 A7C080 DBBC7F 7FBBB3 D699B6 83C092 D3C6AA"),
        Create("MossLight", "Moss Light", false, "FDF6E3", "5C6A72", "8DA101", "35A77C", "DF69BA",
            "5C6A72 F85552 8DA101 DFA000 3A94C5 DF69BA 35A77C 939F91 5C6A72 F85552 8DA101 DFA000 3A94C5 DF69BA 35A77C F4F0D9"),
        Create("SumiIndigo", "Sumi Indigo", true, "1F1F28", "DCD7BA", "7E9CD8", "7AA89F", "957FB8",
            "16161D C34043 76946A C0A36E 7E9CD8 957FB8 6A9589 C8C093 727169 E82424 98BB6C E6C384 7FB4CA 938AA9 7AA89F DCD7BA"),
        Create("SumiAsh", "Sumi Ash", true, "181616", "C5C9C5", "8BA4B0", "8EA4A2", "8992A7",
            "0D0C0C C4746E 8A9A7B C4B28A 8BA4B0 A292A3 8EA4A2 C8C093 A6A69C E46876 87A987 E6C384 7FB4CA 938AA9 7AA89F C5C9C5"),
        Create("SumiParchment", "Sumi Parchment", false, "F2ECBC", "545464", "4D699B", "597B75", "624C83",
            "1F1F28 C84053 6F894E 77713F 4D699B B35B79 597B75 545464 8A8980 D7474B 6E915F 836F4A 6693BF 624C83 5E857A 43436C"),
        Create("CoralNight", "Coral Night", true, "1C1E26", "D5D8DA", "E95678", "26BBD9", "EE64AC",
            "000000 E95678 29D398 FAB795 26BBD9 EE64AC 59E1E3 E5E5E5 666666 EC6A88 3FDAA4 FBC3A7 3FC4DE F075B5 6BE4E6 FFFFFF",
            gradientEnd: "B877DB"),
        Create("CoralDay", "Coral Day", false, "FDF0ED", "06060C", "E95678", "26BBD9", "EE64AC",
            "000000 E95678 29D398 FAB795 26BBD9 EE64AC 59E1E3 555555 666666 EC6A88 3FDAA4 FBC3A7 3FC4DE F075B5 6BE4E6 A5A5A5",
            gradientEnd: "B877DB"),
        Create("ElectricMint", "Electric Mint", true, "23262E", "D5CED9", "00E8C6", "7CB7FF", "FF00AA",
            "000000 EE5D43 96E072 FFE66D 7CB7FF FF00AA 00E8C6 E5E5E5 666666 EE5D43 96E072 FFE66D 7CB7FF FF00AA 00E8C6 FFFFFF"),
        Create("SeafoamNight", "Seafoam Night", true, "1B1E28", "A6ACCD", "5DE4C7", "ADD7FF", "F087BD",
            "1B1E28 D0679D 5DE4C7 FFFAC2 89DDFF F087BD 89DDFF FFFFFF A6ACCD D0679D 5DE4C7 FFFAC2 ADD7FF F087BD ADD7FF FFFFFF"),
        Create("SeafoamSlate", "Seafoam Slate", true, "252B37", "A6ACCD", "5DE4C7", "ADD7FF", "F087BD",
            "252B37 D0679D 5DE4C7 FFFAC2 89DDFF F087BD 89DDFF FFFFFF A6ACCD D0679D 5DE4C7 FFFAC2 ADD7FF F087BD ADD7FF FFFFFF"),
        Create("PeachNoir", "Peach Noir", true, "101010", "FFFFFF", "FFC799", "99FFE4", "FF8080", DefaultDarkAnsi,
            gradientEnd: "FF8080", overrides: new() { ["SelectionForeground"] = "#FFC799" }),
        Create("PlainGraphite", "Plain Graphite", true, "1F1F1F", "888888", "79B8FF", "FFAB70", "B392F0",
            "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 5C5C5C F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF",
            gradientEnd: "B392F0"),
        Create("PlainPaper", "Plain Paper", false, "FFFFFF", "212121", "6871FF", "4DBF99", "9966CC",
            "333333 D32F2F 77CC00 F29718 E0E0E0 9966CC 4DBF99 C7C7C7 A1A1A1 D6656A A3D900 E7C547 6871FF A37ACC 57D9AD 7E7E7E",
            gradientEnd: "9966CC"),
        Create("UmberGraphite", "Umber Graphite", true, "242424", "CCCCCC", "CC8242", "7A9EC2", "9E7BB0", DefaultDarkAnsi,
            gradientEnd: "FFC66D"),
        // Sutty's own palettes, designed for this catalog.
        Create("MidnightOrchid", "Midnight Orchid", true, "15121C", "DCD6EA", "B58CFF", "FF8FC7", "8FA8FF",
            "221D2C FF6B8B 7EDCA2 F2C879 8FA8FF C99BFF 72D6E3 DCD6EA 6F6685 FF8FA6 9BEBB9 FFDB9A ABBEFF DBB8FF 97E6F0 FFFFFF"),
        Create("EmberCoal", "Ember Coal", true, "17120F", "E6D9CC", "FF8A4C", "FFC25C", "E58FB0",
            "241C17 F0605A 9CCB6B F2B84B 6FA8DC C78BD1 5FBFB0 E6D9CC 7A6A5D FF7E73 B4DD85 FFD070 8EBFEA DBA5E3 7FD6C8 FFF6EC"),
        Create("PineShadow", "Pine Shadow", true, "101915", "CFE0D3", "5FD39A", "8FD8C8", "9DB7F0",
            "18241E E86B6B 6FCF8E E0C36A 6CA8E8 B58AD6 5CCFC0 CFE0D3 5F7468 F58A8A 8FE3A8 F0D78A 8DBEF5 CBA6E6 82E3D5 F4FBF6"),
        Create("FrozenLake", "Frozen Lake", true, "0E141B", "C9D6E5", "6FB7FF", "7FE0E6", "A9A2FF",
            "17202B F26D78 78D19B EAC46E 6FB7FF B79BF2 63D3DE C9D6E5 5A6B7E FF8B95 96E2B3 F5D68E 93C9FF CDB6FA 8BE5EE F5F9FD"),
        Create("BerryWine", "Berry Wine", true, "1A1017", "EBD9E4", "E777C8", "FF9E8A", "B49CFF",
            "271823 F2667A 7FD4A0 EFC06E 7FA6F5 E079C9 6FD0DC EBD9E4 7C6474 FF8798 9DE6B8 FBD48E A0BEFF EE9BDB 93E2EC FFF5FB",
            overrides: new() { ["SelectionForeground"] = "#E777C8" }),
        Create("CopperPatina", "Copper Patina", true, "121817", "D6E0DC", "4FC9B5", "E0A068", "8FB4E8",
            "1B2422 E5716A 7FCB8C E0A068 6FA9D8 B690D0 4FC9B5 D6E0DC 61736F F48E87 9DDFA8 F0BB86 8FC1EA CCA9E2 77DDCB F6FBF9",
            gradientEnd: "8FD98A"),
        Create("PitchBlack", "Pitch Black", true, "000000", "D0D0D0", "7AB8FF", "9AE6C0", "C7A6FF",
            "1A1A1A FF6B6B 6BDB8F F0CF6B 7AB8FF C7A6FF 6BD6E0 D0D0D0 6E6E6E FF8F8F 8FEBAA FFE08F 9CCBFF D9C0FF 8FE6EE FFFFFF"),
        Create("LavenderFog", "Lavender Fog", true, "2A2B3A", "D9DAEA", "A9A5FF", "86D6E8", "E3A3E0",
            "363748 F08A9A 9FD9A8 EBCB8E 8FB2F5 C3A2F2 86D6E8 D9DAEA 77798F FFA3B0 B5E8BD F5DCA8 A9C5FF D5BBFA A3E4F2 FFFFFF"),
        Create("GoldenHour", "Golden Hour", true, "1C1810", "EADFC8", "F2B33D", "F28B5B", "D9A0C8",
            "29231A E8625A A6C96A F2B33D 78A9D6 C990C8 6EC2AE EADFC8 807560 F78379 BEDD88 FFCB66 97C1E8 DDAADB 8FD8C6 FFF8E8",
            overrides: new() { ["SelectionForeground"] = "#F2B33D" }),
        Create("OpenSea", "Open Sea", true, "071A2B", "C5DCEE", "3FB8F0", "4FE0C8", "8FA0FF",
            "0F2740 F2707A 5FD6A0 EBCB70 3FB8F0 A894F5 4FE0C8 C5DCEE 4F6F8A FF8F97 82E6B8 F7DB90 72CDF7 C0B0FA 7CEBD8 F2F9FF"),
        Create("MatchaNight", "Matcha Night", true, "181C14", "DCE3CC", "A8CF5A", "6FCFA0", "C9A8E0",
            "222819 E5736B A8CF5A E3C567 7FAEDB BF94D4 6FCFA0 DCE3CC 6B7560 F59088 C0E27A F2D888 9CC4EB D3AEE4 8FE0B8 FAFDF2"),
        Create("GraphiteMono", "Graphite Mono", true, "161616", "C8C8C8", "E0E0E0", "A0A0A0", "B8B8B8",
            "242424 E06C6C 7CC48A D8BE6C 7CA6D8 B08CCB 6CC4C4 C8C8C8 6A6A6A F08A8A 98D8A4 E8D088 9ABDE8 C8A8DE 8CD8D8 FFFFFF"),
        Create("CyberLime", "Cyber Lime", true, "0D1110", "D5E5DA", "B6F03C", "3CE6C0", "7FB0FF",
            "151B19 FF5F7A B6F03C F5D547 4FA8FF D27CFF 3CE6C0 D5E5DA 56665E FF8597 CBF76E FAE278 7CC0FF E0A2FF 70F0D4 FFFFFF"),
        Create("NorthernGlow", "Northern Glow", true, "0F1420", "D3DAEA", "5EE6B0", "6FB0FF", "C58CFF",
            "18202F F2708A 5EE6B0 F0D070 6FB0FF C58CFF 5ED6E6 D3DAEA 5A667F FF8FA3 86F0C6 F8E090 93C6FF D6AAFF 86E3F0 FFFFFF",
            gradientEnd: "5ED6E6"),
        Create("SakuraNight", "Sakura Night", true, "1B1418", "F0DDE4", "F5A3C0", "C9A5F5", "9FC0F5",
            "281E24 F0708A 8FD6A8 F0CB80 8FB4F5 C9A5F5 7FD3D8 F0DDE4 80687A FF90A5 A9E6BE FADB9E ABC8FF DBBEFA 9DE3E8 FFF7FA"),
        Create("DeepTeal", "Deep Teal", true, "0B1F22", "CBE3E3", "4DD6C8", "8FE38F", "8FB8F5",
            "12292D EF7376 8FE38F E8CB72 62B4EB B49AE8 4DD6C8 CBE3E3 4F7378 FF9093 A9EDA9 F5DB92 86C8F5 C8B4F2 78E6DA F2FBFB"),
        Create("DarkCocoa", "Dark Cocoa", true, "211A17", "E3D5C8", "D9A066", "A8C686", "C9A0C0",
            "2E2521 D9695F A8C686 E0B870 7FA4C9 BD8FB8 78BDAE E3D5C8 7D6E64 EC867C BFD9A0 EFCB8C 9BBBDB D0A8CC 95D1C3 FBF4EC"),
        Create("Ultraviolet", "Ultraviolet", true, "120F24", "DAD6F5", "8C7CFF", "5CC8FF", "E08CFF",
            "1C1833 FF6B8E 6FE0A8 F2D06B 6F9CFF B58CFF 5CC8FF DAD6F5 625C8A FF8FA8 93EDC0 FAE08F 93B5FF CBAEFF 86D8FF FFFFFF"),
        Create("MorningMist", "Morning Mist", false, "F4F7F9", "34424F", "2F7FBF", "1F8F86", "7A5CC0",
            "2B3640 C23B45 2E8552 946A12 2F6FB5 8650B0 1C8088 9AA7B2 5F6E7B D9434E 34965C A87A16 3A82D0 9A62C6 2293A0 C9D3DB"),
        Create("Linen", "Linen", false, "F7F1E5", "4A4238", "9C5A1C", "2E7D6B", "8A5A9E",
            "3D362E B8433A 4F7F36 97690F 3C6E9E 8A5A9E 2E7D6B A89E8E 6E6455 CF4F45 5C913F AB7A14 4780B5 9D6CB2 368F7B D6CCBA",
            gradientEnd: "B5762A"),
        Create("MintCream", "Mint Cream", false, "F1F8F3", "2F4638", "1F8A5B", "1C7F8F", "6A62B8",
            "25382D BF4048 1F8A5B 8C6D14 2D72B0 8553AE 1C7F8F 98AC9F 5A7163 D84C55 26A06A A27F18 3684CB 9966C4 2193A5 C8D8CD"),
        Create("PeachBlossom", "Peach Blossom", false, "FDF3EE", "4D3A36", "B8478A", "C7622B", "7D5FBF",
            "3F302C C03A45 3F8250 9A6812 3A6FB0 B8478A 22818A AD9A94 735F5A D9454F 4A9460 B07818 4682C8 CC5A9E 2895A0 DBCBC5"),
        Create("SkyPaper", "Sky Paper", false, "FFFFFF", "2A3440", "1F6FEB", "0E8FB0", "7C4DDB",
            "1F2933 C7303D 1E8449 8F6A0A 1F6FEB 8A46C8 0E8298 9BA6B2 5B6875 E03E4B 239A55 A67C0D 3B84F5 A05ADC 1196AE CDD5DD"),
        Create("LavenderMilk", "Lavender Milk", false, "F6F3FB", "3D3654", "7447D1", "3F6FD8", "B04AA8",
            "322C45 C2384F 2F8558 936B14 3F6FD8 7447D1 1F8296 A29CB8 665F80 DA4560 379A66 A87C18 4D82EE 8A5CE6 2496AC D2CDE3"),
        Create("DesertSage", "Desert Sage", false, "F0EBDD", "444032", "5B7B2A", "2E7F74", "8B5E99",
            "37342A B5453C 5B7B2A 946C10 3D6F9C 8B5E99 2E7F74 A39E8B 6A6553 CC5248 6A8E32 A97D14 4981B3 9F70AD 369284 D1CCB8"),
        Create("LemonChiffon", "Lemon Chiffon", false, "FBF7DC", "45412A", "8A6A00", "5F7A1A", "8A5A8F",
            "38351F B8442F 5F7A1A 8A6A00 35709C 8A5A8F 2B7F70 A8A37C 6B6746 CF5038 6D8C1E A07B00 4183B3 9E6CA3 329282 D6D1A8"),
        Create("SlateDay", "Slate Day", false, "E9EDF1", "2F3A46", "3559A8", "1F7F88", "7350B5",
            "26303A B93845 2C7F4E 8C6610 3559A8 7B4CAE 1F7F88 93A0AD 56636F D14451 33915A A07614 426BC2 8E5EC4 2493A0 C3CCD5"),
        Create("SeaGlass", "Sea Glass", false, "EFF7F6", "2C4345", "0F8A8A", "2A78C2", "6C5CC4",
            "233638 BE3C48 2B8A55 8C6C12 2A78C2 8452B0 0F8A8A 96ADAD 577072 D74955 319C61 A17D16 348AD8 9864C6 12A0A0 C6D9D8"),
        Create("OrchidDay", "Orchid Day", false, "FAF5FA", "43324A", "A23DB0", "6A4FD6", "C0427F",
            "372A3D C23650 34855A 946A14 4470CC A23DB0 20828F A898AE 6C5A73 DA4462 3D9968 A97B18 5283E2 B852C6 2596A5 D8CCDC"),
        Create("CocoaCream", "Cocoa Cream", false, "F3ECE6", "3F322B", "7A4A2A", "9A5E1A", "7F5A8C",
            "33281F B3423A 4E7D3A 936712 3E6C99 7F5A8C 2D7C72 A5978B 6B5C50 CA4F46 5B8F44 A87816 4A7EB0 936CA0 358E83 D4C8BC"),
    ]);

    public static ThemeDefinition FindApplication(string? name) =>
        FindRenamed(name)
        ?? Presets.FirstOrDefault(preset => string.Equals(preset.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? Presets[0];

    /// <summary>Moves a renamed theme to its current name. Any other value is returned unchanged.</summary>
    public static string MigrateApplicationName(string name) => FindRenamed(name)?.Name ?? name;

    public static ThemeDefinition ResolveTerminal(string? id, string? applicationTheme) =>
        FindTerminal(id) ?? FindApplication(applicationTheme);

    public static string NormalizeTerminalId(string? id) =>
        FindTerminal(id)?.Id ?? FollowApplication;

    private static ThemeDefinition? FindTerminal(string? id) =>
        FindRenamed(id)
        ?? Presets.FirstOrDefault(preset => string.Equals(preset.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static ThemeDefinition? FindRenamed(string? saved) =>
        saved is not null && RenamedThemes.TryGetValue(saved.Trim(), out var id)
            ? Presets.First(preset => preset.Id == id)
            : null;

    private static ThemeDefinition Create(
        string id, string name, bool isDark, string background, string foreground,
        string accent, string secondaryAccent, string violet, string ansi,
        string? gradientStart = null, string? gradientEnd = null, Dictionary<string, string>? overrides = null)
    {
        var colors = ansi.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(color => "#" + color).ToArray();
        if (colors.Length != 16 || colors.Any(color => !IsRgb(color[1..])))
            throw new ArgumentException($"Theme {name} must define 16 RGB ANSI colors.", nameof(ansi));
        gradientStart ??= accent;
        gradientEnd ??= secondaryAccent;
        if (new[] { background, foreground, accent, secondaryAccent, violet, gradientStart, gradientEnd }.Any(color => !IsRgb(color)))
            throw new ArgumentException($"Theme {name} must define RGB UI colors.", nameof(background));

        return new(id, name, isDark, "#" + background, "#" + foreground,
            "#" + accent, "#" + secondaryAccent, "#" + violet, "#" + gradientStart, "#" + gradientEnd,
            Array.AsReadOnly(colors), new ReadOnlyDictionary<string, string>(overrides ?? []));
    }

    private static bool IsRgb(string color) => color.Length == 6 && color.All(Uri.IsHexDigit);
}
