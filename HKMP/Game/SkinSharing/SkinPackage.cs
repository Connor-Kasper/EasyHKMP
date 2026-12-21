// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Security.Cryptography;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// The files of a skin in the form in which they are sent to other players: the length of the knight image, the knight image
/// and, if the skin has one, the sprint image. If the skin has images for spells, their hash comes after the length.
/// </summary>
internal class SkinPackage {
    /// <summary>
    /// The largest size in bytes. Skins are usually 3 to 6 MB.
    /// </summary>
    public const int MaxSize = 64 * 1024 * 1024;

    /// <summary>
    /// The size of the length at the start.
    /// </summary>
    private const int HeaderSize = 4;

    /// <summary>
    /// Added to the length at the start if the hash of the spells comes next.
    /// </summary>
    private const int SpellsFlag = 1 << 30;

    /// <summary>
    /// The size of the hash of the spells.
    /// </summary>
    private const int SpellsHashSize = 32;

    /// <summary>
    /// The knight image.
    /// </summary>
    public byte[] Knight { get; private set; }

    /// <summary>
    /// The sprint image, or null if the skin does not have one.
    /// </summary>
    public byte[] Sprint { get; private set; }

    /// <summary>
    /// The hash of the <see cref="SkinSpells"/>, or null if the skin does not have them.
    /// </summary>
    public string SpellsHash { get; private set; }

    /// <summary>
    /// All bytes that are sent.
    /// </summary>
    public byte[] Data { get; private set; }

    /// <summary>
    /// The hash of <see cref="Data"/>.
    /// </summary>
    public string Hash { get; private set; }

    private SkinPackage() {
    }

    /// <summary>
    /// Make a package from the files of a skin.
    /// </summary>
    /// <param name="knightFile">The content of the knight file.</param>
    /// <param name="sprintFile">The content of the sprint file, or null.</param>
    /// <param name="spellsHash">The hash of the <see cref="SkinSpells"/>, or null if the skin does not have them.</param>
    /// <param name="problem">Why the skin can't be shared, or null.</param>
    /// <returns>The package, or null if the skin can't be shared.</returns>
    public static SkinPackage Create(byte[] knightFile, byte[] sprintFile, string spellsHash, out string problem) {
        if (!PngFile.TryGetImage(knightFile, out var knight, out problem)) {
            problem = $"Knight.png {problem}";
            return null;
        }

        byte[] sprint = null;
        if (sprintFile != null && !PngFile.TryGetImage(sprintFile, out sprint, out problem)) {
            problem = $"Sprint.png {problem}";
            return null;
        }

        var start = HeaderSize + (spellsHash == null ? 0 : SpellsHashSize);
        var size = (long) start + knight.Length + (sprint?.Length ?? 0);
        if (size > MaxSize) {
            problem = $"it is too large ({size / 1024f / 1024f:0.0} MB, at most {MaxSize / 1024 / 1024} MB)";
            return null;
        }

        var data = new byte[size];
        BitConverter.GetBytes(knight.Length | (spellsHash == null ? 0 : SpellsFlag)).CopyTo(data, 0);
        if (spellsHash != null) {
            SkinHash.ToBytes(spellsHash).CopyTo(data, HeaderSize);
        }

        knight.CopyTo(data, start);
        sprint?.CopyTo(data, start + knight.Length);

        return new SkinPackage {
            Knight = knight, Sprint = sprint, SpellsHash = spellsHash, Data = data, Hash = GetHash(data)
        };
    }

    /// <summary>
    /// Check and read a package that another player sent.
    /// </summary>
    /// <param name="data">The received bytes.</param>
    /// <param name="hash">The hash that it should have.</param>
    /// <param name="problem">What is wrong with it, or null.</param>
    /// <returns>The package, or null if something is wrong with it.</returns>
    public static SkinPackage Read(byte[] data, string hash, out string problem) {
        if (data.Length is <= HeaderSize or > MaxSize || GetHash(data) != hash) {
            problem = "the data does not match its hash";
            return null;
        }

        var knightLength = BitConverter.ToInt32(data, 0);
        var start = HeaderSize;
        string spellsHash = null;
        if ((knightLength & SpellsFlag) != 0 && data.Length > HeaderSize + SpellsHashSize) {
            knightLength &= ~SpellsFlag;
            start += SpellsHashSize;

            var hashBytes = new byte[SpellsHashSize];
            Array.Copy(data, HeaderSize, hashBytes, 0, SpellsHashSize);
            spellsHash = SkinHash.ToText(hashBytes);
        }

        if (knightLength <= 0 || knightLength > data.Length - start) {
            problem = "the data is not a skin";
            return null;
        }

        var knight = new byte[knightLength];
        Array.Copy(data, start, knight, 0, knightLength);

        byte[] sprint = null;
        var sprintLength = data.Length - start - knightLength;
        if (sprintLength > 0) {
            sprint = new byte[sprintLength];
            Array.Copy(data, start + knightLength, sprint, 0, sprintLength);
        }

        // This checks the images. Parts that the sender should have left out change the hash
        var package = Create(knight, sprint, spellsHash, out problem);
        if (package != null && package.Hash != hash) {
            problem = "the images have parts that don't belong there";
            return null;
        }

        return package;
    }

    /// <summary>
    /// Get the hash of the given bytes.
    /// </summary>
    public static string GetHash(byte[] data) {
        using var sha256 = SHA256.Create();
        return SkinHash.ToText(sha256.ComputeHash(data));
    }
}
