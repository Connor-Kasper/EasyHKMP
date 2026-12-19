// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.IO;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// Checks PNG files without decoding them, because skins come from other players.
/// </summary>
internal static class PngFile {
    /// <summary>
    /// The largest width and height. The textures of the game are not larger, and it limits the memory that a skin needs.
    /// </summary>
    private const int MaxTextureSize = 4096;

    /// <summary>
    /// The bytes that every PNG file starts with.
    /// </summary>
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Table for calculating the checksums of a PNG file.
    /// </summary>
    private static readonly uint[] CrcTable = CreateCrcTable();

    /// <summary>
    /// Check a PNG file and make a copy with only the image. Other parts, like comments or the name of the author, are
    /// left out, since they would be sent to other players.
    /// </summary>
    /// <param name="file">The content of the file.</param>
    /// <param name="image">The copy, or null if the file can't be used.</param>
    /// <param name="problem">What is wrong with the file, or null.</param>
    /// <returns>Whether the file can be used.</returns>
    public static bool TryGetImage(byte[] file, out byte[] image, out string problem) {
        image = null;
        problem = "is not a PNG image";

        if (file.Length < Signature.Length) {
            return false;
        }

        for (var i = 0; i < Signature.Length; i++) {
            if (file[i] != Signature[i]) {
                return false;
            }
        }

        problem = "is damaged";
        var output = new MemoryStream(file.Length);
        output.Write(file, 0, Signature.Length);

        var position = Signature.Length;
        var isFirst = true;
        var hasPixels = false;

        // Every part has a length, a type of four letters, its data and a checksum
        while (file.Length - position >= 12) {
            var length = ReadUInt(file, position);
            if (length > file.Length - position - 12) {
                return false;
            }

            var type = ReadUInt(file, position + 4);
            var dataPosition = position + 8;
            var size = (int) length + 12;

            if (GetCrc(file, position + 4, (int) length + 4) != ReadUInt(file, dataPosition + (int) length)) {
                return false;
            }

            if (isFirst) {
                if (type != ToType("IHDR") || length != 13) {
                    return false;
                }

                var width = ReadUInt(file, dataPosition);
                var height = ReadUInt(file, dataPosition + 4);
                if (width == 0 || height == 0) {
                    return false;
                }

                if (width > MaxTextureSize || height > MaxTextureSize) {
                    problem = $"is too large ({width} x {height}, at most {MaxTextureSize} x {MaxTextureSize})";
                    return false;
                }

                isFirst = false;
            }

            if (IsNeeded(type)) {
                output.Write(file, position, size);
            }

            hasPixels |= type == ToType("IDAT");
            position += size;

            if (type == ToType("IEND")) {
                if (!hasPixels) {
                    return false;
                }

                image = output.ToArray();
                problem = null;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a part of the file is needed for showing the image.
    /// </summary>
    private static bool IsNeeded(uint type) =>
        type == ToType("IHDR") || type == ToType("PLTE") || type == ToType("tRNS") || type == ToType("IDAT") ||
        type == ToType("IEND");

    /// <summary>
    /// Get the number for the four letters of the type of a part.
    /// </summary>
    private static uint ToType(string name) =>
        ((uint) name[0] << 24) | ((uint) name[1] << 16) | ((uint) name[2] << 8) | name[3];

    /// <summary>
    /// Read a number, which PNG files store with the highest byte first.
    /// </summary>
    private static uint ReadUInt(byte[] data, int position) =>
        ((uint) data[position] << 24) | ((uint) data[position + 1] << 16) | ((uint) data[position + 2] << 8) |
        data[position + 3];

    /// <summary>
    /// Calculate the checksum of a part.
    /// </summary>
    private static uint GetCrc(byte[] data, int position, int length) {
        var crc = uint.MaxValue;
        for (var end = position + length; position < end; position++) {
            crc = CrcTable[(crc ^ data[position]) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    /// <summary>
    /// Create the table for the checksums.
    /// </summary>
    private static uint[] CreateCrcTable() {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++) {
            var value = i;
            for (var bit = 0; bit < 8; bit++) {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}
