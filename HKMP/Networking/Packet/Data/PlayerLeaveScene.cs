// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Packet.Data; 

/// <summary>
/// Packet data for the client-bound player leave scene data.
/// </summary>
internal class ClientPlayerLeaveScene : GenericClientData {
    /// <summary>
    /// The name of the scene that the player left.
    /// </summary>
    public string SceneName { get; set; }

    /// <summary>
    /// The number of the visit of the player to the scene. A player can enter the same scene again, so the name does not tell
    /// whether something is about this visit or the one before it.
    /// </summary>
    public ushort Visit { get; set; }

    /// <summary>
    /// Construct the client player leave scene data.
    /// </summary>
    public ClientPlayerLeaveScene() {
        IsReliable = true;
        DropReliableDataIfNewerExists = false;
    }

    /// <inheritdoc />
    public override void WriteData(IPacket packet) {
        packet.Write(Id);
        packet.Write(SceneName);
        packet.Write(Visit);
    }

    /// <inheritdoc />
    public override void ReadData(IPacket packet) {
        Id = packet.ReadUShort();
        SceneName = packet.ReadString();
        Visit = packet.ReadUShort();
    }
}

/// <summary>
/// Packet data for the server-bound player left scene data.
/// </summary>
internal class ServerPlayerLeaveScene : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;
    
    /// <summary>
    /// The name of the scene that the player left.
    /// </summary>
    public string SceneName { get; set; }

    /// <summary>
    /// The number of the visit of the player to the scene. A player can enter the same scene again, so the name does not tell
    /// whether something is about this visit or the one before it.
    /// </summary>
    public ushort Visit { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(SceneName);
        packet.Write(Visit);
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        SceneName = packet.ReadString();
        Visit = packet.ReadUShort();
    }
}
