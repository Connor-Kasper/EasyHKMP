// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Game.Client.Room;

namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// The things that can happen in a room that are sent as a <see cref="RoomEvent"/>.
/// </summary>
internal enum RoomEventType : byte {
    /// <summary>An object in the room was set off, see RoomObjects.</summary>
    Object = 0,

    /// <summary>A player made a movement effect, such as dust from jumping.</summary>
    Effect = 1,

    /// <summary>A lifeblood cocoon was opened.</summary>
    CocoonOpen = 2,

    /// <summary>The position of a lifeblood creature.</summary>
    ScuttlerMove = 3,

    /// <summary>A lifeblood creature was popped.</summary>
    ScuttlerPop = 4,

    /// <summary>Where the shade of a player is. Goes to everyone, not only to the players in the same room.</summary>
    ShadeInfo = 5,

    /// <summary>The position and state of a shade.</summary>
    ShadeMove = 6,

    /// <summary>A shade was defeated. Goes to everyone.</summary>
    ShadeKilled = 7,

    /// <summary>Ask the others to send where their shade is. Goes to everyone.</summary>
    ShadeRequest = 8,

    /// <summary>A piece of shared Geo appeared.</summary>
    GeoSpawn = 9,

    /// <summary>A piece of shared Geo came to rest.</summary>
    GeoRest = 10,

    /// <summary>A player touched a piece of shared Geo. The server answers the first one with the same event.</summary>
    GeoTake = 11,

    /// <summary>A piece of shared Geo is gone.</summary>
    GeoGone = 12,

    /// <summary>A shade does something new, such as attacking.</summary>
    ShadeState = 13,

    /// <summary>A shade is given to its owner, who just entered the room.</summary>
    ShadeHandover = 14,

    /// <summary>How much shared Geo the players have together. Only sent by the server.</summary>
    GeoTotal = 15,

    /// <summary>A player got or spent shared Geo without picking up a piece. Only for the server.</summary>
    GeoChange = 16,

    /// <summary>A helper of the player, such as Grimmchild, hit an enemy that another player simulates.</summary>
    HelperHit = 17,

    /// <summary>A player in the room wears Grimmchild, so a Grimmkin can appear.</summary>
    GrimmchildWorn = 18,

    /// <summary>The number of kills in the Eternal Ordeal, from the player that simulates the Zotes.</summary>
    OrdealKills = 19,

    /// <summary>A trial of the Colosseum was won, from the player that simulates it.</summary>
    TrialWon = 20,

    /// <summary>A trial of the Colosseum can be entered, because a player chose it or is in it. Goes to everyone.</summary>
    TrialOpen = 21,

    /// <summary>A player in the lobby of the Colosseum asks if someone is in a trial. Goes to everyone.</summary>
    TrialRequest = 22,

    /// <summary>A player took something that is counted, with the rule Shared Items. Only for the server.</summary>
    ItemFound = 30,

    /// <summary>The player gets what another player found. Only sent by the server.</summary>
    ItemGrant = 31,

    /// <summary>The player has what the server sent with <see cref="ItemGrant"/>. Only for the server.</summary>
    ItemReceived = 32,

    /// <summary>Other players took these objects. Only sent by the server.</summary>
    ItemsGone = 33,

    /// <summary>
    /// The player unlocked something in the world, such as a Stag Station. The server tells the others, with the name of the
    /// player.
    /// </summary>
    Unlock = 34,

    /// <summary>
    /// The game of the player took away something that is counted, such as a relic sold to Lemm. Only for the server, which
    /// takes it from the others with <see cref="ItemGrant"/>.
    /// </summary>
    ItemSpent = 35,

    /// <summary>Whether the player may change the Game Rules. Only sent by the server.</summary>
    RulePermission = 40,

    /// <summary>The player's maximum masks and current masks, for Shared Health. Only for the server.</summary>
    HealthInfo = 45,

    /// <summary>A player lost or gained masks in the shared health pool. Only for the server.</summary>
    HealthChange = 46,

