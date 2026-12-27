import Foundation

/// A palette shared by the window, the terminal and the settings file. The ids and names are the
/// ones Sutty for Windows saves, so a theme keeps its name on both.
struct ThemeDefinition: Identifiable {
    let id: String
    let name: String
    let isDark: Bool
    let background: RGB
    let foreground: RGB
    let accent: RGB
    let secondaryAccent: RGB
    let violet: RGB
    let gradientStart: RGB
    let gradientEnd: RGB
    let ansi: [RGB]
    let overrides: [Palette.Role: RGB]

    /// The name in the list of terminal palettes, where "Dark" alone would say little.
    var terminalName: String {
        switch id {
        case "DeepField": "Sutty Deep Field"
        case "DeepFieldLight": "Sutty Deep Field Light"
        default: name
        }
    }
}

enum ThemeCatalog {
    static let followApplication = "FollowApplication"

    /// Earlier names and ids of four themes. A saved value still finds its palette.
    private static let renamed = ["instagram": "PlumPink", "chatgpt": "MonoLight", "claude": "WarmIvory", "ubuntu": "Aubergine"]

    static func application(_ name: String?) -> ThemeDefinition {
        let wanted = clean(name)
        return byRenamed(wanted) ?? presets.first { $0.name.lowercased() == wanted } ?? presets[0]
    }

    /// The current name of a renamed theme. Any other value comes back unchanged.
    static func currentName(of name: String) -> String { byRenamed(clean(name))?.name ?? name }

    static func terminal(_ id: String?, application name: String?) -> ThemeDefinition { byID(id) ?? application(name) }
    static func normalizedTerminalID(_ id: String?) -> String { byID(id)?.id ?? followApplication }

    private static func byID(_ id: String?) -> ThemeDefinition? {
        byRenamed(clean(id)) ?? presets.first { $0.id.lowercased() == clean(id) }
    }

    private static func byRenamed(_ saved: String) -> ThemeDefinition? {
        renamed[saved].flatMap { id in presets.first { $0.id == id } }
    }

    private static func clean(_ text: String?) -> String {
        (text ?? "").trimmingCharacters(in: .whitespaces).lowercased()
    }

    private static func make(
        _ id: String, _ name: String, _ isDark: Bool, _ background: UInt32, _ foreground: UInt32, _ accent: UInt32,
        _ secondary: UInt32, _ violet: UInt32, _ ansi: String, start: UInt32? = nil, end: UInt32? = nil,
        overrides: [Palette.Role: UInt32] = [:]
    ) -> ThemeDefinition {
        ThemeDefinition(
            id: id, name: name, isDark: isDark, background: RGB(background), foreground: RGB(foreground),
            accent: RGB(accent), secondaryAccent: RGB(secondary), violet: RGB(violet),
            gradientStart: RGB(start ?? accent), gradientEnd: RGB(end ?? secondary),
            ansi: ansi.split(separator: " ").map { RGB(UInt32($0, radix: 16)!) }, overrides: overrides.mapValues(RGB.init))
    }

