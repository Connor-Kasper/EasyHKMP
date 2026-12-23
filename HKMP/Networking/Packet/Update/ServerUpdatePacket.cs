// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Networking.Packet.Update;

/// <summary>
/// Specialization of the update packet for client to server communication.
/// </summary>
internal class ServerUpdatePacket : UpdatePacket<ServerUpdatePacketId> {
    /// <inheritdoc />
    protected override void CacheAllPacketData() {
        base.CacheAllPacketData();

        // Here, because events that were sent again are in the same list now
        if (CachedAllPacketData.TryGetValue(ServerUpdatePacketId.RoomEvent, out var packetData) &&
            packetData is RawPacketDataCollection { DataInstances: { Count: > RoomEvent.MaxPerUpdate } roomEvents }) {
            roomEvents.RemoveRange(RoomEvent.MaxPerUpdate, roomEvents.Count - RoomEvent.MaxPerUpdate);
        }
    }

    /// <inheritdoc />
    protected override IPacketData InstantiatePacketDataFromId(ServerUpdatePacketId packetId) {
        switch (packetId) {
            case ServerUpdatePacketId.Slice:
                return new SliceData();
            case ServerUpdatePacketId.SliceAck:
                return new SliceAckData();
            case ServerUpdatePacketId.PlayerUpdate:
                return new PlayerUpdate();
            case ServerUpdatePacketId.PlayerMapUpdate:
                return new PlayerMapUpdate();
            case ServerUpdatePacketId.EntitySpawn:
                return new PacketDataCollection<EntitySpawn>();
            case ServerUpdatePacketId.EntityUpdate:
                return new PacketDataCollection<EntityUpdate>();
            case ServerUpdatePacketId.ReliableEntityUpdate:
                return new PacketDataCollection<ReliableEntityUpdate>();
            case ServerUpdatePacketId.PlayerEnterScene:
                return new ServerPlayerEnterScene();
            case ServerUpdatePacketId.PlayerLeaveScene:
                return new ServerPlayerLeaveScene();
            case ServerUpdatePacketId.ChatMessage:
                return new ChatMessage();
            case ServerUpdatePacketId.SaveUpdate:
                return new PacketDataCollection<SaveUpdate>();
            case ServerUpdatePacketId.ServerSettings:
                return new ServerSettingsUpdate();
            case ServerUpdatePacketId.PlayerSetting:
                return new ServerPlayerSettingUpdate();
            case ServerUpdatePacketId.RoomEvent:
                return new PacketDataCollection<RoomEvent>();
            case ServerUpdatePacketId.PantheonProgress:
                return new PacketDataCollection<PantheonProgress>();
            case ServerUpdatePacketId.PlayerHealth:
                return new PacketDataCollection<PlayerHealth>();
            case ServerUpdatePacketId.PlayerEmote:
                return new PacketDataCollection<PlayerEmote>();
            case ServerUpdatePacketId.SkinRequest:
                return new SkinRequest();
            case ServerUpdatePacketId.SkinChunk:
                return new PacketDataCollection<SkinChunk>();
            default:
                return new EmptyData();
        }
    }
}
