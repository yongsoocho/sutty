using System.Buffers;
using System.Text;

namespace sutty.Core.Terminal;

/// <summary>
/// Telnet NVT framing for one connection (RFC 854, 855, 857, 858, 1073, 1091).
/// Pure state machine with no I/O, so every rule holds for any TCP read boundary.
/// It never originates a request. It only answers the remote side, and answers a
/// given option state once, which rules out negotiation loops.
/// </summary>
public sealed class TelnetProtocol
{
    /// <summary>Longest subnegotiation payload kept. Anything longer is dropped unread.</summary>
    public const int MaxSubnegotiationLength = 256;

    private const byte Iac = 255, Dont = 254, Do = 253, Wont = 252, Will = 251, Sb = 250, Se = 240;
    private const byte Echo = 1, SuppressGoAhead = 3, TerminalType = 24, WindowSize = 31;
    private const byte Cr = 13, Lf = 10, Nul = 0;

    private enum Mode { Data, Command, Negotiation, Subnegotiation, SubnegotiationCommand }

    private readonly byte[] _terminalType;
    private readonly bool[] _local = new bool[256];
    private readonly bool[] _remote = new bool[256];
    private readonly byte[] _subnegotiation = new byte[MaxSubnegotiationLength];
    private Mode _mode;
    private byte _verb;
    private int _subnegotiationLength;
    private bool _subnegotiationOverflow;
    private bool _afterCarriageReturn;
    private TerminalSize _size = new(80, 24);

    public TelnetProtocol(string terminalType = "xterm-256color")
    {
        // RFC 1091 names are short NVT ASCII. Never let a caller place IAC or
        // control bytes inside the reply.
        if (terminalType.Length is < 1 or > 40 ||
            terminalType.Any(c => c is <= ' ' or >= (char)127))
            throw new ArgumentException("Unsupported terminal type name.", nameof(terminalType));
        // Sent exactly as given. Remote systems look the name up case-sensitively,
        // and an upper-cased name is unknown to them.
        _terminalType = Encoding.ASCII.GetBytes(terminalType);
    }

    /// <summary>True once the remote side has taken over echoing.</summary>
    public bool RemoteEcho => _remote[Echo];

    /// <summary>True once the remote side asked for window size reports.</summary>
    public bool ReportsWindowSize => _local[WindowSize];

    /// <summary>
    /// Splits received wire bytes into terminal data and protocol replies.
    /// Partial commands stay pending until the next call.
    /// </summary>
    public void Receive(ReadOnlySpan<byte> wire, IBufferWriter<byte> data, IBufferWriter<byte> replies)
    {
        foreach (var value in wire)
        {
            switch (_mode)
            {
                case Mode.Data:
                    if (value == Iac) { _mode = Mode.Command; break; }
                    // NVT end of line: CR NUL is a bare carriage return.
                    if (_afterCarriageReturn && value == Nul) { _afterCarriageReturn = false; break; }
                    _afterCarriageReturn = value == Cr;
                    Put(data, value);
                    break;

                case Mode.Command:
                    if (value == Iac)
                    {
                        _afterCarriageReturn = false;
                        Put(data, Iac);
                        _mode = Mode.Data;
                    }
                    else if (value is Will or Wont or Do or Dont)
                    {
                        _verb = value;
                        _mode = Mode.Negotiation;
                    }
                    else if (value == Sb)
                    {
                        _subnegotiationLength = 0;
                        _subnegotiationOverflow = false;
                        _mode = Mode.Subnegotiation;
                    }
                    // NOP, GA, AYT and the other two-byte commands need no answer.
                    else _mode = Mode.Data;
                    break;

                case Mode.Negotiation:
                    Negotiate(_verb, value, replies);
                    _mode = Mode.Data;
                    break;

                case Mode.Subnegotiation:
                    if (value == Iac) _mode = Mode.SubnegotiationCommand;
                    else Keep(value);
                    break;

                case Mode.SubnegotiationCommand:
                    if (value == Iac)
                    {
                        Keep(Iac);
                        _mode = Mode.Subnegotiation;
                    }
                    else if (value == Se)
                    {
                        if (!_subnegotiationOverflow) Subnegotiate(replies);
                        _mode = Mode.Data;
                    }
                    // Any other command abandons the block and is handled normally, so
                    // a peer that never sends SE cannot hold the decoder in this state.
                    else goto case Mode.Command;
                    break;
            }
        }
    }

