using sutty.Core.Terminal;
using System.Text;

/// <summary>
/// R16: text of a remote session that does not write UTF-8. Synthetic bytes only, taken from
/// the public code tables of EUC-KR, code page 949 and ISO-8859-1.
/// </summary>
internal static class TerminalEncodingSelfTests
{
    public static void Run()
    {
        Console.WriteLine("Verifying remote text encodings...");
        VerifyNames();
        VerifyDecoding();
        VerifyEncoding();
        VerifyWholeText();
        Console.WriteLine("Remote text encoding self-tests passed.");
    }

    private static void VerifyNames()
    {
        Check(TerminalTextEncoding.Names.SequenceEqual(["UTF-8", "EUC-KR", "CP949", "ISO-8859-1"]), "the four encodings, UTF-8 first");
        Check(TerminalTextEncoding.Normalize(" euc-kr ") == "EUC-KR", "a name is matched without case and spaces");
        Check(TerminalTextEncoding.Normalize("KOI8-R") == "UTF-8" && TerminalTextEncoding.Normalize(null) == "UTF-8",
            "an unknown name is the default");
        Check(new TerminalTextEncoding(null).IsUtf8 && !new TerminalTextEncoding("cp949").IsUtf8, "only UTF-8 passes bytes through");
    }

    private static void VerifyDecoding()
    {
        // "한글" inside a color sequence, as EUC-KR and code page 949 both write it.
        byte[] korean = [0x1B, 0x5B, 0x33, 0x31, 0x6D, 0xC7, 0xD1, 0xB1, 0xDB, 0x20, 0x6F, 0x6B, 0x1B, 0x5B, 0x30, 0x6D, 0x0D, 0x0A];
        const string expected = "\u001b[31m한글 ok\u001b[0m\r\n";
        foreach (var name in new[] { TerminalTextEncoding.EucKr, TerminalTextEncoding.Cp949 })
        {
            Check(Text(new TerminalTextEncoding(name).Decode(korean)) == expected, $"{name} text with control sequences decodes");
            // Wherever one chunk ends and the next begins, also in the middle of a character.
            for (var cut = 0; cut <= korean.Length; cut++)
            {
                var decoder = new TerminalTextEncoding(name);
                var text = Text(decoder.Decode(korean.AsSpan(0, cut))) + Text(decoder.Decode(korean.AsSpan(cut)));
                Check(text == expected, $"{name} text cut at byte {cut} decodes");
            }

            var bytewise = new TerminalTextEncoding(name);
            var builder = new StringBuilder();
            foreach (var value in korean) builder.Append(Text(bytewise.Decode([value])));
            Check(builder.ToString() == expected, $"{name} text decodes one byte at a time");
        }

        // The second byte of this character of code page 949 is the letter c.
        Check(Text(new TerminalTextEncoding(TerminalTextEncoding.Cp949).Decode([0x8C, 0x63, 0xB0, 0xA1])) == "똠가",
            "code page 949 reads the characters only Windows has");
        Check(Text(new TerminalTextEncoding(TerminalTextEncoding.Latin1).Decode([0x63, 0x61, 0x66, 0xE9, 0x1B, 0x5B, 0x6D])) == "caf\u00e9\u001b[m",
            "ISO-8859-1 decodes byte by byte");
        var utf8 = Encoding.UTF8.GetBytes("한글");
        Check(new TerminalTextEncoding(TerminalTextEncoding.Utf8).Decode(utf8).AsSpan().SequenceEqual(utf8), "UTF-8 bytes pass unchanged");

        // A byte that starts no character must not take an escape sequence or a line end with it.
        var strict = new TerminalTextEncoding(TerminalTextEncoding.EucKr);
        Check(Text(strict.Decode([0xB0, 0x1B, 0x5B, 0x6D, 0xB0, 0xA1, 0x0D, 0x0A])) == "\ufffd\u001b[m가\r\n",
            "a stray lead byte is marked and what follows it stays");

        // Half a character is kept for the next chunk, but never for another encoding or a new shell.
        Check(strict.Decode([0x61, 0xC7]).AsSpan().SequenceEqual("a"u8), "half a character waits for its other half");
        Check(Text(new TerminalTextEncoding(TerminalTextEncoding.Latin1).Decode([0xD1])) == "\u00d1",
            "another encoding starts without the half");
        strict.Reset();
        Check(Text(strict.Decode([0x61])) == "a", "a reset forgets the half");
    }

    private static void VerifyEncoding()
    {
        Check(Encoded(TerminalTextEncoding.EucKr, "한글\r").SequenceEqual((byte[])[0xC7, 0xD1, 0xB1, 0xDB, 0x0D]), "typed Korean is written as EUC-KR");
        Check(Encoded(TerminalTextEncoding.Cp949, "똠").SequenceEqual((byte[])[0x8C, 0x63]), "typed Korean is written as code page 949");
        Check(Encoded(TerminalTextEncoding.Latin1, "caf\u00e9").SequenceEqual((byte[])[0x63, 0x61, 0x66, 0xE9]), "typed text is written as ISO-8859-1");
        Check(Encoded(TerminalTextEncoding.Utf8, "한글").SequenceEqual(Encoding.UTF8.GetBytes("한글")), "UTF-8 input is unchanged");
        foreach (var name in TerminalTextEncoding.Names)
            Check(Encoded(name, "\u001b[A\u0003\r").SequenceEqual((byte[])[0x1B, 0x5B, 0x41, 0x03, 0x0D]), $"{name} leaves keys and control sequences alone");

        // A character without a place in the encoding is not sent as another one.
        Check(!new TerminalTextEncoding(TerminalTextEncoding.Latin1).TryEncode("rm 한", out _), "ISO-8859-1 refuses Korean");
        Check(!new TerminalTextEncoding(TerminalTextEncoding.Cp949).TryEncode("ok \U0001F600", out _), "code page 949 refuses an emoji");
        Check(!new TerminalTextEncoding(TerminalTextEncoding.EucKr).TryEncode("ok \U0001F600", out _), "EUC-KR refuses an emoji");
    }

    /// <summary>A command and its output, which arrive whole.</summary>
    private static void VerifyWholeText()
    {
        Check(TerminalTextEncoding.DecodeWhole(TerminalTextEncoding.EucKr, [0xC7, 0xD1, 0xB1, 0xDB, 0x0A]) == "한글\n", "the output of a command is read as EUC-KR");
        Check(TerminalTextEncoding.DecodeWhole(TerminalTextEncoding.EucKr, [0x61, 0xC7]) == "a\ufffd", "half a character at the end of the output is marked");
        Check(TerminalTextEncoding.DecodeWhole(null, Encoding.UTF8.GetBytes("한글")) == "한글", "output is UTF-8 unless the session says otherwise");
    }

    private static byte[] Encoded(string name, string text)
    {
        Check(new TerminalTextEncoding(name).TryEncode(text, out var bytes), $"{name} can write the text");
        return bytes;
    }

    private static string Text(byte[] utf8) => Encoding.UTF8.GetString(utf8);

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("Encoding self-test failed: " + description);
    }
}
