// Modified 2026-12 in the HKMP Steam P2P fork (Steam P2P transport and co-op features). See FORK_CHANGES.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;
using Hkmp.Logging;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Connection;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;
using Hkmp.Networking.Steam;

namespace Hkmp.Networking.Server;

/// <summary>
/// Server that manages connection with clients.
/// </summary>
internal class NetServer : INetServer {
    /// <summary>
    /// The time to throttle a client after they were rejected connection in milliseconds.
    /// </summary>
    private const int ThrottleTime = 2500;

    /// <summary>
    /// The minimum time between logging exceptions while processing data in milliseconds.
    /// </summary>
    private const int ErrorLogInterval = 10000;

    /// <summary>
    /// The packet manager instance.
    /// </summary>
    private readonly PacketManager _packetManager;
    
    /// <summary>
    /// Underlying DTLS server instance.
    /// </summary>
    private readonly DtlsServer _dtlsServer;

    /// <summary>
    /// Dictionary mapping peer IDs (IP end-points or Steam IDs) to net server clients.
    /// </summary>
    private readonly ConcurrentDictionary<PeerId, NetServerClient> _clientsByPeer;

    /// <summary>
    /// Dictionary mapping client IDs to net server clients.
    /// </summary>
    private readonly ConcurrentDictionary<ushort, NetServerClient> _clientsById;

    /// <summary>
    /// Dictionary for the addresses of clients that have their connection throttled mapped to a stopwatch
    /// that keeps track of their last connection attempt. The client may use different local ports to establish
    /// connection so we only register the address (see <see cref="PeerId.Address"/>) and not the port as with
    /// established clients.
    /// </summary>
    private readonly ConcurrentDictionary<string, Stopwatch> _throttledClients;

    /// <summary>
    /// Concurrent queue that contains received data from a client ready for processing.
    /// </summary>
    private readonly ConcurrentQueue<ReceivedData> _receivedQueue;
    
    /// <summary>
    /// Wait handle for inter-thread signalling when new data is ready to be processed.
    /// </summary>
    private readonly AutoResetEvent _processingWaitHandle;

    /// <summary>
    /// Stopwatch that keeps track of when an exception while processing data was last logged.
    /// </summary>
    private readonly Stopwatch _errorStopwatch = new();

    /// <summary>
    /// The number of exceptions that were not logged since then.
    /// </summary>
    private int _numHiddenErrors;

    /// <summary>
    /// Cancellation token source for all threads of the server.
    /// </summary>
    private CancellationTokenSource _taskTokenSource;

    /// <summary>
    /// Event that is called when a client times out.
    /// </summary>
    public event Action<ushort> ClientTimeoutEvent;

    /// <summary>
    /// Event that is called when the server shuts down.
    /// </summary>
    public event Action ShutdownEvent;

    /// <summary>
    /// Event that is called when a new client wants to connect.
    /// </summary>
    public event Action<NetServerClient, ClientInfo, ServerInfo> ConnectionRequestEvent;

    /// <inheritdoc />
    public bool IsStarted { get; private set; }

    /// <summary>
    /// Whether the server should also accept connections over Steam P2P (in addition to UDP) when Steam is
    /// available. Must be set before <see cref="Start"/>.
    /// </summary>
    public bool EnableSteamP2P { get; set; }

    /// <summary>
    /// Whether direct (UDP) connections are only accepted from this computer. Used when hosting over Steam, where only
    /// the host itself connects directly, so the server is not reachable from the network.
    /// </summary>
    public bool LocalOnlyUdp { get; set; }

    /// <summary>
    /// The address clients can use to connect over Steam P2P ("steam:&lt;SteamID64&gt;"), or null if the server
    /// is not listening on Steam.
    /// </summary>
    public string SteamAddress { get; private set; }

    /// <summary>
    /// Lock for making new clients. A client that is made while the server stops would be left over, and its player would not
    /// get an answer from the next server.
    /// </summary>
    private readonly object _newClientLock = new();

    /// <summary>
    /// Whether new clients can be made, which is until the server starts to stop.
    /// </summary>
    private bool _acceptsClients;