    static let presets: [ThemeDefinition] = [
        make("DeepField", "Dark", true, 0x0A0D10, 0x9FB0C0, 0x2BC7B5, 0x5BDCCB, 0x78A9EE,
             "111827 FF6B7A 66D9A6 F6C76A 72A7FF C792EA 6EE7D8 D7E2F0 637083 FF8793 83E6BB FFDC8A 93BDFF DDB3F4 99F6E4 FFFFFF", start: 0x2E7CD6, end: 0x14A79C,
             overrides: [.appBg: 0x0B0E11, .railBg: 0x0E1216, .sidePanelBg: 0x10141A, .cardBg: 0x12171D, .cardBgHover: 0x161C22, .activeTabBg: 0x151B22, .inputBg: 0x0C1015, .pillBg: 0x12171D, .textPrimary: 0xE8EDF2, .selectionForeground: 0x5BDCCB]),
        make("DeepFieldLight", "Light", false, 0xFFFFFF, 0x48545F, 0x0FA396, 0x0B7C72, 0x2570C8,
             "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5", start: 0x2570C8,
             overrides: [.appBg: 0xEDF0F3, .railBg: 0xE4E9EE, .sidePanelBg: 0xF7F9FA, .cardBg: 0xFFFFFF, .cardBgHover: 0xE4E9EE, .activeTabBg: 0xFFFFFF, .pillBg: 0xEDF0F3, .textPrimary: 0x1C2530]),
        make("PlumPink", "Plum Pink", true, 0x191122, 0xF8EFFB, 0xAE72FF, 0xFF509D, 0xE695FF,
             "251930 FF7189 66DFAD FFC86A 91A6FF F77BDC 67D9F0 EADDF2 95849F FF97A8 93F1CA FFDB96 B3C0FF FFA1E2 98EFFA FFFFFF"),
        make("MonoLight", "Mono Light", false, 0xFFFFFF, 0x212121, 0x171717, 0x555555, 0x454545,
             "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5",
             overrides: [.selectionForeground: 0x171717]),
        make("WarmIvory", "Warm Ivory", false, 0xFAF7F0, 0x352F29, 0xB54F2B, 0x914120, 0x945338,
             "302B26 B63830 367044 865811 315E99 884A78 176B70 635B52 766C61 C33D27 447634 94521E 4165A5 994A73 147077 81776C"),
        make("VSCodeDarkPlus", "VS Code Dark+", true, 0x1E1E1E, 0xD4D4D4, 0x569CD6, 0x4EC9B0, 0xC586C0,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF"),
        make("VSCodeLightPlus", "VS Code Light+", false, 0xFFFFFF, 0x000000, 0x0451A5, 0x008577, 0xAF00DB,
             "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5"),
        make("VSCodeDarkModern", "VS Code Dark Modern", true, 0x1F1F1F, 0xCCCCCC, 0x4DAAFC, 0x4EC9B0, 0xC586C0,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF"),
        make("VSCodeLightModern", "VS Code Light Modern", false, 0xFFFFFF, 0x3B3B3B, 0x005FB8, 0x008577, 0x8250DF,
             "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5"),
        make("VSCodeQuietLight", "VS Code Quiet Light", false, 0xF5F5F5, 0x333333, 0x705697, 0x448C27, 0x7A3E9D,
             "000000 CD3131 008000 795E26 0451A5 BC05BC 0598BC 555555 666666 CD3131 008000 795E26 0451A5 BC05BC 0598BC A5A5A5", end: 0x4B69C6),
        make("VSCodeAbyss", "VS Code Abyss", true, 0x000C18, 0x6688CC, 0x80BAFF, 0x99FFFF, 0xD778FF,
             "111111 FF9DA4 D1F1A9 FFEEAD BBDAFF EBBBFF 99FFFF CCCCCC 333333 FF7882 B8F171 FFE580 80BAFF D778FF 78FFFF FFFFFF"),
        make("VSCodeKimbieDark", "VS Code Kimbie Dark", true, 0x221A0F, 0xD3AF86, 0xF79A32, 0x8AB1B0, 0x98676A,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF", end: 0xF06431,
             overrides: [.selectionForeground: 0xF79A32]),
        make("VSCodeRed", "VS Code Red", true, 0x390000, 0xF8F8F8, 0xFF6262, 0x9DF39F, 0xFEC758,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF", end: 0xFEC758),
        make("VSCodeTomorrowNightBlue", "VS Code Tomorrow Night Blue", true, 0x002451, 0xFFFFFF, 0xBBDAFF, 0x99FFFF, 0xEBBBFF,
             "111111 FF9DA4 D1F1A9 FFEEAD BBDAFF EBBBFF 99FFFF CCCCCC 333333 FF7882 B8F171 FFE580 80BAFF D778FF 78FFFF FFFFFF"),
        make("Dracula", "Dracula", true, 0x282A36, 0xF8F8F2, 0xBD93F9, 0x8BE9FD, 0xFF79C6,
             "21222C FF5555 50FA7B F1FA8C BD93F9 FF79C6 8BE9FD F8F8F2 6272A4 FF6E6E 69FF94 FFFFA5 D6ACFF FF92DF A4FFFF FFFFFF"),
        make("Monokai", "Monokai", true, 0x272822, 0xF8F8F2, 0xF92672, 0xAE81FF, 0x66D9EF,
             "333333 C4265E 86B42B B3B42B 6A7EC8 8C6BC8 56ADBC E3E3DD 666666 F92672 A6E22E E2E22E 819AFF AE81FF 66D9EF F8F8F2"),
        make("MonokaiDimmed", "Monokai Dimmed", true, 0x1E1E1E, 0xC5C8C6, 0xCE6700, 0x9872A2, 0x6089B4,
             "1E1E1E C7444A 98A64A D0B344 6089B4 9872A2 5C9A9A C5C8C6 666666 D8797C B3BE68 E5CE78 81A2BE B294BB 8ABEB7 F8F8F2"),
        make("AtomOneDark", "Atom One Dark", true, 0x282C34, 0xABB2BF, 0x61AFEF, 0x56B6C2, 0xC678DD,
             "1E2127 E06C75 98C379 E5C07B 61AFEF C678DD 56B6C2 ABB2BF 5C6370 E06C75 98C379 E5C07B 61AFEF C678DD 56B6C2 FFFFFF"),
        make("AtomOneLight", "Atom One Light", false, 0xFAFAFA, 0x383A42, 0x4078F2, 0x0184BC, 0xA626A4,
             "383A42 E45649 50A14F C18401 4078F2 A626A4 0184BC A0A1A7 696C77 E45649 50A14F C18401 4078F2 A626A4 0184BC F0F0F0"),
        make("OneDarkPro", "One Dark Pro", true, 0x282C34, 0xABB2BF, 0x61AFEF, 0x56B6C2, 0xC678DD,
             "3F4451 E05561 8CC265 D18F52 4AA5F0 C162DE 42B3C2 D7DAE0 4F5666 FF616E A5E075 F0A45D 4DC4FF DE73FF 4CD1E0 E6E6E6"),
        make("OneDarkProDarker", "One Dark Pro Darker", true, 0x23272E, 0xABB2BF, 0x61AFEF, 0x56B6C2, 0xC678DD,
             "3F4451 E05561 8CC265 D18F52 4AA5F0 C162DE 42B3C2 D7DAE0 4F5666 FF616E A5E075 F0A45D 4DC4FF DE73FF 4CD1E0 E6E6E6"),
        make("GitHubDark", "GitHub Dark", true, 0x0D1117, 0xC9D1D9, 0x58A6FF, 0x3FB950, 0xBC8CFF,
             "484F58 FF7B72 3FB950 D29922 58A6FF BC8CFF 39C5CF B1BAC4 6E7681 FFA198 56D364 E3B341 79C0FF D2A8FF 56D4DD F0F6FC", end: 0xBC8CFF),
        make("GitHubLight", "GitHub Light", false, 0xFFFFFF, 0x24292F, 0x0969DA, 0x1A7F37, 0x8250DF,
             "24292F CF222E 116329 4D2D00 0969DA 8250DF 1B7C83 6E7781 57606A A40E26 1A7F37 633C01 218BFF A475F9 3192AA 8C959F", end: 0x8250DF),
        make("GitHubDarkDimmed", "GitHub Dark Dimmed", true, 0x22272E, 0xADBAC7, 0x539BF5, 0x57AB5A, 0xB083F0,
             "545D68 F47067 57AB5A C69026 539BF5 B083F0 39C5CF 909DAB 636E7B FF938A 6BC46D DAAB44 6CB6FF DCBDFB 56D4DD CDD9E5", end: 0xB083F0),
        make("SolarizedDark", "Solarized Dark", true, 0x002B36, 0x93A1A1, 0x268BD2, 0x2AA198, 0x6C71C4,
             "073642 DC322F 859900 B58900 268BD2 D33682 2AA198 EEE8D5 002B36 CB4B16 586E75 657B83 839496 6C71C4 93A1A1 FDF6E3"),
        make("SolarizedLight", "Solarized Light", false, 0xFDF6E3, 0x657B83, 0x268BD2, 0x2AA198, 0x6C71C4,
             "073642 DC322F 859900 B58900 268BD2 D33682 2AA198 EEE8D5 002B36 CB4B16 586E75 657B83 839496 6C71C4 93A1A1 FDF6E3"),
        make("Nord", "Nord", true, 0x2E3440, 0xD8DEE9, 0x88C0D0, 0x8FBCBB, 0xB48EAD,
             "3B4252 BF616A A3BE8C EBCB8B 81A1C1 B48EAD 88C0D0 E5E9F0 4C566A BF616A A3BE8C EBCB8B 81A1C1 B48EAD 8FBCBB ECEFF4"),
        make("TokyoNight", "Tokyo Night", true, 0x1A1B26, 0xA9B1D6, 0x7AA2F7, 0x7DCFFF, 0xBB9AF7,
             "15161E F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF A9B1D6 414868 F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF C0CAF5"),
        make("TokyoNightStorm", "Tokyo Night Storm", true, 0x24283B, 0xA9B1D6, 0x7AA2F7, 0x73DACA, 0xBB9AF7,
             "15161E F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF A9B1D6 414868 F7768E 9ECE6A E0AF68 7AA2F7 BB9AF7 7DCFFF C0CAF5"),
        make("TokyoNightLight", "Tokyo Night Light", false, 0xD5D6DB, 0x343B58, 0x34548A, 0x0F4B6E, 0x5A4A78,
             "0F0F14 8C4351 485E30 8F5E15 34548A 5A4A78 0F4B6E 9699A3 9699A3 8C4351 485E30 8F5E15 34548A 5A4A78 0F4B6E D5D6DB"),
        make("CatppuccinMocha", "Catppuccin Mocha", true, 0x1E1E2E, 0xCDD6F4, 0xCBA6F7, 0x89DCEB, 0xF5C2E7,
             "45475A F38BA8 A6E3A1 F9E2AF 89B4FA F5C2E7 94E2D5 BAC2DE 585B70 F38BA8 A6E3A1 F9E2AF 89B4FA F5C2E7 94E2D5 A6ADC8"),
        make("CatppuccinMacchiato", "Catppuccin Macchiato", true, 0x24273A, 0xCAD3F5, 0xC6A0F6, 0x91D7E3, 0xF5BDE6,
             "494D64 ED8796 A6DA95 EED49F 8AADF4 F5BDE6 8BD5CA B8C0E0 5B6078 ED8796 A6DA95 EED49F 8AADF4 F5BDE6 8BD5CA A5ADCB"),
        make("CatppuccinFrappe", "Catppuccin Frappé", true, 0x303446, 0xC6D0F5, 0xCA9EE6, 0x99D1DB, 0xF4B8E4,
             "51576D E78284 A6D189 E5C890 8CAAEE F4B8E4 81C8BE B5BFE2 626880 E78284 A6D189 E5C890 8CAAEE F4B8E4 81C8BE A5ADCE"),
        make("CatppuccinLatte", "Catppuccin Latte", false, 0xEFF1F5, 0x4C4F69, 0x8839EF, 0x179299, 0xEA76CB,
             "5C5F77 D20F39 40A02B DF8E1D 1E66F5 EA76CB 179299 ACB0BE 6C6F85 D20F39 40A02B DF8E1D 1E66F5 EA76CB 179299 BCC0CC"),
        make("GruvboxDark", "Gruvbox Dark", true, 0x282828, 0xEBDBB2, 0xFABD2F, 0x8EC07C, 0xD3869B,
             "282828 CC241D 98971A D79921 458588 B16286 689D6A A89984 928374 FB4934 B8BB26 FABD2F 83A598 D3869B 8EC07C EBDBB2"),
        make("GruvboxLight", "Gruvbox Light", false, 0xFBF1C7, 0x3C3836, 0xAF3A03, 0x427B58, 0x8F3F71,
             "FBF1C7 CC241D 98971A D79921 458588 B16286 689D6A 7C6F64 928374 9D0006 79740E B57614 076678 8F3F71 427B58 3C3836", end: 0x8F3F71),
        make("NightOwl", "Night Owl", true, 0x011627, 0xD6DEEB, 0x82AAFF, 0x7FDBCA, 0xC792EA,
             "011627 EF5350 22DA6E ADDB67 82AAFF C792EA 21C7A8 FFFFFF 575656 EF5350 22DA6E FAD430 82AAFF C792EA 7FDBCA FFFFFF"),
        make("LightOwl", "Light Owl", false, 0xFBFBFB, 0x403F53, 0x4876D6, 0x08916A, 0x994CC3,
             "403F53 DE3D3B 08916A E0AF02 4876D6 994CC3 0C969B 90A7B2 989FB1 DE3D3B 08916A E0AF02 4876D6 994CC3 0C969B D6DEEB"),
        make("Material", "Material", true, 0x263238, 0xEEFFFF, 0x82AAFF, 0x80CBC4, 0xC792EA,
             "263238 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF EEFFFF 546E7A F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        make("MaterialPalenight", "Material Palenight", true, 0x292D3E, 0xA6ACCD, 0xC792EA, 0x89DDFF, 0xF07178,
             "292D3E F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF A6ACCD 676E95 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        make("MaterialDarker", "Material Darker", true, 0x212121, 0xEEFFFF, 0x82AAFF, 0x80CBC4, 0xC792EA,
             "000000 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF EEFFFF 546E7A F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        make("MaterialOcean", "Material Ocean", true, 0x0F111A, 0xBABED8, 0x82AAFF, 0x80CBC4, 0xC792EA,
             "000000 F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF EEFFFF 546E7A F07178 C3E88D FFCB6B 82AAFF C792EA 89DDFF FFFFFF"),
        make("MaterialLighter", "Material Lighter", false, 0xFAFAFA, 0x546E7A, 0x6182B8, 0x39ADB5, 0x9C3EDA,
             "000000 E53935 91B859 E2931D 6182B8 9C3EDA 39ADB5 90A4AE 546E7A E53935 91B859 E2931D 6182B8 945EB8 39ADB5 FFFFFF"),
        make("AyuDark", "Ayu Dark", true, 0x0B0E14, 0xBFBDB6, 0xE6B450, 0x39BAE6, 0xD2A6FF,
             "01060E F07178 AAD94C FFB454 59C2FF D2A6FF 95E6CB BFBDB6 565B66 F07178 AAD94C FFB454 59C2FF D2A6FF 95E6CB F3F4F5", end: 0xF07178,
             overrides: [.selectionForeground: 0xE6B450]),
        make("AyuLight", "Ayu Light", false, 0xF8F9FA, 0x5C6166, 0xBF7F00, 0x399EE6, 0xA37ACC,
             "5C6166 F07171 86B300 F2AE49 399EE6 A37ACC 4CBF99 ABB0B6 8A9199 F07171 86B300 F2AE49 399EE6 A37ACC 4CBF99 F8F9FA", end: 0xF07171,
             overrides: [.selectionForeground: 0xBF7F00]),
        make("AyuMirage", "Ayu Mirage", true, 0x1F2430, 0xCCCAC2, 0xFFCC66, 0x73D0FF, 0xD4BFFF,
             "191E2A F28779 D5FF80 FFD173 73D0FF D4BFFF 95E6CB CCCAC2 707A8C F28779 D5FF80 FFD173 73D0FF D4BFFF 95E6CB F3F4F5", end: 0xF28779,
             overrides: [.selectionForeground: 0xFFCC66]),
        make("Cobalt2", "Cobalt2", true, 0x193549, 0xFFFFFF, 0xFFC600, 0x00BBFF, 0xFF9D00,
             "000000 FF0000 3AD900 FFC600 0088FF FF628C 80FCFF FFFFFF 555555 FF628C A5FF90 FFFF00 9EFFFF FF9D00 80FCFF FFFFFF", end: 0xFF9D00),
        make("SynthWave84", "SynthWave '84", true, 0x262335, 0xF0EFF1, 0xFF7EDB, 0x36F9F6, 0xB893CE,
             "241B2F FE4450 72F1B8 F97E72 03EDF9 FF7EDB 36F9F6 F0EFF1 614D85 FE4450 72F1B8 FFEA00 03EDF9 FF7EDB 36F9F6 FFFFFF", end: 0xF97E72,
             overrides: [.selectionForeground: 0xFF7EDB]),
        make("Aubergine", "Aubergine", true, 0x300A24, 0xEEEEEC, 0xE95420, 0xAD7FA8, 0x729FCF,
             "2E3436 CC0000 4E9A06 C4A000 3465A4 75507B 06989A D3D7CF 555753 EF2929 8AE234 FCE94F 729FCF AD7FA8 34E2E2 EEEEEC"),
        make("RosePine", "Rosé Pine", true, 0x191724, 0xE0DEF4, 0xEBBCBA, 0x9CCFD8, 0xC4A7E7,
             "26233A EB6F92 31748F F6C177 9CCFD8 C4A7E7 EBBCBA E0DEF4 908CAA EB6F92 31748F F6C177 9CCFD8 C4A7E7 EBBCBA E0DEF4", end: 0xC4A7E7),
        make("RosePineMoon", "Rosé Pine Moon", true, 0x232136, 0xE0DEF4, 0xEA9A97, 0x9CCFD8, 0xC4A7E7,
             "393552 EB6F92 3E8FB0 F6C177 9CCFD8 C4A7E7 EA9A97 E0DEF4 908CAA EB6F92 3E8FB0 F6C177 9CCFD8 C4A7E7 EA9A97 E0DEF4", end: 0xC4A7E7),
        make("RosePineDawn", "Rosé Pine Dawn", false, 0xFAF4ED, 0x575279, 0xD7827E, 0x56949F, 0x907AA9,
             "F2E9E1 B4637A 286983 EA9D34 56949F 907AA9 D7827E 575279 797593 B4637A 286983 EA9D34 56949F 907AA9 D7827E 575279", end: 0x907AA9),
        make("EverforestDark", "Everforest Dark", true, 0x2D353B, 0xD3C6AA, 0xA7C080, 0x7FBBB3, 0xD699B6,
             "343F44 E67E80 A7C080 DBBC7F 7FBBB3 D699B6 83C092 D3C6AA 859289 E67E80 A7C080 DBBC7F 7FBBB3 D699B6 83C092 D3C6AA"),
        make("EverforestLight", "Everforest Light", false, 0xFDF6E3, 0x5C6A72, 0x8DA101, 0x35A77C, 0xDF69BA,
             "5C6A72 F85552 8DA101 DFA000 3A94C5 DF69BA 35A77C 939F91 5C6A72 F85552 8DA101 DFA000 3A94C5 DF69BA 35A77C F4F0D9"),
        make("KanagawaWave", "Kanagawa Wave", true, 0x1F1F28, 0xDCD7BA, 0x7E9CD8, 0x7AA89F, 0x957FB8,
             "16161D C34043 76946A C0A36E 7E9CD8 957FB8 6A9589 C8C093 727169 E82424 98BB6C E6C384 7FB4CA 938AA9 7AA89F DCD7BA"),
        make("KanagawaDragon", "Kanagawa Dragon", true, 0x181616, 0xC5C9C5, 0x8BA4B0, 0x8EA4A2, 0x8992A7,
             "0D0C0C C4746E 8A9A7B C4B28A 8BA4B0 A292A3 8EA4A2 C8C093 A6A69C E46876 87A987 E6C384 7FB4CA 938AA9 7AA89F C5C9C5"),
        make("KanagawaLotus", "Kanagawa Lotus", false, 0xF2ECBC, 0x545464, 0x4D699B, 0x597B75, 0x624C83,
             "1F1F28 C84053 6F894E 77713F 4D699B B35B79 597B75 545464 8A8980 D7474B 6E915F 836F4A 6693BF 624C83 5E857A 43436C"),
        make("Horizon", "Horizon", true, 0x1C1E26, 0xD5D8DA, 0xE95678, 0x26BBD9, 0xEE64AC,
             "000000 E95678 29D398 FAB795 26BBD9 EE64AC 59E1E3 E5E5E5 666666 EC6A88 3FDAA4 FBC3A7 3FC4DE F075B5 6BE4E6 FFFFFF", end: 0xB877DB),
        make("HorizonBright", "Horizon Bright", false, 0xFDF0ED, 0x06060C, 0xE95678, 0x26BBD9, 0xEE64AC,
             "000000 E95678 29D398 FAB795 26BBD9 EE64AC 59E1E3 555555 666666 EC6A88 3FDAA4 FBC3A7 3FC4DE F075B5 6BE4E6 A5A5A5", end: 0xB877DB),
        make("Andromeda", "Andromeda", true, 0x23262E, 0xD5CED9, 0x00E8C6, 0x7CB7FF, 0xFF00AA,
             "000000 EE5D43 96E072 FFE66D 7CB7FF FF00AA 00E8C6 E5E5E5 666666 EE5D43 96E072 FFE66D 7CB7FF FF00AA 00E8C6 FFFFFF"),
        make("Poimandres", "Poimandres", true, 0x1B1E28, 0xA6ACCD, 0x5DE4C7, 0xADD7FF, 0xF087BD,
             "1B1E28 D0679D 5DE4C7 FFFAC2 89DDFF F087BD 89DDFF FFFFFF A6ACCD D0679D 5DE4C7 FFFAC2 ADD7FF F087BD ADD7FF FFFFFF"),
        make("PoimandresStorm", "Poimandres Storm", true, 0x252B37, 0xA6ACCD, 0x5DE4C7, 0xADD7FF, 0xF087BD,
             "252B37 D0679D 5DE4C7 FFFAC2 89DDFF F087BD 89DDFF FFFFFF A6ACCD D0679D 5DE4C7 FFFAC2 ADD7FF F087BD ADD7FF FFFFFF"),
        make("Vesper", "Vesper", true, 0x101010, 0xFFFFFF, 0xFFC799, 0x99FFE4, 0xFF8080,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF", end: 0xFF8080,
             overrides: [.selectionForeground: 0xFFC799]),
        make("MinDark", "Min Dark", true, 0x1F1F1F, 0x888888, 0x79B8FF, 0xFFAB70, 0xB392F0,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 5C5C5C F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF", end: 0xB392F0),
        make("MinLight", "Min Light", false, 0xFFFFFF, 0x212121, 0x6871FF, 0x4DBF99, 0x9966CC,
             "333333 D32F2F 77CC00 F29718 E0E0E0 9966CC 4DBF99 C7C7C7 A1A1A1 D6656A A3D900 E7C547 6871FF A37ACC 57D9AD 7E7E7E", end: 0x9966CC),
        make("Darcula", "Darcula", true, 0x242424, 0xCCCCCC, 0xCC8242, 0x7A9EC2, 0x9E7BB0,
             "000000 CD3131 0DBC79 E5E510 2472C8 BC3FBC 11A8CD E5E5E5 666666 F14C4C 23D18B F5F543 3B8EEA D670D6 29B8DB FFFFFF", end: 0xFFC66D),
    ]
}
