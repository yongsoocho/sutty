using sutty.Core.Sessions;

namespace sutty.Core.Terminal;

/// <summary>One shell tab's observed lifetime; initial failures never count as an ended working session.</summary>
/// <param name="remote">
/// The shell runs on a server. A server ends an idle shell exactly as it ends one the user left, also with
/// status 0 and right after Enter, so no end there counts as a logout (R06). Only the user closes the tab.
/// </param>
public sealed class ShellTabLifetimePolicy(bool remote = false)
{
    private readonly object _gate = new();
    private TerminalState _terminalState = TerminalState.Closed;
    private SessionState _sessionState = SessionState.Idle;
    private bool _terminalWasOpen;
    private bool _sessionWasConnected;
    private bool _closeRequested;
    private bool _shellExited;

    public void ObserveTerminal(TerminalState state)
    {
        lock (_gate)
        {
            // A shell that exits closes its terminal while the session is still connected. A lost
            // connection changes the session first. Local and Telnet tabs have no session.
            if (state == TerminalState.Closed && _terminalState == TerminalState.Open)
                _shellExited = !remote && _sessionState is SessionState.Idle or SessionState.Connected;
            _terminalState = state;
            if (state == TerminalState.Open)
            {
                _terminalWasOpen = true;
                _closeRequested = false;
                _shellExited = false;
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
    /// connection stays, with its output and a way to reconnect, and so does one whose shell on a server
    /// ended. Whoever waits for that shell is told by <see cref="HasEnded"/>, not by the end of the tab.
    /// </summary>
    public bool TryRequestClose(bool autoCloseEnabled)
    {
        lock (_gate)
        {
            if (!autoCloseEnabled || !HasEndedCore || _closeRequested) return false;
            if (!_shellExited && _sessionState != SessionState.Disconnected) return false;
            _closeRequested = true;
            return true;
        }
    }
}
