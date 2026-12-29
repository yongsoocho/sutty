using System.Text;

namespace sutty.Core.Terminal;

/// <summary>
/// How one remote session writes its text. The terminal reads UTF-8, so text in any other
/// encoding is turned into UTF-8 as it arrives, and typed or pasted text is turned back.
/// Control sequences are ASCII in every supported encoding and pass unchanged.
/// </summary>
/// <remarks>
/// <see cref="Decode"/> keeps the first half of a character that was cut between two chunks,
/// so one instance belongs to one session and its calls must not overlap.
/// <see cref="TryEncode"/> keeps nothing.
/// </remarks>
public sealed class TerminalTextEncoding
{
    public const string Utf8 = "UTF-8";
    public const string EucKr = "EUC-KR";
    public const string Cp949 = "CP949";
    public const string Latin1 = "ISO-8859-1";

    /// <summary>The names as settings and menus show them, the default first.</summary>
    public static IReadOnlyList<string> Names { get; } = [Utf8, EucKr, Cp949, Latin1];

    private static readonly byte[] Unknown = [0xEF, 0xBF, 0xBD];

    private readonly Encoding _strict;
    private readonly bool _isDoubleByte;
    private byte? _half;

    public TerminalTextEncoding(string? name)
    {
        Name = Normalize(name);
        _isDoubleByte = Name is EucKr or Cp949;
        _strict = Name switch
        {
            // 51949 is EUC-KR as UNIX writes it; 949 adds the characters only Windows has.
            EucKr => CodePage(51949),
            Cp949 => CodePage(949),
            Latin1 => Encoding.GetEncoding(
                "iso-8859-1", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
            _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
    }

    public string Name { get; }

    public bool IsUtf8 => Name == Utf8;

    /// <summary>A name that is not one of <see cref="Names"/> is the default.</summary>
    public static string Normalize(string? name) =>
        Names.FirstOrDefault(known => string.Equals(known, name?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Utf8;

    /// <summary>Forgets half a character, for a shell that starts anew.</summary>
    public void Reset() => _half = null;

    /// <summary>The same text as UTF-8. Bytes that are no character become U+FFFD one at a time,
    /// so an escape sequence or a line end right after them is never lost with them.</summary>
    public byte[] Decode(ReadOnlySpan<byte> bytes)
    {
        if (IsUtf8)
            return bytes.ToArray();
        if (!_isDoubleByte)
            return Encoding.UTF8.GetBytes(Encoding.Latin1.GetString(bytes));

        byte[] input;
        if (_half is { } half)
        {
            input = new byte[bytes.Length + 1];
            input[0] = half;
            bytes.CopyTo(input.AsSpan(1));
            _half = null;
        }
        else
        {
            input = bytes.ToArray();
        }

        // All at once when every character is whole and known, but for a last one that may be cut.
        var index = 0;
        var end = input.Length;
        while (index < input.Length)
        {
            if (input[index] < 0x80) index++;
            else if (index + 1 < input.Length) index += 2;
            else end = index++;
        }

        if (end == 0)
        {
            if (input.Length == 1) _half = input[0];
            return [];
        }

        try
        {
            var text = _strict.GetString(input, 0, end);
            if (end < input.Length) _half = input[end];
            return Encoding.UTF8.GetBytes(text);
        }
        catch (DecoderFallbackException)
        {
            return DecodeOneByOne(input);
        }
    }

    private byte[] DecodeOneByOne(byte[] input)
    {
        var output = new List<byte>(input.Length * 2);
        var index = 0;
        while (index < input.Length)
        {
            var value = input[index];
            if (value < 0x80)
            {
                output.Add(value);
                index++;
            }
            else if (index + 1 == input.Length)
            {
                _half = value;
                index++;
            }
            else
            {
                try
                {
                    output.AddRange(Encoding.UTF8.GetBytes(_strict.GetString(input, index, 2)));
                    index += 2;
                }
                catch (DecoderFallbackException)
                {
                    output.AddRange(Unknown);
                    index++;
                }
            }
        }
        return [.. output];
    }

    /// <summary>All of a text that has arrived whole. Half a character at its end is none.</summary>
    public static string DecodeWhole(string? name, ReadOnlySpan<byte> bytes)
    {
        var encoding = new TerminalTextEncoding(name);
        var text = Encoding.UTF8.GetString(encoding.Decode(bytes));
        return encoding._half is null ? text : text + "\uFFFD";
    }

    /// <summary>
    /// Typed or pasted text as the remote side reads it. False when a character has no place in
    /// this encoding: another character in its place would make another command of it.
    /// </summary>
    public bool TryEncode(string text, out byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (IsUtf8)
        {
            bytes = Encoding.UTF8.GetBytes(text);
            return true;
        }

        try
        {
            bytes = _strict.GetBytes(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            bytes = [];
            return false;
        }
    }

    private static Encoding CodePage(int number) =>
        CodePagesEncodingProvider.Instance.GetEncoding(
            number, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
        ?? throw new NotSupportedException($"Code page {number} is not available.");
}
