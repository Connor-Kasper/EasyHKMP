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
    /// The hash of the skin.
    /// </summary>
    public string Hash { get; set; }

    /// <summary>
    /// The indices of the pieces. Can be empty, which tells that the player still waits for earlier ones.
    /// </summary>
    public List<ushort> Indices { get; set; } = [];

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        SkinHash.Write(packet, Hash);

        var count = (byte) System.Math.Min(byte.MaxValue, Indices.Count);
        packet.Write(count);
        for (var i = 0; i < count; i++) {
            packet.Write(Indices[i]);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Hash = SkinHash.Read(packet);

        var count = packet.ReadByte();
        for (var i = 0; i < count; i++) {
            Indices.Add(packet.ReadUShort());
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
    public const int PacketSize = SkinDownload.ChunkSize + 16;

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
    public ushort Index { get; set; }

    /// <summary>
    /// The bytes of the piece.
    /// </summary>
    public byte[] Data { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(Tag);
        packet.Write(Size);
        packet.Write(Index);

        packet.Write((ushort) Data.Length);
        foreach (var value in Data) {
            packet.Write(value);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        Tag = packet.ReadULong();
        Size = packet.ReadInt();
        Index = packet.ReadUShort();

        var length = packet.ReadUShort();
        if (length > SkinDownload.ChunkSize) {
            throw new Exception($"Piece of a skin is too long: {length}");
        }

        Data = new byte[length];
        for (var i = 0; i < length; i++) {
            Data[i] = packet.ReadByte();
        }
    }
}
