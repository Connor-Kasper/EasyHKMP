// Modified 2026-12 in the HKMP Steam P2P fork (Steam P2P transport and co-op features). See FORK_CHANGES.md.
using System;
using System.Threading;

namespace Hkmp.Networking.Client;

/// <summary>
/// Base class for client-side implementations of the DTLS DatagramTransport interface. Subclasses provide the raw
/// network (UDP socket or Steam P2P); received raw data is fed into the blocking collection by the DTLS client's
/// receive loop and read from there by DTLS.
/// </summary>
internal abstract class ClientDatagramTransport : UdpDatagramTransport {
    /// <summary>
    /// Returned by <see cref="ReceiveFromNetwork"/> when the transport is closed.
    /// </summary>
    public const int TransportClosed = -1;

    /// <summary>
    /// Lock for <see cref="_failure"/> and <see cref="_isHandshakeFinished"/>.
    /// </summary>
    private readonly object _failureLock = new();

    /// <summary>
    /// What ended the handshake early, or null.
    /// </summary>
    private volatile ConnectionFailedException _failure;

    /// <summary>
    /// Whether the handshake is over, after which it can't be ended early anymore.
    /// </summary>
    private bool _isHandshakeFinished;

    /// <summary>
    /// Human-readable description of the remote end for logging.
    /// </summary>
    public abstract string Description { get; }

    /// <summary>
    /// The maximum time the DTLS handshake may take over this transport, in milliseconds.
    /// </summary>
    public virtual int HandshakeTimeoutMillis => DtlsClient.DtlsHandshakeTimeoutMillis;

    /// <summary>
    /// Open the underlying network resources, before the DTLS handshake.
    /// </summary>
    /// <exception cref="System.Net.Sockets.SocketException">Thrown when the socket fails to connect.</exception>
    /// <exception cref="System.IO.IOException">Thrown when the transport cannot be opened.</exception>
    public abstract void Open();

    /// <summary>
    /// Receive a single raw datagram from the network. May block for a short time.
    /// </summary>
    /// <param name="buffer">The buffer to store the datagram in.</param>
    /// <param name="cancellationToken">Token to cancel the wait.</param>
    /// <returns>The number of bytes received, 0 if nothing was received, or <see cref="TransportClosed"/>.</returns>
    public abstract int ReceiveFromNetwork(byte[] buffer, CancellationToken cancellationToken);

    /// <summary>
    /// Release the underlying network resources.
    /// </summary>
    public abstract void Shutdown();

    /// <summary>
    /// Get the reason if the server does not answer for too long, during the handshake or after it.
    /// </summary>
    public virtual ConnectionFailedReason GetTimeoutReason() => ConnectionFailedReason.TimedOut;

    /// <summary>
    /// End the handshake now, instead of waiting until it takes too long. It ends with a
    /// <see cref="ConnectionFailedException"/> on its own thread.
    /// </summary>
    /// <param name="reason">The reason.</param>
    /// <returns>False if the handshake worked already, so this does nothing.</returns>
    public bool Fail(ConnectionFailedReason reason) {
        lock (_failureLock) {
            if (_isHandshakeFinished) {
                return false;
            }

            if (_failure != null) {
                return true;
            }

            _failure = new ConnectionFailedException(reason);
        }

        try {
            // Ends the wait for data
            Close();
        } catch (ObjectDisposedException) {
            // The handshake ended by itself at the same moment
        }

        return true;
    }

    /// <summary>
    /// Mark the handshake as finished.
    /// </summary>
    /// <exception cref="ConnectionFailedException">Thrown when it was ended at the same moment.</exception>
    public void FinishHandshake() {
        lock (_failureLock) {
            if (_failure != null) {
                throw _failure;
            }

            _isHandshakeFinished = true;
        }
    }

    /// <inheritdoc />
    public override int Receive(byte[] buf, int off, int len, int waitMillis) {
        var length = base.Receive(buf, off, len, waitMillis);
        if (length < 0 && _failure != null) {
            throw _failure;
        }

        return length;
    }

    /// <inheritdoc />
    public override int GetReceiveLimit() {
        return DtlsClient.MaxPacketSize;
    }

    /// <inheritdoc />
    public override int GetSendLimit() {
        return DtlsClient.MaxPacketSize;
    }
}
