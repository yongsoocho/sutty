namespace sutty.Core.Terminal;

/// <summary>Whether closing a tab also closes the window, for a window the user opened themselves.</summary>
public static class LastSessionClosePolicy
{
    /// <summary>
    /// True only for the tab that takes the window from one session to none, when the
    /// user asked for that and no other request is about to add a tab. A window that
    /// never had a session is not closing one, so startup never matches.
    /// </summary>
    public static bool ShouldCloseApplication(bool enabled, int openSessions, int incomingSessions) =>
        enabled && openSessions == 1 && incomingSessions == 0;
}
