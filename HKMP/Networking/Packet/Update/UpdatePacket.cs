// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Logging;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Networking.Packet.Update;

/// <summary>
/// Abstract base class for the update packet.
/// </summary>
/// <typeparam name="TPacketId"></typeparam>
internal abstract class UpdatePacket<TPacketId> : BasePacket<TPacketId> where TPacketId : Enum {
    /// <summary>
    /// The sequence number of this packet.
    /// </summary>
    public ushort Sequence { get; set; }

    /// <summary>
    /// The acknowledgement number of this packet.
    /// </summary>
    public ushort Ack { get; set; }

    /// <summary>
    /// An array containing booleans that indicate whether sequence number (Ack - x) is also acknowledged
    /// for the x-th value in the array.
    /// </summary>
    public bool[] AckField { get; private set; }
    
    /// <summary>
    /// Resend packet data indexed by sequence number it originates from.
    /// </summary>
    protected readonly Dictionary<ushort, Dictionary<TPacketId, IPacketData>> ResendPacketData;
    
    /// <summary>
    /// Resend addon packet data indexed by sequence number it originates from.
    /// </summary>
    protected readonly Dictionary<ushort, Dictionary<byte, AddonPacketData>> ResendAddonPacketData;
    
    protected UpdatePacket() {
        AckField = new bool[UdpUpdateManager.AckSize];
        
        ResendPacketData = new Dictionary<ushort, Dictionary<TPacketId, IPacketData>>();
        ResendAddonPacketData = new Dictionary<ushort, Dictionary<byte, AddonPacketData>>();
    }
    
    /// <summary>
    /// Write header info into the given packet (sequence number, acknowledgement number and ack field).
    /// </summary>
    /// <param name="packet">The packet to write the header info into.</param>
    private void WriteHeaders(Packet packet) {
        packet.Write(Sequence);
        packet.Write(Ack);

        ulong ackFieldInt = 0;
        ulong currentFieldValue = 1;
        for (var i = 0; i < UdpUpdateManager.AckSize; i++) {
            if (AckField[i]) {
                ackFieldInt |= currentFieldValue;
            }

            currentFieldValue *= 2;
        }

        packet.Write(ackFieldInt);
    }

    /// <summary>
    /// Read header info from the given packet (sequence number, acknowledgement number and ack field).
    /// </summary>
    /// <param name="packet">The packet to read header info from.</param>
    private void ReadHeaders(Packet packet) {
        Sequence = packet.ReadUShort();
        Ack = packet.ReadUShort();

        // Initialize the AckField array
        AckField = new bool[UdpUpdateManager.AckSize];

        var ackFieldInt = packet.ReadULong();
        ulong currentFieldValue = 1;
        for (var i = 0; i < UdpUpdateManager.AckSize; i++) {
            AckField[i] = (ackFieldInt & currentFieldValue) != 0;

            currentFieldValue *= 2;
        }
    }