    public NetServer(PacketManager packetManager) {
        _packetManager = packetManager;

        _dtlsServer = new DtlsServer();

        _clientsByPeer = new ConcurrentDictionary<PeerId, NetServerClient>();
        _clientsById = new ConcurrentDictionary<ushort, NetServerClient>();
        _throttledClients = new ConcurrentDictionary<string, Stopwatch>();

        _receivedQueue = new ConcurrentQueue<ReceivedData>();
        
        _processingWaitHandle = new AutoResetEvent(false);
        
        _packetManager.RegisterServerConnectionPacketHandler<ClientInfo>(
            ServerConnectionPacketId.ClientInfo, 
            OnClientInfoReceived
        );
    }

    /// <summary>
    /// Starts the server on the given port.
    /// </summary>
    /// <param name="port">The networking port.</param>
    public void Start(int port) {
        if (IsStarted) {
            Stop();
        }
        
        Logger.Info($"Starting NetServer on port {port}");

        var channels = new List<IServerChannel>();
        try {
            channels.Add(new UdpServerChannel(port, LocalOnlyUdp));

            SteamAddress = null;
            if (EnableSteamP2P) {
                if (SteamP2P.TryCreateServerChannel(out var steamChannel, out var steamError)) {
                    channels.Add(steamChannel);
                    SteamAddress = SteamP2P.LocalSteamAddress;
                    Logger.Info($"Steam P2P enabled, clients can connect using address: {SteamAddress}");
                } else {
                    Logger.Warn($"Steam P2P is not available, only accepting UDP connections: {steamError}");
                }
            }

            lock (_newClientLock) {
                _acceptsClients = true;
            }

            _dtlsServer.DataReceivedEvent += OnDataReceived;
            _dtlsServer.ClientClosedEvent += OnClientClosed;
            _dtlsServer.Start(channels);

            // Create a cancellation token source for the tasks that we are creating
            _taskTokenSource = new CancellationTokenSource();
            var token = _taskTokenSource.Token;

            // Start a thread for handling the processing of received data
            new Thread(() => StartProcessing(token)) { Name = "HKMP server processing" }.Start();

            IsStarted = true;
        } catch {
            lock (_newClientLock) {
                _acceptsClients = false;
            }

            _dtlsServer.DataReceivedEvent -= OnDataReceived;
            _dtlsServer.ClientClosedEvent -= OnClientClosed;
            _dtlsServer.Stop();

            foreach (var channel in channels) {
                try {
                    channel.Close();
                } catch (Exception e) {
                    Logger.Error($"Exception while closing channel {channel.Name}:\n{e}");
                }
            }

            SteamAddress = null;

            _taskTokenSource?.Cancel();
            _taskTokenSource?.Dispose();
            _taskTokenSource = null;

            IsStarted = false;
            throw;
        }
    }

    /// <summary>
    /// Callback method for when data is received from the DTLS server. Will enqueue the data in the queue.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client from which the data was received.</param>
    /// <param name="buffer">Byte array for the buffer of data.</param>
    /// <param name="length">The number of bytes in the array that can be read.</param>
    private void OnDataReceived(DtlsServerClient dtlsServerClient, byte[] buffer, int length) {
        _receivedQueue.Enqueue(new ReceivedData {
            DtlsServerClient = dtlsServerClient,
            Buffer = buffer,
            NumReceived = length
        });
        _processingWaitHandle.Set();
    }

    /// <summary>
    /// Callback method for when an in-use DTLS client closed its connection. Enqueues a marker so any packets
    /// received before the close are processed first.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client that closed.</param>
    private void OnClientClosed(DtlsServerClient dtlsServerClient) {
        _receivedQueue.Enqueue(new ReceivedData {
            DtlsServerClient = dtlsServerClient
        });
        _processingWaitHandle.Set();
    }

    /// <summary>
    /// Starts processing queued network data.
    /// </summary>
    /// <param name="token">The cancellation token for checking whether this task is requested to cancel.</param>
    private void StartProcessing(CancellationToken token) {
        WaitHandle[] waitHandles = [ _processingWaitHandle, token.WaitHandle ];

        while (!token.IsCancellationRequested) {
            WaitHandle.WaitAny(waitHandles);

            while (!token.IsCancellationRequested && _receivedQueue.TryDequeue(out var receivedData)) {
                try {
                    ProcessReceivedData(receivedData);
                } catch (Exception e) {
                    // Only the client that sent this should notice it
                    LogProcessingError(receivedData.DtlsServerClient.Peer, e);
                }
            }
        }
    }

