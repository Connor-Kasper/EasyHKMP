// Modified 2026-12 in the HKMP Steam P2P fork (Steam P2P transport and co-op features). See FORK_CHANGES.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Hkmp.Logging;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace Hkmp.Networking.Server;

/// <summary>
/// DTLS implementation for a server-side peer for networking. Listens on one or more raw channels (UDP socket,
/// Steam P2P) and runs DTLS on top of each connected client.
/// </summary>
internal class DtlsServer {
    /// <summary>
    /// The maximum packet size for sending and receiving DTLS packets.
    /// </summary>
    public const int MaxPacketSize = 1400;

    /// <summary>
    /// The maximum number of handshakes that can be in progress at the same time. Packets from further unknown
    /// peers are dropped until a slot frees up (DTLS retransmits, so they will be picked up later).
    /// </summary>
    private const int MaxPendingHandshakes = 16;

    /// <summary>
    /// The raw channels the server listens on.
    /// </summary>
    private readonly List<IServerChannel> _channels;

    /// <summary>
    /// A DTLS handshake that is in progress for a single peer. Every peer gets its own transport and TLS server,
    /// so concurrent handshakes (e.g. the host's own local client and a Steam client) cannot interfere.
    /// </summary>
    private sealed class PendingHandshake {
        public ServerDatagramTransport Transport { get; init; }
        public ServerTlsServer TlsServer { get; init; }
    }

    /// <summary>
    /// Dictionary mapping peers to their in-progress handshakes.
    /// </summary>
    private readonly ConcurrentDictionary<PeerId, PendingHandshake> _pendingHandshakes;

    /// <summary>
    /// Token source for cancellation tokens for the accept and receive loop tasks.
    /// </summary>
    private CancellationTokenSource _cancellationTokenSource;

    /// <summary>
    /// Dictionary mapping peers to DTLS server client instances. This keeps track of individual clients
    /// connected to the server and their respective objects.
    /// </summary>
    private readonly ConcurrentDictionary<PeerId, DtlsServerClient> _dtlsClients;

    /// <summary>
    /// The time in milliseconds after which a client is disconnected if it connected, but never sent anything.
    /// </summary>
    private const int UnusedTimeout = 10000;

    /// <summary>
    /// Lock for <see cref="DtlsServerClient.IsInUse"/>.
    /// </summary>
    private readonly object _inUseLock = new();

    /// <summary>
    /// Event that is called when data is received from the given DTLS server client.
    /// </summary>
    public event Action<DtlsServerClient, byte[], int> DataReceivedEvent;

    /// <summary>
    /// Event that is called when a client that is in use closed its DTLS connection.
    /// </summary>
    public event Action<DtlsServerClient> ClientClosedEvent;

    /// <summary>
    /// The channels the server is currently listening on.
    /// </summary>
    public IReadOnlyList<IServerChannel> Channels => _channels;

    public DtlsServer() {
        _channels = new List<IServerChannel>();
        _dtlsClients = new ConcurrentDictionary<PeerId, DtlsServerClient>();
        _pendingHandshakes = new ConcurrentDictionary<PeerId, PendingHandshake>();
    }

    /// <summary>
    /// Start the DTLS server on the given channels.
    /// </summary>
    /// <param name="channels">The raw channels to listen on.</param>
    public void Start(IEnumerable<IServerChannel> channels) {
        // Load or generate the key pair and certificate up front, so the first handshake does not have to
        new ServerTlsServer(new BcTlsCrypto());

        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;

        _channels.Clear();
        _channels.AddRange(channels);

        foreach (var channel in _channels) {
            Logger.Info($"DTLS server listening on channel {channel.Name}");
            new Thread(() => ChannelReceiveLoop(channel, token)) { Name = "HKMP server channel receive" }.Start();
        }
    }

    /// <summary>
    /// Stop the DTLS server by disconnecting all clients and cancelling all running threads.
    /// </summary>
    public void Stop() {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;

        foreach (var pair in _pendingHandshakes) {
            AbortHandshake(pair.Value);
        }

        _pendingHandshakes.Clear();

        foreach (var peer in _dtlsClients.Keys) {
            // Only who removed a client disconnects it, because it could also leave right now
            if (_dtlsClients.TryRemove(peer, out var dtlsServerClient)) {
                InternalDisconnectClient(dtlsServerClient);
            }
        }

        _dtlsClients.Clear();

        foreach (var channel in _channels) {
            try {
                channel.Close();
            } catch (Exception e) {
                Logger.Error($"Exception while closing channel {channel.Name}:\n{e}");
            }
        }

        _channels.Clear();
    }

