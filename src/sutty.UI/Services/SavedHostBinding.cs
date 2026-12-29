using System;

namespace sutty.UI.Services;

/// <summary>The saved host a connection form was filled from or has connected to, and the server that host is.</summary>
internal sealed record SavedHostBinding(string HostId, string? CredentialId, string Host, int Port, string Username)
{
    /// <summary>
    /// The route and sign-in method of the last connection, for a form that the user filled in. Null for a form filled from
    /// a saved host: it can hold that host's password and tunnels, and changing its route edits that host.
    /// </summary>
    public string? TypedRoute { get; init; }
    public bool IsTelnet { get; init; }

    public static SavedHostBinding? Create(string? hostId, string? credentialId, string? host, int port, string? username) =>
        string.IsNullOrWhiteSpace(hostId) ? null : new(
            hostId, string.IsNullOrWhiteSpace(credentialId) ? null : credentialId,
            host?.Trim() ?? "", port, username?.Trim() ?? "");

    /// <summary>
    /// True when the form now names another server, which must not replace this host or get its
    /// password. Filling in a username that an imported host lacks is an edit of the same host.
    /// The same private address behind another jump host or proxy is another server, and the same
    /// account with another key or sign-in method is a profile of its own.
    /// </summary>
    public bool IsAnotherServer(string host, int port, string username, string route, bool telnet = false) =>
        IsTelnet != telnet ||
        !string.Equals(Host, host, StringComparison.OrdinalIgnoreCase) || Port != port ||
        (Username.Length > 0 && !string.Equals(Username, username, StringComparison.Ordinal)) ||
        (TypedRoute is not null && !string.Equals(TypedRoute, route, StringComparison.OrdinalIgnoreCase));
}
