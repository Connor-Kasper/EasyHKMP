// Modified 2026-12 in the HKMP Steam P2P fork (Steam P2P transport and co-op features). See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Hkmp.Logging;
using Hkmp.Networking.Steam;
using Hkmp.Networking.Chunk;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;
using Hkmp.Util;

namespace Hkmp.Networking.Client;

/// <summary>
/// The networking client that manages the UDP client for sending and receiving data. This only
/// manages client side networking, e.g. sending to and receiving from the server.
/// </summary>
internal class NetClient : INetClient {
    /// <summary>
    /// The time in milliseconds to wait for the answer of the server after cancelling, to leave it properly.
    /// </summary>
    private const int CancelWaitTime = 1000;

    /// <summary>
    /// The time in milliseconds between being let in by the server and leaving it, if the player cancelled in the meantime.
    /// The server only listens to that once it knows that its answer arrived.
    /// </summary>
    private const int LeaveWaitTime = 500;

    /// <summary>
    /// The packet manager instance.
    /// </summary>
    private readonly PacketManager _packetManager;

    /// <summary>
    /// The client update manager for this net client.
    /// </summary>
    public ClientUpdateManager UpdateManager { get; }

    /// <summary>
    /// Event that is called when the client connects to a server.
    /// </summary>
    public event Action<ServerInfo> ConnectEvent;

    /// <summary>
    /// Event that is called when the client fails to connect to a server.
    /// </summary>
    public event Action<ConnectionFailedResult> ConnectFailedEvent;

    /// <summary>
    /// Event that is called when the client disconnects from a server.
    /// </summary>
    public event Action DisconnectEvent;

    /// <summary>
    /// Event that is called when the client times out from a connection.
    /// </summary>
    public event Action TimeoutEvent;

    /// <summary>
    /// The connection status of the client.
    /// </summary>
    public ClientConnectionStatus ConnectionStatus { get; private set; } = ClientConnectionStatus.NotConnected;

    /// <inheritdoc />
    public bool IsConnected => ConnectionStatus == ClientConnectionStatus.Connected;

    /// <summary>
    /// The DTLS client instance for handling DTLS connections.
    /// </summary>
    private readonly DtlsClient _dtlsClient;

    /// <summary>
    /// Chunk sender instance for sending large amounts of data.
    /// </summary>
    private readonly ClientChunkSender _chunkSender;
    /// <summary>
    /// Chunk receiver instance for receiving large amounts of data.
    /// </summary>
    private readonly ClientChunkReceiver _chunkReceiver;

    /// <summary>
    /// The client connection manager responsible for handling sending and receiving connection data.
    /// </summary>
    private readonly ClientConnectionManager _connectionManager;

    /// <summary>
    /// Byte array containing received data that was not included in a packet object yet.
    /// </summary>
    private byte[] _leftoverData;

    /// <summary>
    /// Update packets that arrived while we were still connecting. The server does not send their data again, so they are
    /// handled once we are connected.
    /// </summary>
    private readonly List<ClientUpdatePacket> _earlyPackets = [];

    /// <summary>
    /// The current attempt to connect, or null if we are connected or not connecting.
    /// </summary>
    private volatile ConnectAttempt _attempt;

    /// <summary>
    /// Starts the next attempt to connect once the current one ended, or null if there is no next one.
    /// </summary>
    private Action _startNextAttempt;

    /// <summary>
    /// Construct the net client with the given packet manager.
    /// </summary>
    /// <param name="packetManager">The packet manager instance.</param>
    public NetClient(PacketManager packetManager) {
        _packetManager = packetManager;

        _dtlsClient = new DtlsClient();

        UpdateManager = new ClientUpdateManager();

        _chunkSender = new ClientChunkSender(UpdateManager);
        _chunkReceiver = new ClientChunkReceiver(UpdateManager);
        _connectionManager = new ClientConnectionManager(_packetManager, _chunkSender, _chunkReceiver);

        _dtlsClient.DataReceivedEvent += OnReceiveData;
        _connectionManager.ServerInfoReceivedEvent += OnServerInfoReceived;
    }
    
