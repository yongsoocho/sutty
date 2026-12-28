using System;

namespace sutty.UI.Services;

/// <summary>The saved host a connection form was filled from, and the server that host is.</summary>
internal sealed record SavedHostBinding(string HostId, string? CredentialId, string Host, int Port, string Username)
{
    public static SavedHostBinding? Create(string? hostId, string? credentialId, string? host, int port, string? username) =>
        string.IsNullOrWhiteSpace(hostId) ? null : new(
            hostId, string.IsNullOrWhiteSpace(credentialId) ? null : credentialId,
            host?.Trim() ?? "", port, username?.Trim() ?? "");

    /// <summary>
    /// True when the form now names another server, which must not replace this host or get its
    /// password. Filling in a username that an imported host lacks is an edit of the same host.
    /// </summary>
    public bool IsAnotherServer(string host, int port, string username) =>
        !string.Equals(Host, host, StringComparison.OrdinalIgnoreCase) || Port != port ||
        (Username.Length > 0 && !string.Equals(Username, username, StringComparison.Ordinal));
}
