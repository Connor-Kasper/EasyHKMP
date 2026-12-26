// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Networking.Packet.Connection;

/// <summary>
/// Packet that contains connection information for client to server communication.
/// </summary>
internal class ServerConnectionPacket : BasePacket<ServerConnectionPacketId> {
    /// <inheritdoc />
    protected override IPacketData InstantiatePacketDataFromId(ServerConnectionPacketId packetId) {
        switch (packetId) {
            case ServerConnectionPacketId.ClientInfo:
                return new ClientInfo();
            default:
                return new EmptyData();
        }
    }

    /// <summary>
    /// Read the data of addons, except from another version of the mod. That version can have sent things that this one
    /// does not know, and failing on them would mean that the player gets no answer at all.
    /// </summary>
    protected override void ReadAddonDataDict(
        Packet packet,
        System.Collections.Generic.Dictionary<byte, AddonPacketData> addonDataDict
    ) {
        if (NormalPacketData.TryGetValue(ServerConnectionPacketId.ClientInfo, out var data) &&
            data is ClientInfo clientInfo && clientInfo.ModVersion != Version.String) {
            return;
        }

        base.ReadAddonDataDict(packet, addonDataDict);
    }
}