    /// <summary>Encodes terminal input for the wire: IAC is doubled and CR follows NVT rules.</summary>
    public static void EncodeInput(ReadOnlySpan<byte> input, IBufferWriter<byte> wire)
    {
        for (int i = 0; i < input.Length; i++)
        {
            var value = input[i];
            Put(wire, value);
            if (value == Iac) Put(wire, Iac);
            // A carriage return must be followed by LF or NUL (RFC 854). Each call is
            // complete on its own, so an Enter key is never held back for a later byte.
            else if (value == Cr && (i + 1 == input.Length || input[i + 1] != Lf)) Put(wire, Nul);
        }
    }

    /// <summary>
    /// Records the window size. Writes a report only when the remote side asked for
    /// them and the size changed. Returns whether a report was written.
    /// </summary>
    public bool SetWindowSize(TerminalSize size, IBufferWriter<byte> wire)
    {
        size = size.Clamp();
        var changed = size.Columns != _size.Columns || size.Rows != _size.Rows;
        _size = size;
        if (!changed || !_local[WindowSize]) return false;
        WriteWindowSize(wire);
        return true;
    }

    private void Negotiate(byte verb, byte option, IBufferWriter<byte> replies)
    {
        switch (verb)
        {
            case Will:
                if (_remote[option]) break;
                if (option is Echo or SuppressGoAhead)
                {
                    _remote[option] = true;
                    Reply(replies, Do, option);
                }
                else Reply(replies, Dont, option);
                break;

            case Wont:
                if (!_remote[option]) break;
                _remote[option] = false;
                Reply(replies, Dont, option);
                break;

            case Do:
                if (_local[option]) break;
                if (option is SuppressGoAhead or TerminalType or WindowSize)
                {
                    _local[option] = true;
                    Reply(replies, Will, option);
                    if (option == WindowSize) WriteWindowSize(replies);
                }
                // Includes ECHO: this client never echoes the remote side's output back.
                else Reply(replies, Wont, option);
                break;

            case Dont:
                if (!_local[option]) break;
                _local[option] = false;
                Reply(replies, Wont, option);
                break;
        }
    }

    private void Subnegotiate(IBufferWriter<byte> replies)
    {
        // Only TERMINAL-TYPE SEND has an answer, and only after it was agreed.
        if (_subnegotiationLength != 2 || _subnegotiation[0] != TerminalType ||
            _subnegotiation[1] != 1 || !_local[TerminalType]) return;
        var span = replies.GetSpan(_terminalType.Length + 6);
        span[0] = Iac; span[1] = Sb; span[2] = TerminalType; span[3] = 0;
        _terminalType.CopyTo(span[4..]);
        span[_terminalType.Length + 4] = Iac;
        span[_terminalType.Length + 5] = Se;
        replies.Advance(_terminalType.Length + 6);
    }

    private void Keep(byte value)
    {
        if (_subnegotiationLength == MaxSubnegotiationLength) _subnegotiationOverflow = true;
        else _subnegotiation[_subnegotiationLength++] = value;
    }

    private void WriteWindowSize(IBufferWriter<byte> wire)
    {
        Put(wire, Iac); Put(wire, Sb); Put(wire, WindowSize);
        foreach (var value in (ReadOnlySpan<byte>)[(byte)(_size.Columns >> 8), (byte)_size.Columns,
                     (byte)(_size.Rows >> 8), (byte)_size.Rows])
        {
            Put(wire, value);
            if (value == Iac) Put(wire, Iac);
        }
        Put(wire, Iac); Put(wire, Se);
    }

    private static void Reply(IBufferWriter<byte> replies, byte verb, byte option)
    {
        var span = replies.GetSpan(3);
        span[0] = Iac; span[1] = verb; span[2] = option;
        replies.Advance(3);
    }

    private static void Put(IBufferWriter<byte> writer, byte value)
    {
        writer.GetSpan(1)[0] = value;
        writer.Advance(1);
    }
}
