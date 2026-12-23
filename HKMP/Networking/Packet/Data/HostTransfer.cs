// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for a host transfer.
/// </summary>
internal class HostTransfer : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => true;
    
    /// <summary>
    /// The name of the scene in which the player becomes the scene host.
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
