// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Diagnostics;

namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for where a player is in a pantheon.
/// </summary>
internal class PantheonProgress : IPacketData {
    /// <summary>
    /// The maximum length of the name of a pantheon.
    /// </summary>
    private const int MaxNameLength = 100;

    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    /// <remarks>An update can have the progress of several players, so <see cref="Number"/> is used instead.</remarks>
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
    /// The name of the pantheon, or empty if the player is not in one.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// The index of the room in the pantheon. Equal to the number of rooms if the player finished it.
    /// </summary>
    public byte Index { get; set; }

    /// <summary>
    /// How long the player has been in this run of the pantheon, in seconds, as the game counts it for the time that it
    /// shows at the end.
    /// </summary>
    public float Timer { get; set; }

    /// <summary>
    /// When this was received, in seconds of <see cref="Now"/>. It is not sent.
    /// </summary>
    public double ReceivedAt { get; set; }

    /// <summary>
    /// A clock in seconds, for <see cref="ReceivedAt"/>.
    /// </summary>
    public static double Now => Stopwatch.GetTimestamp() / (double) Stopwatch.Frequency;

    /// <summary>
    /// The time of the run of the player by now, counting on from when this was received.
    /// </summary>
    public float GetTimerNow() => Timer + (float) (Now - ReceivedAt);

    /// <summary>
    /// Whether the player is in a pantheon.
    /// </summary>
    public bool IsInPantheon => Name.Length > 0;

    /// <summary>
    /// Whether the game of a player could have sent this.
    /// </summary>
    public bool IsValid => Name.Length <= MaxNameLength && !float.IsNaN(Timer) && !float.IsInfinity(Timer) && Timer >= 0f;

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Id);
        packet.Write(Number);
        packet.Write(Name);
        packet.Write(Index);
        packet.Write(Timer);
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Id = packet.ReadUShort();
        Number = packet.ReadInt();
        Name = packet.ReadString();
        Index = packet.ReadByte();
        Timer = packet.ReadFloat();
    }
}