    /// <summary>
    /// Process data that was received from a client.
    /// </summary>
    /// <param name="receivedData">The received data.</param>
    private void ProcessReceivedData(ReceivedData receivedData) {
        var dtlsServerClient = receivedData.DtlsServerClient;
        var peer = dtlsServerClient.Peer;

        if (receivedData.Buffer == null) {
            if (_clientsByPeer.TryGetValue(peer, out var closedClient) &&
                closedClient.DtlsClient == dtlsServerClient) {
                HandleClientTimeout(closedClient, "connection closed");
            } else {
                _dtlsServer.DisconnectClient(dtlsServerClient, false);
            }

            return;
        }

        if (_clientsByPeer.TryGetValue(peer, out var client) && client.DtlsClient != dtlsServerClient) {
            if (client.DtlsClient == null || !client.DtlsClient.DatagramTransport.IsClosed) {
                Logger.Debug($"Ignoring data of an old connection from {peer}");
                return;
            }

            HandleClientTimeout(client, "connection closed");
            client = null;
        }

        if (client == null) {
            // If the client is throttled, check their stopwatch for how long still
            if (_throttledClients.TryGetValue(peer.Address, out var clientStopwatch)) {
                if (clientStopwatch.ElapsedMilliseconds < ThrottleTime) {
                    // Ignore packets until the throttle time has passed
                    return;
                }

                // Stopwatch exceeds max throttle time so we remove the client from the dict
                _throttledClients.TryRemove(peer.Address, out _);
            }

            // The last data of a client can still be waiting after it left. A new client for that would take the place of the
            // next connection of the same player, who then gets no answer
            lock (_newClientLock) {
                if (!_acceptsClients || !_dtlsServer.TryUseClient(dtlsServerClient)) {
                    Logger.Debug($"Ignoring data of a closed connection from {peer}");
                    return;
                }

                Logger.Info(
                    $"Received packet from unknown client with address: {peer}, creating new client");

                // We didn't find a client with the given address, so we assume it is a new client
                // that wants to connect
                client = CreateNewClient(dtlsServerClient);
            }
        }

        var packets = PacketManager.HandleReceivedData(
            receivedData.Buffer,
            receivedData.NumReceived,
            ref client.LeftoverData
        );

        var processStopwatch = Stopwatch.StartNew();
        HandleClientPackets(client, packets);
        if (processStopwatch.ElapsedMilliseconds > 1000) {
            Logger.Warn(
                $"Handling packets from client {client.Id} took {processStopwatch.ElapsedMilliseconds} ms, other clients were not processed meanwhile");
        }
    }

    /// <summary>
    /// Log an exception while processing data, but not more than once every few seconds, because a client could cause it with
    /// everything that it sends.
    /// </summary>
    /// <param name="peer">The peer that sent the data.</param>
    /// <param name="exception">The exception.</param>
    private void LogProcessingError(PeerId peer, Exception exception) {
        if (_errorStopwatch.IsRunning && _errorStopwatch.ElapsedMilliseconds < ErrorLogInterval) {
            _numHiddenErrors++;
            return;
        }

        Logger.Error($"Could not process data from {peer} ({_numHiddenErrors} errors before this not shown):\n{exception}");

        _numHiddenErrors = 0;
        _errorStopwatch.Restart();
    }

    /// <summary>
    /// Create a new client and start sending UDP updates and registering the timeout event.
    /// </summary>
    /// <param name="dtlsServerClient">The DTLS server client to create the client from.</param>
    /// <returns>A new net server client instance.</returns>
    private NetServerClient CreateNewClient(DtlsServerClient dtlsServerClient) {
        var netServerClient = new NetServerClient(dtlsServerClient.DtlsTransport, _packetManager, dtlsServerClient.Peer) {
            DtlsClient = dtlsServerClient
        };
        
        netServerClient.ChunkSender.Start();

        netServerClient.ConnectionManager.ConnectionRequestEvent += OnConnectionRequest;
        netServerClient.ConnectionManager.ConnectionTimeoutEvent += () => HandleClientTimeout(netServerClient, "connection was not finished in time");
        netServerClient.ConnectionManager.StartAcceptingConnection();

        netServerClient.UpdateManager.TimeoutEvent += () => HandleClientTimeout(netServerClient, "no packets received for too long");
        netServerClient.UpdateManager.StartUpdates();

        _clientsByPeer.TryAdd(dtlsServerClient.Peer, netServerClient);
        _clientsById.TryAdd(netServerClient.Id, netServerClient);

        return netServerClient;
    }

