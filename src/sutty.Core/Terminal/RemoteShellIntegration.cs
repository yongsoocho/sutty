namespace sutty.Core.Terminal;

/// <summary>
/// DRAFT for #300 (not approved for release). A remote shell reports nothing about its commands
/// by itself, so suggestion level 2 has nothing to learn from there. This is the one line a
/// user may choose to send to the shell of one session. It changes that running shell only:
/// no file is written, nothing is installed, and it is gone when the shell exits.
/// Sutty never sends it on its own.
/// </summary>
public static class RemoteShellIntegration
{
    /// <summary>A new secret for one session. A program's output cannot know it.</summary>
    public static string NewNonce() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// The line for a Bash prompt, without the final Enter. In any other shell it does nothing.
    /// Before each prompt Bash then reports the last exit status under the nonce and marks where
    /// the prompt starts (OSC 133;A) and ends (OSC 133;B). The exit status is handed on unchanged,
    /// so a prompt that shows it keeps working. The leading space keeps the line out of the
    /// history where the shell is set to ignore such lines.
    /// </summary>
    public static string BashLine(string nonce)
    {
        if (nonce is not { Length: 32 } || nonce.AsSpan().ContainsAnyExcept("0123456789abcdef"))
            throw new ArgumentException("A nonce is 32 lowercase hexadecimal digits.", nameof(nonce));

        return " [ -n \"$BASH_VERSION\" ] && eval '" +
            "__sutty_p() { local s=$?; printf \"\\033]777;sutty-cmd;" + nonce + ";%s\\007\\033]133;A\\007\" \"$s\"; return $s; }; " +
            "PROMPT_COMMAND=\"__sutty_p${PROMPT_COMMAND:+;$PROMPT_COMMAND}\"; " +
            "PS1=\"$PS1\\[\\033]133;B\\007\\]\"'";
    }
}