    /// <summary>
    /// Disconnect the client with the given peer ID from the server.
    /// </summary>
    /// <param name="peer">The peer ID of the client.</param>
    public void DisconnectClient(PeerId peer) {
        if (!_dtlsClients.TryRemove(peer, out var dtlsServerClient)) {
            Logger.Warn("Could not find DtlsServerClient to disconnect");
            return;
        }

        InternalDisconnectClient(dtlsServerClient, !dtlsServerClient.DatagramTransport.IsClosed);
    }

    /// <summary>
    /// Disconnect the given DTLS server client if it is still the active connection for its peer.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client to disconnect.</param>
    /// <param name="closeChannel">Whether to close the peer's channel session as well.</param>
    public void DisconnectClient(DtlsServerClient dtlsServerClient, bool closeChannel = true) {
        if (dtlsServerClient == null) {
            return;
        }

        bool isRemoved;
        lock (_inUseLock) {
            isRemoved = ((ICollection<KeyValuePair<PeerId, DtlsServerClient>>) _dtlsClients).Remove(
                new KeyValuePair<PeerId, DtlsServerClient>(dtlsServerClient.Peer, dtlsServerClient)
            );
        }

        if (!isRemoved) {
            return;
        }

        InternalDisconnectClient(dtlsServerClient, closeChannel && !dtlsServerClient.DatagramTransport.IsClosed);
    }

    /// <summary>
    /// Mark the given client as in use, after which <see cref="DisconnectClient(DtlsServerClient, bool)"/> has to be called for it.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client.</param>
    /// <returns>False if it is disconnected already. Its peer can have a new connection since then.</returns>
    public bool TryUseClient(DtlsServerClient dtlsServerClient) {
        lock (_inUseLock) {
            if (!_dtlsClients.TryGetValue(dtlsServerClient.Peer, out var current) || current != dtlsServerClient) {
                return false;
            }

            dtlsServerClient.IsInUse = true;
            return true;
        }
    }

    /// <summary>
    /// Disconnect the given client if nothing uses it. Otherwise it would stay forever, and its peer could not connect again.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client.</param>
    /// <returns>Whether this disconnected it.</returns>
    private bool DisconnectUnusedClient(DtlsServerClient dtlsServerClient) {
        lock (_inUseLock) {
            var isRemoved = !dtlsServerClient.IsInUse &&
                ((ICollection<KeyValuePair<PeerId, DtlsServerClient>>) _dtlsClients).Remove(
                    new KeyValuePair<PeerId, DtlsServerClient>(dtlsServerClient.Peer, dtlsServerClient)
                );
            if (!isRemoved) {
                return false;
            }
        }

        Logger.Info($"Disconnecting {dtlsServerClient.Peer}, it connected but never sent anything");
        InternalDisconnectClient(dtlsServerClient, !dtlsServerClient.DatagramTransport.IsClosed);
        return true;
    }

    /// <summary>
    /// Remove a client whose DTLS transport is already closed so its peer can start a new handshake without
    /// closing the peer's channel session.
    /// </summary>
    /// <param name="dtlsServerClient">The closed DTLS server client.</param>
    private void RemoveClosedClient(DtlsServerClient dtlsServerClient) {
        bool isRemoved;
        bool isInUse;
        lock (_inUseLock) {
            isRemoved = ((ICollection<KeyValuePair<PeerId, DtlsServerClient>>) _dtlsClients).Remove(
                new KeyValuePair<PeerId, DtlsServerClient>(dtlsServerClient.Peer, dtlsServerClient)
            );
            isInUse = dtlsServerClient.IsInUse;
        }

        if (!isRemoved) {
            return;
        }

        InternalDisconnectClient(dtlsServerClient, false);

        if (isInUse) {
            ClientClosedEvent?.Invoke(dtlsServerClient);
        }
    }

    /// <summary>
    /// Disconnect the given DTLS server client from the server. This will request cancellation of the "receive loop"
    /// for the client and close/cleanup the underlying DTLS objects and channel resources.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client to disconnect.</param>
    /// <param name="closeChannel">Whether to close the peer's channel session as well.</param>
    private void InternalDisconnectClient(DtlsServerClient dtlsServerClient, bool closeChannel = true) {
        dtlsServerClient.ReceiveLoopTokenSource?.Cancel();
        dtlsServerClient.ReceiveLoopTokenSource?.Dispose();

        dtlsServerClient.DtlsTransport?.Close();
        dtlsServerClient.DatagramTransport.Dispose();

        if (!closeChannel ||
            _pendingHandshakes.ContainsKey(dtlsServerClient.Peer) ||
            _dtlsClients.ContainsKey(dtlsServerClient.Peer)) {
            return;
        }

        try {
            dtlsServerClient.Channel?.DisconnectPeer(dtlsServerClient.Peer);
        } catch (Exception e) {
            Logger.Error($"Exception while disconnecting peer {dtlsServerClient.Peer}:\n{e}");
        }
    }

