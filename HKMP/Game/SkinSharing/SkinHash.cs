// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Networking.Packet;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// The hash of the files of a skin, which is the same for every player. The ID of a skin is not, because every game numbers
/// its own skins. Kept as lower case hexadecimal text, or null for the default skin or one that can't be read.
/// </summary>
internal static class SkinHash {
    /// <summary>
    /// The number of bytes of a hash (SHA-256).
    /// </summary>
    private const int Size = 32;

    /// <summary>
    /// Turn the bytes of a hash into text.
    /// </summary>
    public static string ToText(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

    /// <summary>
    /// Turn the text of a hash into its bytes.
    /// </summary>
    public static byte[] ToBytes(string hash) {
        var bytes = new byte[Size];
        for (var i = 0; i < Size; i++) {
            bytes[i] = Convert.ToByte(hash.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    /// <summary>
    /// Whether the given text is a hash. Only those are used in names of files.
    /// </summary>
    public static bool IsValid(string hash) {
        if (hash is not { Length: Size * 2 }) {
            return false;
        }

        foreach (var character in hash) {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f')) {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The start of the hash of a skin that can't be sent. Others only see it if they have the same files.
    /// </summary>
    private const string NotSentStart = "00000000";

    /// <summary>
    /// Get the hash for a skin that can't be sent.
    /// </summary>
    /// <param name="hash">The hash of its files.</param>
    public static string ToNotSent(string hash) => NotSentStart + hash.Substring(NotSentStart.Length);

    /// <summary>
    /// Whether the skin with the given hash can be sent to other players.
    /// </summary>
    public static bool CanBeSent(string hash) => !hash.StartsWith(NotSentStart, StringComparison.Ordinal);

    /// <summary>
    /// The start of a hash as a number, with which messages tell skins apart.
    /// </summary>
    public static ulong GetTag(string hash) => Convert.ToUInt64(hash.Substring(0, 16), 16);

    /// <summary>
    /// Write a hash, or that there is none, to the given packet.
    /// </summary>
    public static void Write(IPacket packet, string hash) {
        var isValid = IsValid(hash);
        packet.Write(isValid);
        if (!isValid) {
            return;
        }

        foreach (var value in ToBytes(hash)) {
            packet.Write(value);
        }
    }

    /// <summary>
    /// Read a hash from the given packet. Returns null if there is none.
    /// </summary>
    public static string Read(IPacket packet) {
        if (!packet.ReadBool()) {
            return null;
        }

        var bytes = new byte[Size];
        for (var i = 0; i < Size; i++) {
            bytes[i] = packet.ReadByte();
        }

        return ToText(bytes);
    }
}
