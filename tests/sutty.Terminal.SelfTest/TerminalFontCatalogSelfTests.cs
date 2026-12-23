using sutty.UI.Helpers;

internal static class TerminalFontCatalogSelfTests
{
    public static void Run()
    {
        string[] installed =
        [
            "Arial", "Batang", "Cascadia Code", "Cascadia Code Light", "Cascadia Code SemiBold",
            "Cascadia Mono", "Comic Sans MS", "consolas", "Consolas Decorative", "Courier New",
            "D2Coding", "Fira Code Retina", "IBM Plex Mono Medm", "IBM Plex Mono SmBld", "Segoe UI",
        ];

        Expect(TerminalFontCatalog.GetChoices(installed, "Cascadia Mono"),
            ["Consolas", "Cascadia Mono", "Cascadia Code", "Fira Code", "D2Coding", "IBM Plex Mono"],
            "only installed coding fonts are offered, once per family");
        Expect(TerminalFontCatalog.GetChoices(installed, "CONSOLAS"),
            ["Consolas", "Cascadia Mono", "Cascadia Code", "Fira Code", "D2Coding", "IBM Plex Mono"],
            "a configured coding font is not duplicated when its casing differs");
        Expect(TerminalFontCatalog.GetChoices(["Arial", "Consolas", "Courier New"], " Courier New "),
            ["Courier New", "Consolas"],
            "an installed font outside the list stays selectable while it is configured");
        Expect(TerminalFontCatalog.GetChoices(["Cascadia Code", "Cascadia Code Light"], "Cascadia Code Light"),
            ["Cascadia Code Light", "Cascadia Code"],
            "a configured weight stays selectable");
        Expect(TerminalFontCatalog.GetChoices(["Arial", "Consolas"], "Removed Font"),
            ["Consolas"],
            "a configured font that is not installed is not offered");
        Expect(TerminalFontCatalog.GetChoices(["Arial"], "Cascadia Mono"), [],
            "no coding font is invented when none is installed");
        Expect(TerminalFontCatalog.GetChoices([], null), [], "empty input is accepted");
    }

    private static void Expect(string[] actual, string[] expected, string message)
    {
        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException($"{message}: [{string.Join(", ", actual)}]");
    }
}