    /// <summary>
    /// Start a loop that will continuously receive data on the given channel for existing and new clients.
    /// </summary>
    /// <param name="channel">The channel to receive on.</param>
    /// <param name="cancellationToken">The cancellation token to cancel the loop.</param>
    private void ChannelReceiveLoop(IServerChannel channel, CancellationToken cancellationToken) {
        while (!cancellationToken.IsCancellationRequested) {
            var buffer = new byte[MaxPacketSize];

            int numReceived;
            PeerId peer;
            try {
                numReceived = channel.Receive(buffer, out peer, cancellationToken);
            } catch (Exception e) {
                Logger.Error($"Exception while receiving on channel {channel.Name}:\n{e}");
                continue;
            }

            if (numReceived == ServerChannelResult.ChannelClosed || cancellationToken.IsCancellationRequested) {
                break;
            }

            if (numReceived <= 0 || peer == null) {
                continue;
            }

            ServerDatagramTransport serverDatagramTransport = null;
            if (_dtlsClients.TryGetValue(peer, out var dtlsServerClient)) {
                if (dtlsServerClient.DatagramTransport.IsClosed) {
                    // The old connection is already closed, so let the new packet start a fresh handshake
                    RemoveClosedClient(dtlsServerClient);
                } else {
                    serverDatagramTransport = dtlsServerClient.DatagramTransport;
                }
            }

            if (serverDatagramTransport == null) {
                if (_pendingHandshakes.TryGetValue(peer, out var pending)) {
                    serverDatagramTransport = pending.Transport;
                } else {
                    pending = TryStartHandshake(channel, peer, cancellationToken);
                    if (pending == null) {
                        continue;
                    }

                    serverDatagramTransport = pending.Transport;
                }
            }

            try {
                serverDatagramTransport.ReceivedDataCollection.Add(new UdpDatagramTransport.ReceivedData {
                    Buffer = buffer,
                    Length = numReceived
                }, cancellationToken);
            } catch (OperationCanceledException) {
                break;
            } catch (ObjectDisposedException) {
                // The client was disconnected concurrently, drop the packet
            } catch (InvalidOperationException) {
                // The collection was completed concurrently, drop the packet
            }
        }

        Logger.Debug($"Receive loop for channel {channel.Name} ended");
    }

    /// <summary>
    /// Start a new handshake for the given unknown peer on its own thread.
    /// </summary>
    /// <param name="channel">The channel the peer sent data on.</param>
    /// <param name="peer">The peer.</param>
    /// <param name="cancellationToken">The cancellation token of the server.</param>
    /// <returns>The pending handshake that received data for the peer should go to, or null if the data should be
    /// dropped.</returns>
    private PendingHandshake TryStartHandshake(
        IServerChannel channel,
        PeerId peer,
        CancellationToken cancellationToken
    ) {
        if (_pendingHandshakes.Count >= MaxPendingHandshakes) {
            Logger.Debug($"Too many pending handshakes, dropping packet from {peer}");
            return null;
        }

        var transport = new ServerDatagramTransport();
        transport.SetPeer(channel, peer);

        var pending = new PendingHandshake {
            Transport = transport,
            TlsServer = new ServerTlsServer(new BcTlsCrypto())
        };

        if (!_pendingHandshakes.TryAdd(peer, pending)) {
            // Another thread started a handshake for this peer in the meantime, use that one
            transport.Dispose();
            return _pendingHandshakes.TryGetValue(peer, out var existing) ? existing : null;
        }

        Logger.Info($"Starting DTLS handshake with {peer} on {channel.Name}");
        new Thread(() => HandshakeWorker(peer, pending, cancellationToken)) { Name = "HKMP server handshake" }.Start();

        return pending;
    }

