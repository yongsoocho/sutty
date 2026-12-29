using System.Runtime.CompilerServices;
using System.Text;

namespace sutty.Core.Terminal;

/// <summary>
/// SSH.NET writes all text of a connection in the one encoding of that connection, also names, passwords
/// and what the protocol needs. A command has to be written as its tab reads text, and commands of one
/// connection can start at the same time. So the connection gets this encoding, which is UTF-8 for
/// everything but the very string objects that <see cref="Prepare"/> returned. What a text says never
/// matters, so no other text can be taken for a command.
/// </summary>
internal sealed class CommandTextEncoding() : UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
{
    // By reference, not by content. An entry goes when its command does.
    private readonly ConditionalWeakTable<string, byte[]> _commands = [];

    /// <summary>The command as an object of its own, which SSH.NET then sends as these bytes.</summary>
    internal string Prepare(string command, byte[] bytes)
    {
        // The caller's string can also be in use elsewhere. An empty one is always shared and has no bytes.
        if (command.Length == 0) return command;
        var own = new string(command.AsSpan());
        _commands.Add(own, bytes);
        return own;
    }

    public override byte[] GetBytes(string s) => _commands.TryGetValue(s, out var bytes) ? bytes : base.GetBytes(s);
}