    /// <summary>A player rested on a bench, filling the shared health pool for everyone. Only for the server.</summary>
    HealthRest = 47,

    /// <summary>The current shared health pool. Only sent by the server.</summary>
    HealthState = 48
}

/// <summary>
/// Packet data for something that happens in a room, which the server forwards to the other players in that room.
/// </summary>
internal class RoomEvent : IPacketData {
    /// <summary>
    /// The most values that an event has, which is when many pieces of Geo drop at once.
    /// </summary>
    public const int MaxValues = 1 + GeoSync.MaxPieces * GeoSync.SpawnValues;

    /// <summary>
    /// The maximum length of the text, which has the name of a room or state.
    /// </summary>
    public const int MaxTextLength = 200;

    /// <summary>
    /// The maximum number of events in one update. There can be one for each piece of Geo in a room.
    /// </summary>
    public const int MaxPerUpdate = 1000;

    /// <summary>
    /// Whether the game of a player could have sent this.
    /// </summary>
    public bool IsValid => Values.Length <= MaxValues && Text.Length <= MaxTextLength &&
                           !Values.Any(value => float.IsNaN(value) || float.IsInfinity(value));

    /// <inheritdoc />
    /// <remarks>Positions are sent many times per second, so a lost one does not matter.</remarks>
    public bool IsReliable => Type is not (RoomEventType.ScuttlerMove or RoomEventType.ShadeMove);

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// Whether the event goes to all players instead of only those in the same room.
    /// </summary>
    public bool IsForEveryone =>
        Type is RoomEventType.ShadeInfo or RoomEventType.ShadeKilled or RoomEventType.ShadeRequest
            or RoomEventType.TrialOpen or RoomEventType.TrialRequest;

    /// <summary>
    /// Whether the event is about shared Geo, which the server keeps track of.
    /// </summary>
    public bool IsGeo => Type is RoomEventType.GeoSpawn or RoomEventType.GeoRest or RoomEventType.GeoTake
        or RoomEventType.GeoGone or RoomEventType.GeoTotal or RoomEventType.GeoChange;

    /// <summary>
    /// Whether the event is about shared items, which go between a player and the server.
    /// </summary>
    public bool IsItem => Type is RoomEventType.ItemFound or RoomEventType.ItemGrant or RoomEventType.ItemReceived
        or RoomEventType.ItemsGone or RoomEventType.ItemSpent;

    /// <summary>
    /// Whether the event is about shared health, which the server keeps track of.
    /// </summary>
    public bool IsHealth => Type is RoomEventType.HealthInfo or RoomEventType.HealthChange
        or RoomEventType.HealthRest or RoomEventType.HealthState;

    /// <summary>
    /// Whether only the server sends the event, about the player that gets it.
    /// </summary>
    public bool IsFromServer => Type is RoomEventType.RulePermission or RoomEventType.HealthState;

    /// <summary>
    /// The ID of the player that sent the event. Filled in by the server.
    /// </summary>
    public ushort PlayerId { get; set; }

    /// <summary>
    /// The type of the event.
    /// </summary>
    public RoomEventType Type { get; set; }

    /// <summary>
    /// Identifies the object that the event is about.
    /// </summary>
    public int Key { get; set; }

    /// <summary>
    /// Numbers that belong to the event.
    /// </summary>
    public float[] Values { get; set; } = [];

    /// <summary>
    /// Text that belongs to the event.
    /// </summary>
    public string Text { get; set; } = "";

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(PlayerId);
        packet.Write((byte) Type);
        packet.Write(Key);

        var length = (byte) System.Math.Min(byte.MaxValue, Values.Length);
        packet.Write(length);
        for (var i = 0; i < length; i++) {
            packet.Write(Values[i]);
        }

        packet.Write(Text);
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        PlayerId = packet.ReadUShort();
        Type = (RoomEventType) packet.ReadByte();
        Key = packet.ReadInt();

        Values = new float[packet.ReadByte()];
        for (var i = 0; i < Values.Length; i++) {
            Values[i] = packet.ReadFloat();
        }

        Text = packet.ReadString();
    }
}
