// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Client;

/// <summary>
/// One attempt to connect to a server, from starting to connect until the server let us in or it failed.
/// </summary>
/// <param name="transport">The transport to connect over, or null if there is none.</param>
internal sealed class ConnectAttempt(ClientDatagramTransport transport) {
    /// <summary>
    /// The transport to connect over, or null if there is none.
    /// </summary>
    public ClientDatagramTransport Transport { get; } = transport;

    /// <summary>
    /// Whether we are leaving the server again, because it let us in after the attempt was cancelled.
    /// </summary>
    public bool IsLeaving { get; set; }

    /// <summary>
    /// Whether the player doesn't want to connect anymore.
    /// </summary>
    public bool IsCancelled => _isCancelled;

    /// <inheritdoc cref="IsCancelled" />
    private volatile bool _isCancelled;

    /// <summary>
    /// Cancel the attempt.
    /// </summary>
    /// <returns>True if it ends by itself now, false if the server answered already.</returns>
    public bool Cancel() {
        _isCancelled = true;

        return Transport == null || Transport.Fail(ConnectionFailedReason.Cancelled);
    }
}
