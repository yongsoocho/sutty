using sutty.Core.Sessions;

namespace sutty.Core.Terminal;

/// <summary>One shell tab's observed lifetime; initial failures never count as an ended working session.</summary>
/// <param name="remote">
/// The shell runs on a server. A server ends an idle shell exactly as it ends one the user left, so only
/// an end right after the user pressed Enter or Ctrl+D counts as a logout there.
/// </param>
public sealed class ShellTabLifetimePolicy(bool remote = false, TimeProvider? clock = null)
{
    private static readonly TimeSpan LogoutWindow = TimeSpan.FromSeconds(10);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private TerminalState _terminalState = TerminalState.Closed;
    private SessionState _sessionState = SessionState.Idle;
    private bool _terminalWasOpen;
    private bool _sessionWasConnected;
    private bool _closeRequested;
    private long? _submittedAt;
    private bool _shellExited;
    private bool _endedUntouched;

    /// <summary>What the user types into the shell. Only the time of the last Enter or Ctrl+D is kept.</summary>
    public void ObserveInput(ReadOnlySpan<byte> data)
    {
        if (data.IndexOfAny((byte)'\r', (byte)'\n', (byte)4) < 0) return;
        lock (_gate) _submittedAt = _clock.GetTimestamp();
    }

    public void ObserveTerminal(TerminalState state)
    {
        lock (_gate)
        {
            // A shell that exits closes its terminal while the session is still connected. A lost
            // connection changes the session first. Local and Telnet tabs have no session.
            if (state == TerminalState.Closed && _terminalState == TerminalState.Open)
            {
                var shellEnded = _sessionState is SessionState.Idle or SessionState.Connected;
                _shellExited = shellEnded && (!remote ||
                    (_submittedAt is { } submitted && _clock.GetElapsedTime(submitted) <= LogoutWindow));
                _endedUntouched = shellEnded && _submittedAt is null;
            }
            _terminalState = state;
            if (state == TerminalState.Open)
            {
                _terminalWasOpen = true;
                _closeRequested = false;
                _shellExited = _endedUntouched = false;
                _submittedAt = null;
            }
        }
    }

    public void ObserveSession(SessionState state)
    {
        lock (_gate)
        {
            _sessionState = state;
            if (state == SessionState.Connected)
            {
                _sessionWasConnected = true;
                _closeRequested = false;
            }
        }
    }

    public bool HasEnded
    {
        get { lock (_gate) return HasEndedCore; }
    }

    /// <summary>Mounting or focusing a retained ended tab must not silently start a second shell.</summary>
    public bool CanStartAutomatically
    {
        get { lock (_gate) return !_terminalWasOpen && _terminalState is not (TerminalState.Open or TerminalState.Opening); }
    }

    private bool HasEndedCore =>
        (_terminalWasOpen && _terminalState is TerminalState.Closed or TerminalState.Failed) ||
        (_sessionWasConnected && _sessionState is SessionState.Disconnected or SessionState.Failed);

    /// <summary>
    /// Coalesce PTY-close and transport-disconnect callbacks into one request. A tab that lost its
    /// connection stays, with its output and a way to reconnect, and so does one whose shell ended for
    /// no visible reason. <paramref name="callerWaits"/>: an external caller opened the tab and waits
    /// for it, so a shell that nobody typed into ends it too.
    /// </summary>
    public bool TryRequestClose(bool autoCloseEnabled, bool callerWaits = false)
    {
        lock (_gate)
        {
            if (!autoCloseEnabled || !HasEndedCore || _closeRequested) return false;
            if (!_shellExited && !(callerWaits && _endedUntouched) && _sessionState != SessionState.Disconnected) return false;
            _closeRequested = true;
            return true;
        }
    }
}