    /// <summary>
    /// Remove the given client from the server's dictionaries if it is still registered.
    /// </summary>
    /// <param name="client">The client to remove.</param>
    /// <returns>True if this call removed the client, false if it was already removed.</returns>
    private bool TryRemoveClient(NetServerClient client) {
        var isRemoved = ((ICollection<KeyValuePair<ushort, NetServerClient>>) _clientsById).Remove(
            new KeyValuePair<ushort, NetServerClient>(client.Id, client)
        );
        if (!isRemoved) {
            return false;
        }

        ((ICollection<KeyValuePair<PeerId, NetServerClient>>) _clientsByPeer).Remove(
            new KeyValuePair<PeerId, NetServerClient>(client.Peer, client)
        );

        return true;
    }

    /// <summary>
    /// Handles the event when a client times out. Disconnects the UDP client and cleans up any references
    /// to the client.
    /// </summary>
    /// <param name="client">The client that timed out.</param>
    /// <param name="reason">Which timeout fired, for the log.</param>
    private void HandleClientTimeout(NetServerClient client, string reason) {
        if (!TryRemoveClient(client)) {
            return;
        }

        var id = client.Id;

        // Also when the client is not registered yet: its connection may already have been accepted, and then the
        // server manager has player data for it that must be removed. Clients without player data are ignored there
        ClientTimeoutEvent?.Invoke(id);

        if (client.DtlsClient?.DatagramTransport.IsClosed == true) {
            client.UpdateManager.DtlsTransport = null;
        }

        client.Disconnect();
        _dtlsServer.DisconnectClient(client.DtlsClient);

        Logger.Info($"Client {id} timed out ({reason})");
    }

    /// <summary>
    /// Handle a list of packets from a registered client.
    /// </summary>
    /// <param name="client">The registered client.</param>
    /// <param name="packets">The list of packets to handle.</param>
    private void HandleClientPackets(NetServerClient client, List<Packet.Packet> packets) {
        var id = client.Id;

        foreach (var packet in packets) {
            // Create a server update packet from the raw packet instance
            var serverUpdatePacket = new ServerUpdatePacket();
            if (!serverUpdatePacket.ReadPacket(packet)) {
                // If ReadPacket returns false, we received a malformed packet
                if (client.IsRegistered) {
                    // Since the client is registered already, we simply ignore the packet
                    continue;
                }

                // If the client is not yet registered, we log the malformed packet, and throttle the client
                Logger.Debug($"Received malformed packet from client: {client.Peer}");

                // We throttle the client, because chances are that they are using an outdated version of the
                // networking protocol, and keeping connection will potentially never time them out
                _throttledClients[client.Peer.Address] = Stopwatch.StartNew();

                continue;
            }

            client.UpdateManager.OnReceivePacket<ServerUpdatePacket, ServerUpdatePacketId>(serverUpdatePacket);

            // First process slice or slice ack data if it exists and pass it onto the chunk sender or chunk receiver
            var packetData = serverUpdatePacket.GetPacketData();
            if (packetData.TryGetValue(ServerUpdatePacketId.Slice, out var sliceData)) {
                packetData.Remove(ServerUpdatePacketId.Slice);
                client.ChunkReceiver.ProcessReceivedData((SliceData) sliceData);
            }

            if (packetData.TryGetValue(ServerUpdatePacketId.SliceAck, out var sliceAckData)) {
                packetData.Remove(ServerUpdatePacketId.SliceAck);
                client.ChunkSender.ProcessReceivedData((SliceAckData) sliceAckData);
            }
            
            // Then, if the client is registered, we let the packet manager handle the rest of the data
            if (client.IsRegistered) {
                // Let the packet manager handle the received data
                _packetManager.HandleServerUpdatePacket(id, serverUpdatePacket);
            }
        }
    }