    /// <summary>
    /// Starts establishing a connection with the given host on the given port.
    /// </summary>
    /// <param name="address">The address of the host to connect to.</param>
    /// <param name="port">The port of the host to connect to.</param>
    /// <param name="username">The username of the client.</param>
    /// <param name="authKey">The auth key of the client.</param>
    /// <param name="addonData">A list of addon data that the client has.</param>
    public void Connect(
        string address,
        int port,
        string username,
        string authKey,
        List<AddonData> addonData
    ) {
        // Pick the transport: "steam:<SteamID64>" connects over Steam P2P (port is ignored), anything else over UDP
        ClientDatagramTransport transport;
        if (PeerId.TryParseSteamAddress(address, out var hostSteamId, out var joinPin)) {
            if (!SteamP2P.TryCreateClientTransport(hostSteamId, out transport, out var steamError)) {
                Logger.Error($"Cannot connect over Steam P2P: {steamError}");

                _attempt = new ConnectAttempt(null);
                HandleConnectFailed(_attempt, new ConnectionFailedMessageResult {
                    Reason = ConnectionFailedReason.Other,
                    Message = steamError
                });
                return;
            }
        } else {
            (address, joinPin) = PeerId.SplitDirectAddress(address);
            transport = new UdpClientDatagramTransport(address, port);
        }

        StartAttempt(transport, username, authKey, addonData, joinPin);
    }

    /// <summary>
    /// Start to connect over the given transport. If we are connecting already, that is cancelled and ends first, because all
    /// attempts use the same objects.
    /// </summary>
    /// <param name="transport">The transport.</param>
    /// <param name="username">The username of the client.</param>
    /// <param name="authKey">The auth key of the client.</param>
    /// <param name="addonData">A list of addon data that the client has.</param>
    /// <param name="joinPin">The PIN of the game, or 0 if it is not known.</param>
    private void StartAttempt(
        ClientDatagramTransport transport,
        string username,
        string authKey,
        List<AddonData> addonData,
        uint joinPin
    ) {
        if (_attempt != null) {
            CancelConnect();
            _startNextAttempt = () => StartAttempt(transport, username, authKey, addonData, joinPin);
            return;
        }

        ConnectionStatus = ClientConnectionStatus.Connecting;
        _leftoverData = null;
        lock (_earlyPackets) {
            _earlyPackets.Clear();
        }

        var attempt = new ConnectAttempt(transport);
        _attempt = attempt;

        // Start a new thread for establishing the connection, otherwise Unity will hang
        new Thread(() => {
            try {
                _dtlsClient.Connect(transport);

                UpdateManager.Reset();
                UpdateManager.DtlsTransport = _dtlsClient.DtlsTransport;
                // During the connection process we register the connection failed callback if we time out
                UpdateManager.TimeoutEvent += OnConnectTimedOut;

                UpdateManager.StartUpdates();

                Logger.Debug("Starting connection with connection manager");
                _chunkSender.Start();
                _connectionManager.StartConnection(username, authKey, addonData, joinPin);
            } catch (ConnectionFailedException e) {
                Logger.Info(e.Message);

                HandleConnectFailed(attempt, new ConnectionFailedResult {
                    Reason = e.Reason
                });
            } catch (SocketException e) {
                Logger.Error($"Failed to connect due to SocketException:\n{e}");

                HandleConnectFailed(attempt, new ConnectionFailedResult {
                    Reason = ConnectionFailedReason.SocketException
                });
            } catch (IOException e) {
                Logger.Error($"Failed to connect due to IOException:\n{e}");

                HandleConnectFailed(attempt, new ConnectionFailedResult {
                    Reason = ConnectionFailedReason.IOException
                });
            } catch (Exception e) {
                // Without this, the menu would wait forever
                Logger.Error($"Failed to connect due to unexpected exception:\n{e}");

                HandleConnectFailed(attempt, new ConnectionFailedResult {
                    Reason = ConnectionFailedReason.IOException
                });
            }
        }).Start();
    }

    /// <summary>
    /// Stop connecting, if we are not connected yet. The <see cref="ConnectFailedEvent"/> is called once it stopped.
    /// </summary>
    public void CancelConnect() {
        _startNextAttempt = null;

        var attempt = _attempt;
        if (attempt == null || attempt.IsCancelled) {
            return;
        }

        Logger.Info("Connecting was cancelled");

        if (attempt.Cancel()) {
            return;
        }

        // The server was reached and is about to answer. If it lets us in, we say goodbye, otherwise it would have to notice
        // by itself that we are gone.
        Task.Delay(CancelWaitTime).ContinueWith(_ => {
            if (!attempt.IsLeaving) {
                HandleConnectCancelled(attempt);
            }
        });
    }

