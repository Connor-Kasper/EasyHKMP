// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Timers;
using Hkmp.Concurrency;
using Hkmp.Logging;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;
using Org.BouncyCastle.Tls;
using Timer = System.Timers.Timer;

namespace Hkmp.Networking;

/// <summary>
/// Class that manages sending the update packet. Has a simple congestion avoidance system to
/// avoid flooding the channel.
/// </summary>
internal abstract class UdpUpdateManager {
    /// <summary>
    /// The number of ack numbers from previous packets to store in the packet. 
    /// </summary>
    public const int AckSize = 64;

    /// <summary>
    /// The MTU (maximum transfer unit) to use to send packets with. If the length of a packet exceeds this, we break
    /// it up into smaller packets before sending. This ensures that we control the breaking of packets in most
    /// cases and do not rely on smaller network devices for the breaking up as this could impact performance.
    /// This size is lower than the limit for DTLS packets, since there is a slight DTLS overhead for packets.
    /// </summary>
    public const int PacketMtu = 1200;
}

/// <inheritdoc />
internal abstract class UdpUpdateManager<TOutgoing, TPacketId> : UdpUpdateManager
    where TOutgoing : UpdatePacket<TPacketId>, new()
    where TPacketId : Enum {
    /// <summary>
    /// The time in milliseconds to disconnect after not receiving any updates.
    /// </summary>
    private const int ConnectionTimeout = 12000;

    /// <summary>
    /// The number of sequence numbers to store in the received queue to construct ack fields with.
    /// </summary>
    private const int ReceiveQueueSize = AckSize;

    /// <summary>
    /// The size up to which pieces of skins are added to a packet. Steam sends packets over 1200 bytes, including what DTLS
    /// adds, in a way that holds up the ones after it.
    /// </summary>
    private const int SkinPacketSize = 1140;

    /// <summary>
    /// The number of packets with only pieces of skins that can be sent after a normal one.
    /// </summary>
    private const int MaxSkinPackets = 3;

    /// <summary>
    /// The round trip time in milliseconds over which such packets are not sent.
    /// </summary>
    private const int MaxSkinRtt = 200;

    /// <summary>
    /// How much such packets can raise the round trip time in milliseconds. It rises when the connection can't take more.
    /// </summary>
    private const int MaxSkinRttRise = 25;

    /// <summary>
    /// How often in milliseconds the round trip time is measured without such packets.
    /// </summary>
    private const int SkinPacketInterval = 5000;

    /// <summary>
    /// How long in milliseconds that takes.
    /// </summary>
    private const int SkinMeasureTime = 1000;

    /// <summary>
    /// The UDP congestion manager instance.
    /// </summary>
    private readonly UdpCongestionManager<TOutgoing, TPacketId> _udpCongestionManager;

    /// <summary>
    /// The last sent sequence number.
    /// </summary>
    private ushort _localSequence;

    /// <summary>
    /// The last received sequence number.
    /// </summary>
    private ushort _remoteSequence;

    /// <summary>
    /// Fixed-size queue containing sequence numbers that have been received.
    /// </summary>
    private readonly ConcurrentFixedSizeQueue<ushort> _receivedQueue;

    /// <summary>
    /// The sequence numbers of which the reliable data was handled, either from the packet itself or from a packet that
    /// sent it again.
    /// </summary>
    private readonly SequenceHistory _handledSequences = new();

    /// <summary>
    /// Object to lock asynchronous accesses.
    /// </summary>
    protected readonly object Lock = new object();

    /// <summary>
    /// Object that only one tick of the send timer holds at a time.
    /// </summary>
    private readonly object _sendTickLock = new object();

    /// <summary>
    /// The current instance of the update packet.
    /// </summary>
    protected TOutgoing CurrentUpdatePacket;

    /// <summary>
    /// Timer for keeping track of when to send an update packet.
    /// </summary>
    private readonly Timer _sendTimer;

    /// <summary>
    /// Timer for keeping track of the connection timing out.
    /// </summary>
    private readonly Timer _heartBeatTimer;

    /// <summary>
    /// The tick count of when the last packet was received. The timer only looks at it, because starting the timer again for
    /// every packet takes more work.
    /// </summary>
    private volatile int _lastReceiveTime;

    /// <summary>
    /// The last used send rate for the send timer. Used to check whether the interval of the timers needs to be
    /// updated.
    /// </summary>
    private int _lastSendRate;

    /// <summary>
    /// Measures the time since the round trip time was last measured without packets with only pieces of skins.
    /// </summary>
    private readonly Stopwatch _skinStopwatch = new();

    /// <summary>
    /// The round trip time without such packets, or null while it is being measured.
    /// </summary>
    private int? _rttWithoutSkins;

    /// <summary>
    /// Whether the last packet was filled with pieces of skins, so there are probably more.
    /// </summary>
    private bool _hasMoreSkinChunks;

    /// <summary>
    /// Whether this update manager is actually updating and sending packets.
    /// </summary>
    private volatile bool _isUpdating;
    
    /// <summary>
    /// The Socket instance to use to send packets.
    /// </summary>
    public DtlsTransport DtlsTransport { get; set; }

    /// <summary>
    /// The current send rate in milliseconds between sending packets.
    /// </summary>
    public int CurrentSendRate { get; set; } = UdpCongestionManager<TOutgoing, TPacketId>.HighSendRate;

    /// <summary>
    /// Moving average of round trip time (RTT) between sending and receiving a packet.
    /// </summary>
    public int AverageRtt => (int) System.Math.Round(_udpCongestionManager.AverageRtt);

    /// <summary>
    /// Function to get at most the given number of pieces of skins, for which there is room in a packet. Null if none are
    /// needed. Called while this is locked.
    /// </summary>
    public Func<int, List<SkinChunk>> SkinChunkSource { get; set; }

    /// <summary>
    /// Event that is called when the client times out.
    /// </summary>
    public event Action TimeoutEvent;

    /// <summary>
    /// Construct the update manager with a UDP socket.
    /// </summary>
    protected UdpUpdateManager() {
        _udpCongestionManager = new UdpCongestionManager<TOutgoing, TPacketId>(this);

        _receivedQueue = new ConcurrentFixedSizeQueue<ushort>(ReceiveQueueSize);

        CurrentUpdatePacket = new TOutgoing();

        // Construct the timers with correct intervals and register the Elapsed events
        _sendTimer = new Timer {
            AutoReset = true,
            Interval = CurrentSendRate
        };
        _sendTimer.Elapsed += OnSendTimerElapsed;

        _heartBeatTimer = new Timer {
            AutoReset = false,
            Interval = ConnectionTimeout
        };
        _heartBeatTimer.Elapsed += OnHeartBeatTimerElapsed;
    }

    /// <summary>
    /// Forget everything about the previous connection. The other side of a new connection starts with its first sequence
    /// number again, so its data would otherwise look as if it was received already.
    /// </summary>
    public void Reset() {
        lock (Lock) {
            _localSequence = 0;
            _remoteSequence = 0;
            _receivedQueue.Clear();
            _handledSequences.Clear();
            _udpCongestionManager.Reset();

            CurrentUpdatePacket = new TOutgoing();
        }
    }

    /// <summary>
    /// Start the update manager. This will start the send and heartbeat timers, which will respectively trigger
    /// sending update packets and trigger on connection timing out.
    /// </summary>
    public void StartUpdates() {
        _lastSendRate = CurrentSendRate;
        _lastReceiveTime = Environment.TickCount;
        _isUpdating = true;

        _sendTimer.Start();
        _heartBeatTimer.Interval = ConnectionTimeout;
        _heartBeatTimer.Start();
    }

    /// <summary>
    /// Stop sending the periodic UDP update packets after sending the current one.
    /// </summary>
    public void StopUpdates() {
        if (!_isUpdating) {
            return;
        }

        _isUpdating = false;
        
        Logger.Debug("Stopping UDP updates, sending last packet");
        
        // Send the last packet
        CreateAndSendUpdatePacket();

        _sendTimer.Stop();
        _heartBeatTimer.Stop();
    }

    /// <summary>
    /// Callback method for when a packet is received.
    /// </summary>
    /// <param name="packet"></param>
    /// <typeparam name="TIncoming"></typeparam>
    /// <typeparam name="TOtherPacketId"></typeparam>
    public void OnReceivePacket<TIncoming, TOtherPacketId>(TIncoming packet)
        where TIncoming : UpdatePacket<TOtherPacketId>
        where TOtherPacketId : Enum {
        _udpCongestionManager.OnReceivePackets<TIncoming, TOtherPacketId>(packet);

        // Get the sequence number from the packet and add it to the receive queue
        var sequence = packet.Sequence;
        _receivedQueue.Enqueue(sequence);

        // Instruct the packet to drop all reliable data that was received already
        packet.DropDuplicateData(_handledSequences);

        // Update the latest remote sequence number if applicable
        if (IsSequenceGreaterThan(sequence, _remoteSequence)) {
            _remoteSequence = sequence;
        }

        // We have received a packet, so the connection is alive
        _lastReceiveTime = Environment.TickCount;
    }

    /// <summary>
    /// Create and send the current update packet.
    /// </summary>
    private void CreateAndSendUpdatePacket() {
        if (DtlsTransport == null) {
            return;
        }

        var packet = new Packet.Packet();
        TOutgoing updatePacket;

        lock (Lock) {
            CurrentUpdatePacket.Sequence = _localSequence;
            CurrentUpdatePacket.Ack = _remoteSequence;

            // Fill the ack field according to which packets have been acknowledged
            var receivedQueue = _receivedQueue.GetCopy();

            for (ushort i = 0; i < AckSize; i++) {
                var pastSequence = (ushort) (_remoteSequence - i - 1);

                // Set the value in the array to whether we have this sequence number in our receive queue
                CurrentUpdatePacket.AckField[i] = receivedQueue.Contains(pastSequence);
            }

            try {
                CurrentUpdatePacket.CreatePacket(packet);
                _hasMoreSkinChunks = false;
                packet = AddSkinChunks(packet);
            } catch (Exception e) {
                Logger.Error($"An error occurred while trying to create packet:\n{e}");

                // It would fail again every time, so nothing would be sent anymore
                CurrentUpdatePacket = new TOutgoing();
                return;
            }

            // Reset the packet by creating a new instance,
            // but keep the original instance for reliability data re-sending
            updatePacket = CurrentUpdatePacket;
            CurrentUpdatePacket = new TOutgoing();

            // Still in the lock, because this can run on two threads at once (an overlapping timer tick, or the last
            // packet from StopUpdates). Two packets with the same sequence would make the other side drop the reliable
            // data of one of them, and one ack would count for both, so it would never be sent again.
            _udpCongestionManager.OnSendPacket(_localSequence, updatePacket);

            // Increase (and potentially wrap) the current local sequence number
            _localSequence++;
        }

        // Check if the packet exceeds (usual) MTU and break it up if so
        if (packet.Length > PacketMtu) {
            // Get the original packet's bytes as an array
            var byteArray= packet.ToArray();
            
            // Keep track of the index in the original array for copying
            var index = 0;
            // While we have not reached the end of the original array yet with the index
            while (index < byteArray.Length) {
                // Take the minimum of what's left to copy in the original array and the max MTU
                var length = System.Math.Min(byteArray.Length - index, PacketMtu);
                // Create a new array that is this calculated length
                var newBytes = new byte[length];
                // Copy over the length of bytes starting from index into the new array
                Array.Copy(byteArray, index, newBytes, 0, length);

                SendPacket(new Packet.Packet(newBytes));

                index += length;
            }

            return;
        }
        
        SendPacket(packet);
    }

    /// <summary>
    /// Fill the rest of a packet with pieces of skins, so everything else goes first.
    /// </summary>
    /// <param name="packet">The packet with everything else.</param>
    /// <returns>The packet to send.</returns>
    private Packet.Packet AddSkinChunks(Packet.Packet packet) {
        var room = (SkinPacketSize - packet.Length - sizeof(ushort)) / SkinChunk.PacketSize;
        if (room <= 0 || SkinChunkSource == null) {
            return packet;
        }

        var chunks = SkinChunkSource.Invoke(room);
        if (chunks.Count == 0) {
            return packet;
        }

        _hasMoreSkinChunks = chunks.Count == room;

        var collection = new PacketDataCollection<SkinChunk>();
        foreach (var chunk in chunks) {
            collection.DataInstances.Add(chunk);
        }

        SetSkinChunks(collection);

        packet = new Packet.Packet();
        CurrentUpdatePacket.CreatePacket(packet);
        return packet;
    }

    /// <summary>
    /// Set pieces of skins in the current packet.
    /// </summary>
    /// <param name="chunks">The pieces.</param>
    protected abstract void SetSkinChunks(PacketDataCollection<SkinChunk> chunks);

    /// <summary>
    /// Callback method for when the send timer elapses. Will create and send a new update packet and update the
    /// timer interval in case the send rate changes.
    /// </summary>
    private void OnSendTimerElapsed(object sender, ElapsedEventArgs elapsedEventArgs) {
        // The timer doesn't wait for the previous tick, so skip this one if that is still sending
        if (!Monitor.TryEnter(_sendTickLock)) {
            return;
        }

        try {
            CreateAndSendUpdatePacket();

            for (var i = 0; i < MaxSkinPackets && _hasMoreSkinChunks && CanSendSkinPacket(); i++) {
                CreateAndSendUpdatePacket();
            }

            if (_lastSendRate != CurrentSendRate) {
                _sendTimer.Interval = CurrentSendRate;
                _lastSendRate = CurrentSendRate;
            }
        } finally {
            Monitor.Exit(_sendTickLock);
        }
    }

    /// <summary>
    /// Whether the connection easily takes more packets, which are then used for sending skins faster.
    /// </summary>
    private bool CanSendSkinPacket() {
        if (!_skinStopwatch.IsRunning || _skinStopwatch.ElapsedMilliseconds > SkinPacketInterval) {
            _skinStopwatch.Restart();
            _rttWithoutSkins = null;
        }

        if (_skinStopwatch.ElapsedMilliseconds < SkinMeasureTime) {
            return false;
        }

        _rttWithoutSkins ??= AverageRtt;
        return AverageRtt <= System.Math.Min(MaxSkinRtt, _rttWithoutSkins.Value + MaxSkinRttRise);
    }

    /// <summary>
    /// Callback method for when the heart beat timer elapses. Will invoke the timeout event.
    /// </summary>
    private void OnHeartBeatTimerElapsed(object sender, ElapsedEventArgs elapsedEventArgs) {
        if (!_isUpdating) {
            return;
        }

        // If something was received in the meantime, look again when that would be too long ago
        var remaining = ConnectionTimeout - unchecked(Environment.TickCount - _lastReceiveTime);
        if (remaining > 0) {
            _heartBeatTimer.Interval = remaining;
            _heartBeatTimer.Start();
            return;
        }

        // Nothing was received for the connection timeout value, so we call the timeout event
        TimeoutEvent?.Invoke();
    }

    /// <summary>
    /// Check whether the first given sequence number is greater than the second given sequence number.
    /// Accounts for sequence number wrap-around, by inverse comparison if differences are larger than half
    /// of the sequence number space.
    /// </summary>
    /// <param name="sequence1">The first sequence number to compare.</param>
    /// <param name="sequence2">The second sequence number to compare.</param>
    /// <returns>True if the first sequence number is greater than the second sequence number.</returns>
    private bool IsSequenceGreaterThan(ushort sequence1, ushort sequence2) {
        return sequence1 > sequence2 && sequence1 - sequence2 <= 32768
               || sequence1 < sequence2 && sequence2 - sequence1 > 32768;
    }

    /// <summary>
    /// Resend the given packet that was (supposedly) lost by adding data that needs to be reliable to the
    /// current update packet.
    /// </summary>
    /// <param name="lostPacket">The packet instance that was lost.</param>
    public abstract void ResendReliableData(TOutgoing lostPacket);

    /// <summary>
    /// Send the given packet over the corresponding medium.
    /// </summary>
    /// <param name="packet">The raw packet instance.</param>
    private void SendPacket(Packet.Packet packet) {
        var buffer = packet.ToArray();
        
        DtlsTransport?.Send(buffer, 0, buffer.Length);
    }

    /// <summary>
    /// The IDs of the addons that the other side has too, or null if it has all of them. Data of others is not sent.
    /// </summary>
    public HashSet<byte> AddonIds { get; set; }

    /// <summary>
    /// Either get or create an AddonPacketData instance for the given addon.
    /// </summary>
    /// <param name="addonId">The ID of the addon.</param>
    /// <param name="packetIdSize">The size of the packet ID size.</param>
    /// <returns>The instance of AddonPacketData already in the packet or a new one if no such instance
    /// exists</returns>
    private AddonPacketData GetOrCreateAddonPacketData(byte addonId, byte packetIdSize) {
        lock (Lock) {
            if (!CurrentUpdatePacket.TryGetSendingAddonPacketData(
                    addonId,
                    out var addonPacketData
                )) {
                addonPacketData = new AddonPacketData(packetIdSize);
                CurrentUpdatePacket.SetSendingAddonPacketData(addonId, addonPacketData);
            }

            return addonPacketData;
        }
    }

    /// <summary>
    /// Set (non-collection) addon data to be networked for the addon with the given ID.
    /// </summary>
    /// <param name="addonId">The ID of the addon.</param>
    /// <param name="packetId">The ID of the packet data.</param>
    /// <param name="packetIdSize">The size of the packet ID space.</param>
    /// <param name="packetData">The packet data to send.</param>
    public void SetAddonData(
        byte addonId,
        byte packetId,
        byte packetIdSize,
        IPacketData packetData
    ) {
        lock (Lock) {
            if (AddonIds?.Contains(addonId) == false) {
                return;
            }

            var addonPacketData = GetOrCreateAddonPacketData(addonId, packetIdSize);

            addonPacketData.PacketData[packetId] = packetData;
        }
    }

    /// <summary>
    /// Set addon data as a collection to be networked for the addon with the given ID.
    /// </summary>
    /// <param name="addonId">The ID of the addon.</param>
    /// <param name="packetId">The ID of the packet data.</param>
    /// <param name="packetIdSize">The size of the packet ID space.</param>
    /// <param name="packetData">The packet data to send.</param>
    /// <typeparam name="TPacketData">The type of the packet data in the collection.</typeparam>
    /// <exception cref="InvalidOperationException">Thrown if the packet data could not be added.</exception>
    public void SetAddonDataAsCollection<TPacketData>(
        byte addonId,
        byte packetId,
        byte packetIdSize,
        TPacketData packetData
    ) where TPacketData : IPacketData, new() {
        lock (Lock) {
            if (AddonIds?.Contains(addonId) == false) {
                return;
            }

            // Obtain the AddonPacketData object from the packet
            var addonPacketData = GetOrCreateAddonPacketData(addonId, packetIdSize);

            // Check whether there is already data associated with the given packet ID
            // If not, we create a new instance of PacketDataCollection and add it for that ID
            if (!addonPacketData.PacketData.TryGetValue(packetId, out var existingPacketData)) {
                existingPacketData = new PacketDataCollection<TPacketData>();
                addonPacketData.PacketData[packetId] = existingPacketData;
            }

            // Make sure that the existing packet data is a data collection and throw an exception if not
            if (!(existingPacketData is RawPacketDataCollection existingDataCollection)) {
                throw new InvalidOperationException("Could not add addon data with existing non-collection data");
            }

            // Based on whether the given packet data is a collection or not, we correctly add it to the
            // new or existing collection
            if (packetData is RawPacketDataCollection packetDataAsCollection) {
                existingDataCollection.DataInstances.AddRange(packetDataAsCollection.DataInstances);
            } else {
                existingDataCollection.DataInstances.Add(packetData);
            }
        }
    }
}
