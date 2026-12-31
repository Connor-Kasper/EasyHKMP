// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Server.Save;

namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for when values in the save update.
/// </summary>
internal class SaveUpdate : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;
    
    /// <summary>
    /// Special index for when a player rested at a bench, which brings back enemies. Has no value.
    /// </summary>
    public const ushort BenchRest = ushort.MaxValue;

    /// <summary>
    /// Added to the index of a geo rock or chest to indicate up to which state a player got the Geo from it, see
    /// <see cref="Hkmp.Game.Client.Save.GeoShares" />.
    /// </summary>
    public const ushort GeoShare = 0x8000;

    /// <summary>
    /// The index of the save data entry that got updated.
    /// </summary>
    public ushort SaveDataIndex { get; set; }
    
    /// <summary>
    /// The encoded value of the save data in a byte array.
    /// </summary>
    public byte[] Value { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(SaveDataIndex);

        if (Value.Length > ushort.MaxValue) {
            throw new Exception($"Number of bytes exceeds ushort max value: {Value.Length}");
        }

        var length = (ushort) Value.Length;
        packet.Write(length);
        for (var i = 0; i < length; i++) {
            packet.Write(Value[i]);
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        SaveDataIndex = packet.ReadUShort();

        var length = packet.ReadUShort();
        Value = new byte[length];
        for (var i = 0; i < length; i++) {
            Value[i] = packet.ReadByte();
        }
    }
}

/// <summary>
/// Packet data for when an entire save is networked.
/// </summary>
internal class CurrentSave : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => true;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// Whether this save is new file the player. As in, there is no player-specific save data in the save yet.
    /// </summary>
    public bool NewForPlayer { get; set; }

    /// <summary>
    /// Dictionary mapping save data indices to encoded values in byte array form.
    /// </summary>
    public Dictionary<ushort, byte[]> SaveData { get; set; }

    /// <summary>
    /// The location where the player continues, or null to start at their last bench.
    /// </summary>
    public PlayerLocation Location { get; set; }

    /// <summary>
    /// Up to which state the player got the Geo from geo rocks and chests, see
    /// <see cref="Hkmp.Game.Client.Save.GeoShares" />.
    /// </summary>
    public Dictionary<ushort, byte[]> GeoShares { get; set; } = new();

    /// <summary>
    /// Which item lies where, or null if the world is not randomized.
    /// </summary>
    public RandomizerData Randomizer { get; set; }

    public CurrentSave() {
        SaveData = new Dictionary<ushort, byte[]>();
    }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(NewForPlayer);

        WriteSaveDataDict(SaveData, packet);
        WriteSaveDataDict(GeoShares, packet);

        packet.Write(Location != null);
        if (Location != null) {
            packet.Write(Location.Scene);
            packet.Write(Location.X);
            packet.Write(Location.Y);
        }

        packet.Write(Randomizer != null);
        if (Randomizer != null) {
            packet.Write(Randomizer.Version);
            packet.Write(Randomizer.Seed);
            packet.Write((ushort) Randomizer.Placements.Count);
            foreach (var placement in Randomizer.Placements) {
                packet.Write(placement.Key);
                packet.Write(placement.Value);
            }
        }
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        NewForPlayer = packet.ReadBool();

        SaveData = ReadSaveDataDict(packet);
        GeoShares = ReadSaveDataDict(packet);

        if (packet.ReadBool()) {
            Location = new PlayerLocation {
                Scene = packet.ReadString(),
                X = packet.ReadFloat(),
                Y = packet.ReadFloat()
            };
        }

        if (packet.ReadBool()) {
            Randomizer = new RandomizerData {
                Version = packet.ReadInt(),
                Seed = packet.ReadUInt()
            };

            var count = packet.ReadUShort();
            for (var i = 0; i < count; i++) {
                var place = packet.ReadString();
                Randomizer.Placements[place] = packet.ReadString();
            }
        }
    }

    /// <summary>
    /// Writes a save data dictionary to the given packet.
    /// </summary>
    /// <param name="dataDict">The dictionary mapping indices to byte encoded values to write.</param>
    /// <param name="packet">The packet to write the data into.</param>
    /// <exception cref="Exception">Thrown if the number of keys in the given save data dictionary is too large to
    /// be written (> max ushort).</exception>
    public static void WriteSaveDataDict(Dictionary<ushort, byte[]> dataDict, IPacket packet) {
        var saveDataKeyCount = dataDict.Keys.Count;
        if (saveDataKeyCount > ushort.MaxValue) {
            throw new Exception("Number of keys in save data is too large");
        }

        var dataLength = (ushort) saveDataKeyCount;

        packet.Write(dataLength);

        foreach (var keyValuePair in dataDict) {
            var saveDataIndex = keyValuePair.Key;
            var value = keyValuePair.Value;
            
            packet.Write(saveDataIndex);

            var length = (ushort) System.Math.Min(value.Length, ushort.MaxValue);
            packet.Write(length);
            for (var i = 0; i < length; i++) {
                packet.Write(value[i]);
            }
        }
    }

    /// <summary>
    /// Reads a save data dictionary that maps indices to byte encoded values from the given
    /// packet.
    /// </summary>
    /// <param name="packet">The packet interface to read from.</param>
    /// <returns>A dictionary mapping save data indices to byte encoded values.</returns>
    public static Dictionary<ushort, byte[]> ReadSaveDataDict(IPacket packet) {
        var saveData = new Dictionary<ushort, byte[]>();
        var dataLength = packet.ReadUShort();

        for (var i = 0; i < dataLength; i++) {
            var saveDataIndex = packet.ReadUShort();

            var length = packet.ReadUShort();
            var value = new byte[length];
            for (var j = 0; j < length; j++) {
                value[j] = packet.ReadByte();
            }

            saveData.Add(saveDataIndex, value);
        }

        return saveData;
    }
}
