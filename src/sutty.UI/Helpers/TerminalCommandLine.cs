using sutty.Core.Terminal;
using System;
using System.Text;

namespace sutty.UI.Helpers;

internal static class TerminalCommandLine
{
    // Both the local shell and an SSH PTY receive CR for Enter. Keep intentional
    // interior line breaks, and replace any final line endings with a single Enter.
    internal static string Normalize(string command) =>
        command.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r').TrimEnd('\r');

    internal static byte[] Encode(string command, TerminalTextEncoding? encoding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var line = Normalize(command) + "\r";
        if (encoding is null) return Encoding.UTF8.GetBytes(line);
        if (encoding.TryEncode(line, out var bytes)) return bytes;
        throw new InvalidOperationException(Loc.T(
            $"{encoding.Name} 인코딩으로 쓸 수 없는 문자가 있어 명령을 보내지 않았습니다.",
            $"The command was not sent: it has characters that {encoding.Name} cannot write."));
    }
}
