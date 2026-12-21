// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.Linq;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// The images for the spells of a skin in the form in which they are sent to other players: for each of
/// <see cref="FileNames"/> the length of the image, which is 0 if the skin does not have it, and the image. They are sent on
/// their own after the skin, because few skins have them and the knight is seen first.
/// </summary>
internal class SkinSpells {
    /// <summary>
    /// The names of the files, which are the same as for the mod Custom Knight.
    /// </summary>
    public static readonly string[] FileNames = ["VS.png", "Wraiths.png", "VoidSpells.png"];

    /// <summary>
    /// The size of each length.
    /// </summary>
    private const int HeaderSize = 4;

    /// <summary>
    /// The images in the order of <see cref="FileNames"/>, each null if the skin does not have it.
    /// </summary>
    public byte[][] Images { get; private set; }

    /// <summary>
    /// All bytes that are sent.
    /// </summary>
    public byte[] Data { get; private set; }

    /// <summary>
    /// The hash of <see cref="Data"/>.
    /// </summary>
    public string Hash { get; private set; }

    private SkinSpells() {
    }

    /// <summary>
    /// Make the package from the files of a skin.
    /// </summary>
    /// <param name="files">The content of the files in the order of <see cref="FileNames"/>, each null if there is none.
    /// </param>
    /// <param name="problem">Why they can't be shared, or null.</param>
    /// <returns>The package, or null if they can't be shared.</returns>
    public static SkinSpells Create(byte[][] files, out string problem) {
        problem = null;
        var images = new byte[FileNames.Length][];
        for (var i = 0; i < images.Length; i++) {
            if (files[i] != null && !PngFile.TryGetImage(files[i], out images[i], out problem)) {
                problem = $"{FileNames[i]} {problem}";
                return null;
            }
        }

        var size = images.Sum(image => HeaderSize + (long) (image?.Length ?? 0));
        if (size > SkinPackage.MaxSize) {
            problem = $"they are too large ({size / 1024f / 1024f:0.0} MB, at most {SkinPackage.MaxSize / 1024 / 1024} MB)";
            return null;
        }

        var data = new MemoryStream((int) size);
        foreach (var image in images) {
            data.Write(BitConverter.GetBytes(image?.Length ?? 0), 0, HeaderSize);
            data.Write(image ?? [], 0, image?.Length ?? 0);
        }

        var bytes = data.ToArray();
        return new SkinSpells { Images = images, Data = bytes, Hash = SkinPackage.GetHash(bytes) };
    }

    /// <summary>
    /// Check and read a package that another player sent.
    /// </summary>
    /// <param name="data">The received bytes.</param>
    /// <param name="hash">The hash that it should have.</param>
    /// <param name="problem">What is wrong with it, or null.</param>
    /// <returns>The package, or null if something is wrong with it.</returns>
    public static SkinSpells Read(byte[] data, string hash, out string problem) {
        if (data.Length > SkinPackage.MaxSize || SkinPackage.GetHash(data) != hash) {
            problem = "the data does not match its hash";
            return null;
        }

        problem = "the data is not the spells of a skin";
        var files = new byte[FileNames.Length][];
        var position = 0;
        for (var i = 0; i < files.Length; i++) {
            if (data.Length - position < HeaderSize) {
                return null;
            }

            var length = BitConverter.ToInt32(data, position);
            position += HeaderSize;
            if (length < 0 || length > data.Length - position) {
                return null;
            }

            if (length > 0) {
                files[i] = new byte[length];
                Array.Copy(data, position, files[i], 0, length);
                position += length;
            }
        }

        // This checks the images. Parts that the sender should have left out change the hash
        var spells = Create(files, out problem);
        if (spells != null && spells.Hash != hash) {
            problem = "the images have parts that don't belong there";
            return null;
        }

        return spells;
    }
}