    /// <summary>
    /// Callback method for when a connection request is received.
    /// </summary>
    /// <param name="clientId">The ID of the client.</param>
    /// <param name="clientInfo">The client info instance containing details about the client.</param>
    /// <param name="serverInfo">The server info instance that should be modified to reflect whether the client's
    /// connection is accepted or not.</param>
    private void OnConnectionRequest(ushort clientId, ClientInfo clientInfo, ServerInfo serverInfo) {
        if (!_clientsById.TryGetValue(clientId, out var client)) {
            Logger.Error($"Connection request for client without known ID: {clientId}");
            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Unknown client";

            return;
        }
        
        // Invoke the connection request event ourselves first, then check the result
        ConnectionRequestEvent?.Invoke(client, clientInfo, serverInfo);

        if (serverInfo.ConnectionResult == ServerConnectionResult.Accepted) {
            Logger.Debug($"Connection request for client ID {clientId} was accepted, registering client, then finishing connection sends");

            // Not only when the sends are finished: we can learn later than the client that it has everything, and what it sent
            // in the meantime, such as the scene that it entered, would be confirmed but lost
            client.IsRegistered = true;

            client.ConnectionManager.FinishConnection(() => {
                Logger.Debug("Connection has finished sending data");
                
                client.ConnectionManager.StopAcceptingConnection();
            });
        } else {
            Logger.Debug($"Connection request for client ID {clientId} was rejected, finishing connections sends, then throttling connection");

            client.ConnectionManager.FinishConnection(() => {
                Logger.Debug("Connection has finished sending data, disconnecting client and throttling");

                OnClientDisconnect(clientId);

                _throttledClients[client.Peer.Address] = Stopwatch.StartNew();
            });
        }
    }

    /// <summary>
    /// Callback method for when client info is received in a connection packet.
    /// </summary>
    /// <param name="clientId">The ID of the client that sent the client info.</param>
    /// <param name="clientInfo">The client info instance.</param>
    private void OnClientInfoReceived(ushort clientId, ClientInfo clientInfo) {
        if (!_clientsById.TryGetValue(clientId, out var client)) {
            Logger.Error($"ClientInfo received from client without known ID: {clientId}");
            return;
        }
        
        client.ConnectionManager.ProcessClientInfo(clientInfo);
    }

    /// <summary>
    /// Stops the server and cleans up everything.
    /// </summary>
    public void Stop() {
        Logger.Info("Stopping NetServer");

        lock (_newClientLock) {
            _acceptsClients = false;
        }
        
        // Clean up existing clients
        foreach (var client in _clientsById.Values) {
            if (TryRemoveClient(client)) {
                client.Disconnect();
            }
        }

        _clientsByPeer.Clear();
        _clientsById.Clear();
        _throttledClients.Clear();
        
        _dtlsServer.Stop();
        SteamAddress = null;
        _dtlsServer.DataReceivedEvent -= OnDataReceived;
        _dtlsServer.ClientClosedEvent -= OnClientClosed;

        IsStarted = false;

        // Request cancellation for the tasks that are still running
        _taskTokenSource?.Cancel();
        _taskTokenSource?.Dispose();
        _taskTokenSource = null;

        // Invoke the shutdown event to notify all registered parties of the shutdown
        ShutdownEvent?.Invoke();
    }

    /// <summary>
    /// Callback method for when a client disconnects from the server.
    /// </summary>
    /// <param name="id">The ID of the client.</param>
    public void OnClientDisconnect(ushort id) {
        if (!_clientsById.TryGetValue(id, out var client) || !TryRemoveClient(client)) {
            Logger.Warn($"Handling disconnect from ID {id}, but there's no matching client");
            return;
        }

        if (client.DtlsClient?.DatagramTransport.IsClosed == true) {
            client.UpdateManager.DtlsTransport = null;
        }

        client.Disconnect();
        _dtlsServer.DisconnectClient(client.DtlsClient);

        Logger.Info($"Client {id} disconnected");
    }