    /// <summary>
    /// Leave the server again, because the player cancelled before it let us in.
    /// </summary>
    /// <param name="attempt">The attempt that was cancelled.</param>
    private void LeaveAfterCancel(ConnectAttempt attempt) {
        Logger.Info("Leaving the server again, because connecting was cancelled");

        attempt.IsLeaving = true;
        ConnectionStatus = ClientConnectionStatus.Connecting;

        Task.Delay(LeaveWaitTime).ContinueWith(_ => {
            if (_attempt == attempt) {
                UpdateManager.SetPlayerDisconnect();
                HandleConnectCancelled(attempt);
            }
        });
    }

    /// <summary>
    /// Disconnect from the current server.
    /// </summary>
    public void Disconnect() {
        _attempt = null;

        UpdateManager.StopUpdates();
        UpdateManager.TimeoutEvent -= OnConnectTimedOut;
        UpdateManager.TimeoutEvent -= OnUpdateTimedOut;
        
        _chunkSender.Stop();
        _chunkReceiver.Reset();
        
        _dtlsClient.Disconnect();

        ConnectionStatus = ClientConnectionStatus.NotConnected;

        // Clear all client addon packet handlers, because their IDs become invalid
        _packetManager.ClearClientAddonUpdatePacketHandlers();

        // Invoke callback if it exists
        DisconnectEvent?.Invoke();
    }

    /// <summary>
    /// Callback method for when the DTLS client receives data. This will update the update manager that we have
    /// received data, handle packet creation from raw data, handle login responses, and forward received packets to
    /// the packet manager.
    /// </summary>
    /// <param name="buffer">Byte array containing the received bytes.</param>
    /// <param name="length">The number of bytes in the <paramref name="buffer"/>.</param>
    private void OnReceiveData(byte[] buffer, int length) {
        if (ConnectionStatus == ClientConnectionStatus.NotConnected) {
            Logger.Error("Client is not connected to a server, but received data, ignoring");
            return;
        }
        
        var packets = PacketManager.HandleReceivedData(buffer, length, ref _leftoverData);
        
        foreach (var packet in packets) {
            // Create a ClientUpdatePacket from the raw packet instance,
            // and read the values into it
            var clientUpdatePacket = new ClientUpdatePacket();
            if (!clientUpdatePacket.ReadPacket(packet)) {
                // If ReadPacket returns false, we received a malformed packet, which we simply ignore for now
                continue;
            }

            UpdateManager.OnReceivePacket<ClientUpdatePacket, ClientUpdatePacketId>(clientUpdatePacket);

            // First check for slice or slice ack data and handle it separately by passing it onto either the chunk 
            // sender or chunk receiver
            var packetData = clientUpdatePacket.GetPacketData();
            if (packetData.TryGetValue(ClientUpdatePacketId.Slice, out var sliceData)) {
                packetData.Remove(ClientUpdatePacketId.Slice);
                _chunkReceiver.ProcessReceivedData((SliceData) sliceData);
            }

            if (packetData.TryGetValue(ClientUpdatePacketId.SliceAck, out var sliceAckData)) {
                packetData.Remove(ClientUpdatePacketId.SliceAck);
                _chunkSender.ProcessReceivedData((SliceAckData) sliceAckData);
            }

            // Then, if we are already connected to a server, we let the packet manager handle the rest of the packet
            // data
            lock (_earlyPackets) {
                if (ConnectionStatus == ClientConnectionStatus.Connected) {
                    _packetManager.HandleClientUpdatePacket(clientUpdatePacket);
                } else if (packetData.Count > 0 || clientUpdatePacket.GetAddonPacketData().Count > 0) {
                    _earlyPackets.Add(clientUpdatePacket);
                }
            }
        }
    }
    
