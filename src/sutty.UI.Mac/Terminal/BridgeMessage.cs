using sutty.Setting;
using System.Text.Json.Serialization;

namespace sutty.UI.Mac.Terminal;

/// <summary>One message of the terminal page's protocol, version 1. Unset members are omitted.</summary>
internal sealed record BridgeMessage
{
    public int Version { get; init; } = 1;
    public string Type { get; init; } = "";
    public long? Id { get; init; }
    public string? Data { get; init; }
    public string? Text { get; init; }
    public int? Columns { get; init; }
    public int? Rows { get; init; }
    public int? PixelWidth { get; init; }
    public int? PixelHeight { get; init; }
    public string? FontFamily { get; init; }
    public int? FontSize { get; init; }
    public string? CursorStyle { get; init; }
    public bool? CursorBlink { get; init; }
    public bool? ContrastCorrection { get; init; }
    public bool? BackspaceControlH { get; init; }
    public bool? HomeEndTilde { get; init; }
    public int? Scrollback { get; init; }
    public bool? ScreenReaderMode { get; init; }
    public string? Language { get; init; }
    public Dictionary<string, string>? Theme { get; init; }

    /// <summary>The saved terminal appearance, with macOS fonts as fallbacks.</summary>
    public static BridgeMessage Options(AppSettings settings) => new()
    {
        Type = "options",
        FontFamily = $"'{settings.TerminalFontFamily.Replace("'", "")}', Menlo, Monaco, 'Apple SD Gothic Neo', monospace",
        FontSize = settings.TerminalFontSize,
        CursorStyle = settings.TerminalCursorStyle,
        CursorBlink = settings.TerminalCursorBlink,
        ContrastCorrection = settings.TerminalContrastCorrection,
        BackspaceControlH = settings.TerminalBackspaceSendsControlH,
        HomeEndTilde = settings.TerminalHomeEndSendsTilde,
        Scrollback = settings.TerminalScrollbackLines,
        ScreenReaderMode = settings.TerminalScreenReaderMode,
        Language = settings.Language,
        Theme = ThemeColors(ThemeCatalog.ResolveTerminal(settings.TerminalTheme, settings.Theme)),
    };

    private static Dictionary<string, string> ThemeColors(ThemeDefinition theme)
    {
        string[] names = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white"];
        var colors = new Dictionary<string, string>
        {
            ["background"] = theme.Background,
            ["foreground"] = theme.Foreground,
            ["cursor"] = theme.Accent,
            ["cursorAccent"] = theme.Background,
            ["selectionBackground"] = ApplicationPalette.TerminalSelection(theme),
        };
        for (var index = 0; index < names.Length; index++)
        {
            colors[names[index]] = theme.AnsiColors[index];
            colors["bright" + char.ToUpperInvariant(names[index][0]) + names[index][1..]] = theme.AnsiColors[index + 8];
        }
        return colors;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BridgeMessage))]
[JsonSerializable(typeof(string))]
internal sealed partial class BridgeJsonContext : JsonSerializerContext;
