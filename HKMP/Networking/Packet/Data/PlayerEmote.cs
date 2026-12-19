// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for an emote that a player shows.
/// </summary>
internal class PlayerEmote : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The ID of the player. Filled in by the server.
    /// </summary>
    public ushort Id { get; set; }

    /// <summary>
    /// The emote.
    /// </summary>
    public Emote Emote { get; set; }

    /// <summary>
    /// Whether the knight also acts it out, which it only does while standing.
    /// </summary>
    public bool HasPose { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Id);
        packet.Write((byte) Emote);
        packet.Write(HasPose);
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Id = packet.ReadUShort();
        Emote = (Emote) packet.ReadByte();
        HasPose = packet.ReadBool();
    }
}

/// <summary>
/// The emotes, in the order of the wheel. The name in lower case is also the name of the picture.
/// </summary>
internal enum Emote : byte {
    Happy,
    Laugh,
    Love,
    Surprised,
    Help,
    Here,
    Sad,
    Angry,
    Sleep
}
