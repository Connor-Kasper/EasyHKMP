// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Hkmp.Game.Client.Skin.Design;
using Hkmp.Game.SkinSharing;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The skins that everyone has: characters, and the normal knight with another color of cloak. Each game draws them onto its
/// own textures, so they need no files and are not sent.
/// </summary>
internal static class BuiltInSkins {
    /// <summary>
    /// The brightness of the cloak in the normal texture, which gets exactly the color of the skin.
    /// </summary>
    private const float CloakBrightness = 82f;

    /// <summary>
    /// The skins. Their IDs are the last ones, so skins in the Skins folder rarely have them already.
    /// </summary>
    public static IReadOnlyList<InstalledSkin> Skins { get; } = [
        ..SkinDesigns.All.Select((design, index) =>
            Create((byte) (249 - index), design.Name, "character", new SkinFiles(design.Design))),
        Create(255, "Crimson", new Color32(184, 44, 56, 255)),
        Create(254, "Azure", new Color32(52, 116, 208, 255)),
        Create(253, "Emerald", new Color32(44, 146, 88, 255)),
        Create(252, "Golden", new Color32(208, 160, 52, 255)),
        Create(251, "Violet", new Color32(132, 74, 184, 255)),
        Create(250, "Rose", new Color32(218, 112, 152, 255))
    ];

    private static InstalledSkin Create(byte id, string name, Color32 color) =>
        Create(id, name, "color", new SkinFiles(color));

    private static InstalledSkin Create(byte id, string name, string kind, SkinFiles files) => new() {
        Id = id,
        Name = name,
        Files = files,
        // The same in every game, so others know which skin it is
        Hash = SkinPackage.GetHash(Encoding.UTF8.GetBytes($"Easy HKMP {kind} {name}"))
    };

    /// <summary>
    /// Make a small image of a skin. Most of the work is done on another thread.
    /// </summary>
    /// <param name="image">The image of the normal knight, with frames of the same size next to each other.</param>
    /// <param name="frameCount">The number of frames.</param>
    /// <param name="files">The skin.</param>
    /// <param name="onCreated">Called with the image.</param>
    public static IEnumerator Create(RenderTexture image, int frameCount, SkinFiles files, Action<Texture2D> onCreated) {
        var result = new Texture2D(image.width, image.height, TextureFormat.RGBA32, false);
        var activeTexture = RenderTexture.active;
        RenderTexture.active = image;
        result.ReadPixels(new Rect(0f, 0f, image.width, image.height), 0, 0, false);
        RenderTexture.active = activeTexture;

        var pixels = result.GetRawTextureData();
        // These can only be read on this thread
        int imageWidth = image.width, imageHeight = image.height;
        var width = imageWidth / frameCount;
        var task = Task.Run(() => {
            for (var i = 0; i < (files.Design == null ? 1 : frameCount); i++) {
                int[] corners = [i * width, 0, (i + 1) * width, 0, i * width, imageHeight];
                Draw("", pixels, imageWidth, corners, files, $"preview {i} {imageWidth}x{imageHeight}");
            }
        });
        while (!task.IsCompleted) {
            yield return null;
        }

        if (task.IsFaulted) {
            Logger.Error($"Could not draw the preview of a built-in skin:\n{task.Exception}");
        }

        result.LoadRawTextureData(pixels);
        result.Apply(false, true);
        onCreated.Invoke(result);
    }

    /// <summary>
    /// Draw a skin onto a picture.
    /// </summary>
    /// <param name="name">The name of the sprite.</param>
    /// <param name="pixels">The pixels of a part of the texture.</param>
    /// <param name="width">The width of that part.</param>
    /// <param name="corners">Where the sprite is in that part, see <see cref="SkinFrame"/>.</param>
    /// <param name="files">The skin.</param>
    /// <param name="key">A text that only this picture has.</param>
    public static void Draw(string name, byte[] pixels, int width, int[] corners, SkinFiles files, string key) {
        if (files.Design == null) {
            Recolor(pixels, files.Color!.Value);
            return;
        }

        var frame = new SkinFrame(name, pixels, width, corners);
        SkinArtist.Draw(frame, HeadPose.Find(frame, key), files.Design);
        frame.Write(pixels);
    }

    /// <summary>
    /// Change the color of everything that is as blue as the cloak. The face, the nail and the outlines are gray.
    /// </summary>
    private static void Recolor(byte[] pixels, Color32 color) {
        for (var i = 0; i < pixels.Length; i += 4) {
            var pixel = new Color32(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
            if (pixel.a == 0 || pixel.b <= pixel.r) {
                continue;
            }

            var part = ((float) (pixel.b - pixel.r) / pixel.b - 0.08f) / 0.14f;
            if (part <= 0f) {
                continue;
            }

            part = System.Math.Min(part, 1f);
            var brightness = (0.3f * pixel.r + 0.59f * pixel.g + 0.11f * pixel.b) / CloakBrightness;
            pixels[i] = Mix(pixel.r, color.r * brightness, part);
            pixels[i + 1] = Mix(pixel.g, color.g * brightness, part);
            pixels[i + 2] = Mix(pixel.b, color.b * brightness, part);
        }
    }

    private static byte Mix(byte from, float to, float part) => (byte) System.Math.Min(255f, from + (to - from) * part);
}