    private void OnServerInfoReceived(ServerInfo serverInfo) {
        var attempt = _attempt;
        if (attempt == null) {
            return;
        }

        if (serverInfo.ConnectionResult == ServerConnectionResult.Accepted) {
            Logger.Debug("Connection to server accepted");

            if (attempt.IsCancelled) {
                LeaveAfterCancel(attempt);
                return;
            }
            
            // De-register the "connect failed" and register the actual timeout handler if we time out
            UpdateManager.TimeoutEvent -= OnConnectTimedOut;
            UpdateManager.TimeoutEvent += OnUpdateTimedOut;

            // Data is received on another thread. The main thread has to handle the connection before any of it
            lock (_earlyPackets) {
                ConnectionStatus = ClientConnectionStatus.Connected;

                // Invoke callback if it exists on the main thread of Unity
                ThreadUtil.RunActionOnMainThread(() => {
                    if (_attempt != attempt) {
                        return;
                    }

                    // The player can still cancel until now, because that happens on the main thread too
                    if (attempt.IsCancelled) {
                        LeaveAfterCancel(attempt);
                        return;
                    }

                    _attempt = null;
                    ConnectEvent?.Invoke(serverInfo);
                });

                foreach (var packet in _earlyPackets) {
                    _packetManager.HandleClientUpdatePacket(packet);
                }

                _earlyPackets.Clear();
            }

            return;
        }

        ConnectionFailedResult result;

        if (serverInfo.ConnectionResult == ServerConnectionResult.InvalidAddons) {
            Logger.Debug("Connection to server failed due to invalid addons");
            
            result = new ConnectionInvalidAddonsResult {
                Reason = ConnectionFailedReason.InvalidAddons,
                AddonData = serverInfo.AddonData
            };
        } else if (serverInfo.ConnectionResult == ServerConnectionResult.RejectedOther) {
            Logger.Debug($"Connection to server failed, message: {serverInfo.ConnectionRejectedMessage}");

            result = new ConnectionFailedMessageResult {
                Reason = ConnectionFailedReason.Other,
                Message = serverInfo.ConnectionRejectedMessage
            };
        } else {
            throw new NotImplementedException("Unknown connection result in server info");
        }
        
        // Fully clean up the connection, so the player can try again right away (for example with another code)
        HandleConnectFailed(attempt, result);
    }

    /// <summary>
    /// Callback method for when the server does not answer anymore while connecting.
    /// </summary>
    private void OnConnectTimedOut() {
        var attempt = _attempt;
        if (attempt == null) {
            return;
        }

        HandleConnectFailed(attempt, new ConnectionFailedResult {
            Reason = attempt.Transport.GetTimeoutReason()
        });
    }

    /// <summary>
    /// Callback method for when the client times out while connected.
    /// </summary>
    private void OnUpdateTimedOut() {
        ThreadUtil.RunActionOnMainThread(() => { TimeoutEvent?.Invoke(); });
    }

    /// <summary>
    /// Handles a failed connection with the given result.
    /// </summary>
    /// <param name="attempt">The attempt that failed.</param>
    /// <param name="result">The result of it.</param>
    private void HandleConnectFailed(ConnectAttempt attempt, ConnectionFailedResult result) {
        // This can be called from networking threads, while the handlers change the UI
        ThreadUtil.RunActionOnMainThread(() => {
            if (_attempt != attempt) {
                // It is over already
                return;
            }

            if (attempt.IsCancelled) {
                result = new ConnectionFailedResult {
                    Reason = ConnectionFailedReason.Cancelled
                };
            }

            Disconnect();

            var startNextAttempt = _startNextAttempt;
            if (startNextAttempt != null) {
                _startNextAttempt = null;
                startNextAttempt();
                return;
            }

            ConnectFailedEvent?.Invoke(result);
        });
    }

    /// <summary>
    /// Handles an attempt that ended because the player cancelled it.
    /// </summary>
    /// <param name="attempt">The attempt.</param>
    private void HandleConnectCancelled(ConnectAttempt attempt) => HandleConnectFailed(attempt, new ConnectionFailedResult {
        Reason = ConnectionFailedReason.Cancelled
    });

    /// <inheritdoc />
    public IClientAddonNetworkSender<TPacketId> GetNetworkSender<TPacketId>(
        ClientAddon addon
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
            if (!(addon.NetworkSender is IClientAddonNetworkSender<TPacketId> addonNetworkSender)) {
                throw new InvalidOperationException(
                    "Cannot request network senders with differing generic parameters");
            }

            return addonNetworkSender;
        }

        // Otherwise create one, store it and return it
        var newAddonNetworkSender = new ClientAddonNetworkSender<TPacketId>(this, addon);
        addon.NetworkSender = newAddonNetworkSender;

        return newAddonNetworkSender;
    }

    /// <inheritdoc />
    public IClientAddonNetworkReceiver<TPacketId> GetNetworkReceiver<TPacketId>(
        ClientAddon addon,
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

        ClientAddonNetworkReceiver<TPacketId> networkReceiver = null;

        // Check whether an existing network receiver exists
        if (addon.NetworkReceiver == null) {
            networkReceiver = new ClientAddonNetworkReceiver<TPacketId>(addon, _packetManager);
            addon.NetworkReceiver = networkReceiver;
        } else if (!(addon.NetworkReceiver is IClientAddonNetworkReceiver<TPacketId>)) {
            throw new InvalidOperationException(
                "Cannot request network receivers with differing generic parameters");
        }

        networkReceiver?.AssignAddonPacketInfo(packetInstantiator);

        return addon.NetworkReceiver as IClientAddonNetworkReceiver<TPacketId>;
    }
}