    /// <inheritdoc />
    public override void CreatePacket(Packet packet) {
        WriteHeaders(packet);
        
        base.CreatePacket(packet);
        
        // Put the length of the resend data as an ushort in the packet
        var resendLength = (ushort) ResendPacketData.Count;
        if (ResendPacketData.Count > ushort.MaxValue) {
            resendLength = ushort.MaxValue;

            Logger.Error("Length of resend packet data dictionary does not fit in ushort");
        }

        packet.Write(resendLength);

        // Add each entry of lost data to resend to the packet
        foreach (var seqPacketDataPair in ResendPacketData) {
            var seq = seqPacketDataPair.Key;
            var packetData = seqPacketDataPair.Value;

            // Make sure to not put more resend data in the packet than we specified
            if (resendLength-- == 0) {
                break;
            }

            // First write the sequence number it belongs to
            packet.Write(seq);

            // Then write the reliable packet data and note that this packet now contains reliable data
            WritePacketData(packet, packetData);
            ContainsReliableData = true;
        }
        
        // Put the length of the addon resend data as an ushort in the packet
        resendLength = (ushort) ResendAddonPacketData.Count;
        if (ResendAddonPacketData.Count > ushort.MaxValue) {
            resendLength = ushort.MaxValue;

            Logger.Error("Length of addon resend packet data dictionary does not fit in ushort");
        }

        packet.Write(resendLength);

        // Add each entry of lost addon data to resend to the packet
        foreach (var seqAddonDictPair in ResendAddonPacketData) {
            var seq = seqAddonDictPair.Key;
            var addonDataDict = seqAddonDictPair.Value;

            // Make sure to not put more resend data in the packet than we specified
            if (resendLength-- == 0) {
                break;
            }

            // First write the sequence number it belongs to
            packet.Write(seq);

            // Then write the reliable addon data for all addons and note that this packet
            // now contains reliable data
            WriteAddonDataDict(packet, addonDataDict);
            ContainsReliableData = true;
        }
        
        packet.WriteLength();
    }

    /// <inheritdoc />
    public override bool ReadPacket(Packet packet) {
        // TODO: maybe get rid of exception catching in packet reading and rely on bool return values for all
        // packet reading methods (including Packet class)
        try {
            ReadHeaders(packet);
        } catch (Exception e) {
            Logger.Debug($"Exception while reading headers of packet:\n{e}");
            return false;
        }

        if (!base.ReadPacket(packet)) {
            return false;
        }

        try {
            // Read the length of the resend data
            var resendLength = packet.ReadUShort();

            while (resendLength-- > 0) {
                // Read the sequence number of the packet it was lost from
                var seq = packet.ReadUShort();

                // Create a new dictionary for the packet data and read the data from the packet into it
                var packetData = new Dictionary<TPacketId, IPacketData>();
                ReadPacketData(packet, packetData);

                // Input the data into the resend dictionary keyed by its sequence number
                ResendPacketData[seq] = packetData;
            }

            // Read the length of the addon resend data
            resendLength = packet.ReadUShort();

            while (resendLength-- > 0) {
                // Read the sequence number of the packet it was lost from
                var seq = packet.ReadUShort();

                // Create a new dictionary for the addon data and read the data from the packet into it
                var addonDataDict = new Dictionary<byte, AddonPacketData>();
                ReadAddonDataDict(packet, addonDataDict);

                // Input the dictionary into the resend dictionary keyed by its sequence number
                ResendAddonPacketData[seq] = addonDataDict;
            }
        } catch (Exception e) {
            Logger.Debug($"Exception while reading update packet resend data:\n{e}");
            return false;
        }

        return true;
    }
    
    /// <summary>
    /// Set the reliable packet data contained in the lost packet as resend data in this one. Data that the lost packet itself
    /// sent again keeps its original sequence number, so the receiver can see whether it has it already.
    /// </summary>
    /// <param name="lostPacket">The update packet instance that was lost.</param>
    public void SetLostReliableData(UpdatePacket<TPacketId> lostPacket) {
        SetLostReliableData(
            lostPacket.Sequence,
            lostPacket.NormalPacketData,
            lostPacket.AddonPacketData,
            NormalPacketData.ContainsKey,
            HasNewerAddonData
        );

        var emptyPacketData = new Dictionary<TPacketId, IPacketData>();
        var emptyAddonData = new Dictionary<byte, AddonPacketData>();

        foreach (var sequence in lostPacket.ResendPacketData.Keys.Union(lostPacket.ResendAddonPacketData.Keys)) {
            lostPacket.ResendPacketData.TryGetValue(sequence, out var packetData);
            lostPacket.ResendAddonPacketData.TryGetValue(sequence, out var addonData);

            SetLostReliableData(
                sequence,
                packetData ?? emptyPacketData,
                addonData ?? emptyAddonData,
                packetId => NormalPacketData.ContainsKey(packetId) || lostPacket.NormalPacketData.ContainsKey(packetId),
                (addonId, packetId) =>
                    HasNewerAddonData(addonId, packetId) || lostPacket.HasNewerAddonData(addonId, packetId)
            );
        }
    }

