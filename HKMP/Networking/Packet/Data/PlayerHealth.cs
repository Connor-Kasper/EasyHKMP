// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for how many masks a player has.
/// </summary>
internal class PlayerHealth : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    /// <remarks>An update can have the health of several players, so <see cref="Number"/> is used instead.</remarks>
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The ID of the player. Filled in by the server.
    /// </summary>
    public ushort Id { get; set; }

    /// <summary>
    /// Goes up with everything that a player sends, because a lost message can arrive after a newer one.
    /// </summary>
    public int Number { get; set; }

    /// <summary>
    /// The number of full masks.
    /// </summary>
    public byte Health { get; set; }

    /// <summary>
    /// The number of masks, full or empty.
    /// </summary>
    public byte MaxHealth { get; set; }

    /// <summary>
    /// The number of lifeblood masks.
    /// </summary>
    public byte Lifeblood { get; set; }

    /// <summary>
    /// Whether the health is the same as in other data.
    /// </summary>
    public bool HasSameHealth(PlayerHealth other) =>
        Health == other.Health && MaxHealth == other.MaxHealth && Lifeblood == other.Lifeblood;

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Id);
        packet.Write(Number);
        packet.Write(Health);
        packet.Write(MaxHealth);
        packet.Write(Lifeblood);
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Id = packet.ReadUShort();
        Number = packet.ReadInt();
        Health = packet.ReadByte();
        MaxHealth = packet.ReadByte();
        Lifeblood = packet.ReadByte();
    }
}
