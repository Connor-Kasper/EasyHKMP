// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Game.SkinSharing;

namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for asking for pieces of the files of a skin.
/// </summary>
internal class SkinRequest : IPacketData {
    /// <summary>
    /// The largest number of pieces in one request.
    /// </summary>
    public const int MaxIndices = 64;

    /// <inheritdoc />
    /// <remarks>Whoever asked does so again if nothing arrives.</remarks>
    public bool IsReliable => false;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => true;

    /// <summary>
    /// The hash of the skin, or of its spells.
    /// </summary>
    public string Hash { get; set; }

    /// <summary>
    /// The hash of the skin whose spells these are, or null if the skin itself is needed.
    /// </summary>
    public string SpellsOf { get; set; }

    /// <summary>
    /// The indices of the pieces. Can be empty, which tells that the player still waits for earlier ones.
    /// </summary>
    public List<int> Indices { get; set; } = [];

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        SkinHash.Write(packet, Hash);
        SkinHash.Write(packet, SpellsOf);

        var count = (byte) System.Math.Min(byte.MaxValue, Indices.Count);
        packet.Write(count);
        for (var i = 0; i < count; i++) {
            SkinChunk.WriteIndex(packet, Indices[i]);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Hash = SkinHash.Read(packet);
        SpellsOf = SkinHash.Read(packet);

        var count = packet.ReadByte();
        for (var i = 0; i < count; i++) {
            Indices.Add(SkinChunk.ReadIndex(packet));
        }
    }
}

/// <summary>
/// Packet data for a piece of the files of a skin.
/// </summary>
internal class SkinChunk : IPacketData {
    /// <summary>
    /// The number of bytes that a full piece needs in a packet.
    /// </summary>
    public const int PacketSize = SkinDownload.ChunkSize + 17;

    /// <inheritdoc />
    public bool IsReliable => false;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => true;

    /// <summary>
    /// The start of the hash of the skin.
    /// </summary>
    public ulong Tag { get; set; }

    /// <summary>
    /// The number of bytes of the whole skin.
    /// </summary>
    public int Size { get; set; }

    /// <summary>
    /// The index of the piece.
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// The bytes of the piece.
    /// </summary>
    public byte[] Data { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Tag);
        packet.Write(Size);
        WriteIndex(packet, Index);

        packet.Write((ushort) Data.Length);
        foreach (var value in Data) {
            packet.Write(value);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Tag = packet.ReadULong();
        Size = packet.ReadInt();
        Index = ReadIndex(packet);

        var length = packet.ReadUShort();
        if (length > SkinDownload.ChunkSize) {
            throw new Exception($"Piece of a skin is too long: {length}");
        }

        Data = new byte[length];
        for (var i = 0; i < length; i++) {
            Data[i] = packet.ReadByte();
        }
    }

    /// <summary>
    /// Write the index of a piece, which needs three bytes because large skins have more pieces than fit in two.
    /// </summary>
    public static void WriteIndex(IPacket packet, int index) {
        packet.Write((byte) (index >> 16));
        packet.Write((ushort) (index & 0xFFFF));
    }

    /// <summary>
    /// Read the index of a piece.
    /// </summary>
    public static int ReadIndex(IPacket packet) {
        var high = packet.ReadByte();
        return (high << 16) | packet.ReadUShort();
    }
}