    /// <summary>
    /// Set the reliable data out of the given data as resend data in this packet.
    /// </summary>
    /// <param name="sequence">The sequence number of the packet that the data was in originally.</param>
    /// <param name="packetData">The normal packet data.</param>
    /// <param name="addonData">The packet data of addons.</param>
    /// <param name="hasNewerData">Function that checks whether there is newer data for a packet ID.</param>
    /// <param name="hasNewerAddonData">Function that checks whether there is newer data for an addon ID and packet ID.
    /// </param>
    private void SetLostReliableData(
        ushort sequence,
        Dictionary<TPacketId, IPacketData> packetData,
        Dictionary<byte, AddonPacketData> addonData,
        Func<TPacketId, bool> hasNewerData,
        Func<byte, byte, bool> hasNewerAddonData
    ) {
        var reliablePacketData = CopyReliableDataDict(packetData, hasNewerData);
        if (reliablePacketData.Count > 0) {
            ResendPacketData[sequence] = reliablePacketData;
        }

        // Create a new dictionary of addon data in which we store all reliable data for all addons in the dictionary
        var reliableAddonData = new Dictionary<byte, AddonPacketData>();

        foreach (var idDataPair in addonData) {
            var addonId = idDataPair.Key;
            var reliableData = CopyReliableDataDict(
                idDataPair.Value.PacketData,
                packetId => hasNewerAddonData(addonId, packetId)
            );
            if (reliableData.Count == 0) {
                continue;
            }

            // Construct a new AddonPacketData instance that holds the reliable data only
            var newAddonPacketData = idDataPair.Value.GetEmptyCopy();
            newAddonPacketData.PacketData = reliableData;

            reliableAddonData[addonId] = newAddonPacketData;
        }

        if (reliableAddonData.Count > 0) {
            ResendAddonPacketData[sequence] = reliableAddonData;
        }
    }

    /// <summary>
    /// Whether this packet itself has data for the given addon and packet ID.
    /// </summary>
    private bool HasNewerAddonData(byte addonId, byte packetId) =>
        AddonPacketData.TryGetValue(addonId, out var addonPacketData) &&
        addonPacketData.PacketData.ContainsKey(packetId);
    
    /// <summary>
    /// Copy all reliable data in the given dictionary of lost packet data into a new dictionary.
    /// </summary>
    /// <param name="lostPacketData">The dictionary containing all packet data from a lost packet.</param>
    /// <param name="reliabilityCheck">Function that checks whether for a given key there is newer data
    /// available. If it returns true, lost data will be dropped.</param>
    /// <typeparam name="TKey">The key parameter of the dictionaries to copy.</typeparam>
    /// <returns>A new dictionary containing only the reliable data.</returns>
    private Dictionary<TKey, IPacketData> CopyReliableDataDict<TKey>(
        Dictionary<TKey, IPacketData> lostPacketData,
        Func<TKey, bool> reliabilityCheck
    ) {
        // Create a new dictionary of packet data in which we store all reliable data
        var reliablePacketData = new Dictionary<TKey, IPacketData>();

        foreach (var keyDataPair in lostPacketData) {
            var key = keyDataPair.Key;
            var data = keyDataPair.Value;

            // Check if the packet data is supposed to be reliable
            if (!data.IsReliable) {
                continue;
            }

            // Check whether we can drop it since a newer version of that data already exists
            if (data.DropReliableDataIfNewerExists && reliabilityCheck(key)) {
                continue;
            }

            // Logger.Info($"  Resending {data.GetType()} data");
            reliablePacketData[key] = data;
        }

        return reliablePacketData;
    }