    /// <summary>
    /// Run the DTLS handshake for a single peer and register the client when it succeeds.
    /// </summary>
    /// <param name="peer">The peer to run the handshake with.</param>
    /// <param name="pending">The pending handshake for this peer.</param>
    /// <param name="cancellationToken">The cancellation token of the server.</param>
    private void HandshakeWorker(PeerId peer, PendingHandshake pending, CancellationToken cancellationToken) {
        DtlsTransport dtlsTransport = null;
        try {
            dtlsTransport = new DtlsServerProtocol().Accept(pending.TlsServer, pending.Transport);
        } catch (TlsFatalAlert e) when (e.AlertDescription == AlertDescription.user_canceled) {
            Logger.Debug($"DTLS handshake with {peer} cancelled");
        } catch (Exception e) {
            Logger.Warn($"DTLS handshake with {peer} failed: {e.GetType().Name}: {e.Message}");
        }

        if (dtlsTransport == null || cancellationToken.IsCancellationRequested) {
            RemovePending(peer, pending);
            AbortHandshake(pending);
            dtlsTransport?.Close();
            return;
        }

        var dtlsServerClient = new DtlsServerClient {
            DtlsTransport = dtlsTransport,
            DatagramTransport = pending.Transport,
            Peer = peer,
            Channel = pending.Transport.Channel,
            ReceiveLoopTokenSource = new CancellationTokenSource()
        };

        // Add to the clients before removing from pending, so no received packet can start a second handshake
        if (!_dtlsClients.TryAdd(peer, dtlsServerClient)) {
            Logger.Error($"DtlsClient with peer ({peer}) already exists, cannot add");
            RemovePending(peer, pending);
            AbortHandshake(pending);
            dtlsTransport.Close();
            return;
        }

        RemovePending(peer, pending);

        Logger.Info($"Accepted DTLS connection on {dtlsServerClient.Channel?.Name}, peer: {peer}");

        new Thread(() => ClientReceiveLoop(
            dtlsServerClient,
            dtlsServerClient.ReceiveLoopTokenSource.Token
        )) { Name = "HKMP server client receive" }.Start();
    }

    /// <summary>
    /// Remove the given pending handshake for the peer, if it is still the registered one.
    /// </summary>
    private void RemovePending(PeerId peer, PendingHandshake pending) {
        ((ICollection<KeyValuePair<PeerId, PendingHandshake>>) _pendingHandshakes).Remove(
            new KeyValuePair<PeerId, PendingHandshake>(peer, pending)
        );
    }

    /// <summary>
    /// Cancel a pending handshake and release its transport.
    /// </summary>
    private static void AbortHandshake(PendingHandshake pending) {
        try {
            pending.TlsServer.Cancel();
        } catch (Exception) {
            // Ignore, we are tearing down anyway
        }

        pending.Transport.Close();
    }

    /// <summary>
    /// Start a loop for the given DTLS server client that will continuously check whether new data is available
    /// on the DTLS transport for that client. Will evoke the <seealso cref="DataReceivedEvent"/> in case data is
    /// received for that client.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client to receive data for.</param>
    /// <param name="cancellationToken">The cancellation token to cancel to loop.</param>
    private void ClientReceiveLoop(DtlsServerClient dtlsServerClient, CancellationToken cancellationToken) {
        var dtlsTransport = dtlsServerClient.DtlsTransport;
        var stopwatch = Stopwatch.StartNew();

        // If the client closes the connection, the transport closes as well and receiving returns immediately. Then we stop,
        // instead of running at full speed until the client times out
        while (!cancellationToken.IsCancellationRequested && !dtlsServerClient.DatagramTransport.IsClosed) {
            if (stopwatch.ElapsedMilliseconds > UnusedTimeout && DisconnectUnusedClient(dtlsServerClient)) {
                return;
            }

            var buffer = new byte[dtlsTransport.GetReceiveLimit()];

            int numReceived;

            try {
                numReceived = dtlsTransport.Receive(buffer, 0, buffer.Length, UdpDatagramTransport.MaxReceiveWait);
            } catch (TlsFatalAlert alert) {
                Logger.Debug($"DtlsServerClient receive call TLS fatal alert: {alert.Message}");
                continue;
            } catch (ObjectDisposedException) {
                break;
            }

            if (numReceived <= 0) {
                continue;
            }

            try {
                DataReceivedEvent?.Invoke(dtlsServerClient, buffer, numReceived);
            } catch (Exception e) {
                Logger.Error($"Error occurred while invoking DataReceivedEvent:\n{e}");
            }
        }

        if (!DisconnectUnusedClient(dtlsServerClient) && !cancellationToken.IsCancellationRequested) {
            ClientClosedEvent?.Invoke(dtlsServerClient);
        }
    }
}