    /// <summary>
    /// Get the update manager for the client with the given ID.
    /// </summary>
    /// <param name="id">The ID of the client.</param>
    /// <returns>The update manager for the client, or null if there does not exist a client with the
    /// given ID.</returns>
    public ServerUpdateManager GetUpdateManagerForClient(ushort id) {
        if (!_clientsById.TryGetValue(id, out var netServerClient)) {
            return null;
        }

        return netServerClient.UpdateManager;
    }

    /// <summary>
    /// Execute a given action for the update manager of all connected clients.
    /// </summary>
    /// <param name="dataAction">The action to execute with each update manager.</param>
    public void SetDataForAllClients(Action<ServerUpdateManager> dataAction) {
        foreach (var netServerClient in _clientsById.Values) {
            dataAction(netServerClient.UpdateManager);
        }
    }

    /// <inheritdoc />
    public IServerAddonNetworkSender<TPacketId> GetNetworkSender<TPacketId>(
        ServerAddon addon
    ) where TPacketId : Enum {
        if (addon == null) {
            throw new ArgumentException("Parameter 'addon' cannot be null");
        }

        // Check whether this addon has actually requested network access through their property
        // We check this otherwise an ID has not been assigned and it can't send network data
        if (!addon.NeedsNetwork) {
            throw new InvalidOperationException("Addon has not requested network access through property");
        }

        // Check whether there already is a network sender for the given addon
        if (addon.NetworkSender != null) {
            if (!(addon.NetworkSender is IServerAddonNetworkSender<TPacketId> addonNetworkSender)) {
                throw new InvalidOperationException(
                    "Cannot request network senders with differing generic parameters");
            }

            return addonNetworkSender;
        }

        // Otherwise create one, store it and return it
        var newAddonNetworkSender = new ServerAddonNetworkSender<TPacketId>(this, addon);
        addon.NetworkSender = newAddonNetworkSender;

        return newAddonNetworkSender;
    }

    /// <inheritdoc />
    public IServerAddonNetworkReceiver<TPacketId> GetNetworkReceiver<TPacketId>(
        ServerAddon addon,
        Func<TPacketId, IPacketData> packetInstantiator
    ) where TPacketId : Enum {
        if (addon == null) {
            throw new ArgumentException("Parameter 'addon' cannot be null");
        }

        if (packetInstantiator == null) {
            throw new ArgumentException("Parameter 'packetInstantiator' cannot be null");
        }

        // Check whether this addon has actually requested network access through their property
        // We check this otherwise an ID has not been assigned and it can't send network data
        if (!addon.NeedsNetwork) {
            throw new InvalidOperationException("Addon has not requested network access through property");
        }

        if (!addon.Id.HasValue) {
            throw new InvalidOperationException("Addon has no ID assigned");
        }

        ServerAddonNetworkReceiver<TPacketId> networkReceiver = null;

        // Check whether an existing network receiver exists
        if (addon.NetworkReceiver == null) {
            networkReceiver = new ServerAddonNetworkReceiver<TPacketId>(addon, _packetManager);
            addon.NetworkReceiver = networkReceiver;
        } else if (!(addon.NetworkReceiver is IServerAddonNetworkReceiver<TPacketId>)) {
            throw new InvalidOperationException(
                "Cannot request network receivers with differing generic parameters");
        }

        // After we know that this call did not use a different generic, we can update packet info
        ServerUpdatePacket.AddonPacketInfoDict[addon.Id.Value] = new AddonPacketInfo(
            // Transform the packet instantiator function from a TPacketId as parameter to byte
            networkReceiver?.TransformPacketInstantiator(packetInstantiator),
            (byte) Enum.GetValues(typeof(TPacketId)).Length
        );

        return addon.NetworkReceiver as IServerAddonNetworkReceiver<TPacketId>;
    }
}

/// <summary>
/// Data class for storing received data from a given IP end-point.
/// </summary>
internal class ReceivedData {
    /// <summary>
    /// The DTLS server client that sent this data.
    /// </summary>
    public DtlsServerClient DtlsServerClient { get; init; }
    
    /// <summary>
    /// Byte array of the buffer containing received data.
    /// </summary>
    public byte[] Buffer { get; init; }
    
    /// <summary>
    /// The number of bytes in the buffer that were received. The rest of the buffer is empty.
    /// </summary>
    public int NumReceived { get; init; }
}