    /// <inheritdoc />
    protected override void CacheAllPacketData() {
        base.CacheAllPacketData();
        
        void AddResendData<TKey>(
            Dictionary<TKey, IPacketData> dataDict,
            Dictionary<TKey, IPacketData> cachedData
        ) {
            foreach (var packetIdDataPair in dataDict) {
                // Get the ID and the data itself
                var packetId = packetIdDataPair.Key;
                var packetData = packetIdDataPair.Value;

                // Check whether for this ID there already exists data
                if (cachedData.TryGetValue(packetId, out var existingPacketData)) {
                    // If the existing data is a PacketDataCollection, we can simply add all the data instance to it
                    // If not, we simply discard the resent data, since it is older
                    if (existingPacketData is RawPacketDataCollection existingPacketDataCollection
                        && packetData is RawPacketDataCollection packetDataCollection) {
                        // The resent data is older, so it has to be handled before the existing data
                        existingPacketDataCollection.DataInstances.InsertRange(0, packetDataCollection.DataInstances);
                    }
                } else {
                    // If no data exists for this ID, we can simply set the resent data for that key
                    cachedData[packetId] = packetData;
                }
            }
        }
        
        // How many packets ago the packet with the given sequence number was sent, also if the numbers wrapped around
        ushort GetAge(ushort sequence) => (ushort) (Sequence - sequence);

        // Iteratively add the resent packet data from new to old, but make sure to merge it with existing data
        foreach (var resentPacketData in ResendPacketData.OrderBy(pair => GetAge(pair.Key)).Select(pair => pair.Value)) {
            AddResendData(resentPacketData, CachedAllPacketData);
        }
        
        // Iteratively add the resent addon data, but make sure to merge it with existing data
        foreach (var resentAddonData in ResendAddonPacketData.OrderBy(pair => GetAge(pair.Key)).Select(pair => pair.Value)) {
            foreach (var addonIdDataPair in resentAddonData) {
                var addonId = addonIdDataPair.Key;
                var addonPacketData = addonIdDataPair.Value;

                if (CachedAllAddonData.TryGetValue(addonId, out var existingAddonPacketData)) {
                    AddResendData(addonPacketData.PacketData, existingAddonPacketData.PacketData);
                } else {
                    CachedAllAddonData[addonId] = addonPacketData;
                }
            }
        }
        
        IsAllPacketDataCached = true;
    }
    
    /// <summary>
    /// Drops reliable data that is duplicate, i.e. that we already received in an earlier packet. What remains is remembered
    /// as handled.
    /// </summary>
    /// <param name="handledSequences">The sequence numbers of which the reliable data was already handled.</param>
    public void DropDuplicateData(SequenceHistory handledSequences) {
        // If this packet was only late, its reliable data may have been sent again and arrived earlier
        if (!handledSequences.Add(Sequence)) {
            RemoveReliableData(NormalPacketData);
            foreach (var addonPacketData in AddonPacketData.Values) {
                RemoveReliableData(addonPacketData.PacketData);
            }
        }

        // Normal and addon data of the same packet are always sent again together
        foreach (var resendSequence in ResendPacketData.Keys.Union(ResendAddonPacketData.Keys).ToList()) {
            if (!handledSequences.Add(resendSequence)) {
                // Logger.Info("Dropping resent data due to duplication");
                ResendPacketData.Remove(resendSequence);
                ResendAddonPacketData.Remove(resendSequence);
            }
        }
    }

    /// <summary>
    /// Remove all data that is reliable from the given dictionary.
    /// </summary>
    /// <param name="packetData">The dictionary of packet data.</param>
    /// <typeparam name="TKey">The key parameter of the dictionary.</typeparam>
    private static void RemoveReliableData<TKey>(Dictionary<TKey, IPacketData> packetData) {
        foreach (var key in packetData.Where(pair => pair.Value.IsReliable).Select(pair => pair.Key).ToList()) {
            packetData.Remove(key);
        }
    }
}
