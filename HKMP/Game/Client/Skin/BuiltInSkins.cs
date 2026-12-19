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
using Object = UnityEngine.Object;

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
    /// Make a texture for a skin. Most of the work is done on other threads.
    /// </summary>
    /// <param name="texture">The normal texture.</param>
    /// <param name="sprites">All pictures in the texture.</param>
    /// <param name="files">The skin.</param>
    /// <param name="onCreated">Called with the new texture, unless it could not be made.</param>
    public static IEnumerator Create(
        Texture texture,
        IEnumerable<tk2dSpriteDefinition> sprites,
        SkinFiles files,
        Action<Texture2D> onCreated
    ) {
        // Textures of the game can't be read directly
        var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(texture, target);
        var result = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false) {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = texture.filterMode
        };

        // In parts, because reading all at once holds up the game
        const int partHeight = 512;
        for (var y = 0; y < texture.height; y += partHeight) {
            var activeTexture = RenderTexture.active;
            RenderTexture.active = target;
            result.ReadPixels(new Rect(0f, y, texture.width, Mathf.Min(partHeight, texture.height - y)), 0, y, false);
            RenderTexture.active = activeTexture;
            yield return null;
        }

        RenderTexture.ReleaseTemporary(target);

        var pixels = result.GetRawTextureData();
        var width = texture.width;
        var areas = files.Design == null ? null : GetAreas(sprites, texture);
        var task = Task.Run(() => {
            if (files.Design == null) {
                Recolor(pixels, files.Color!.Value);
            } else {
                Draw(pixels, width, areas, files.Design);
            }
        });
        while (!task.IsCompleted) {
            yield return null;
        }

        if (task.IsFaulted) {
            Logger.Error($"Could not make a built-in skin:\n{task.Exception}");
            Object.Destroy(result);
            yield break;
        }

        result.LoadRawTextureData(pixels);
        yield return null;
        result.Apply(false, true);
        onCreated.Invoke(result);
    }

    /// <summary>
    /// Make a small image of a skin at once.
    /// </summary>
    /// <param name="image">The image of the normal knight, with frames of the same size next to each other.</param>
    /// <param name="frameCount">The number of frames.</param>
    /// <param name="files">The skin.</param>
    public static Texture2D Create(RenderTexture image, int frameCount, SkinFiles files) {
        var result = new Texture2D(image.width, image.height, TextureFormat.RGBA32, false);
        var activeTexture = RenderTexture.active;
        RenderTexture.active = image;
        result.ReadPixels(new Rect(0f, 0f, image.width, image.height), 0, 0, false);
        RenderTexture.active = activeTexture;

        var pixels = result.GetRawTextureData();
        if (files.Design == null) {
            Recolor(pixels, files.Color!.Value);
        } else {
            var width = image.width / frameCount;
            Draw(
                pixels,
                image.width,
                Enumerable.Range(0, frameCount).Select(i => (
                    "", new[] { i * width, 0, (i + 1) * width, 0, i * width, image.height }
                )).ToList(),
                files.Design
            );
        }

        result.LoadRawTextureData(pixels);
        result.Apply(false, true);
        return result;
    }

    /// <summary>
    /// Get where the pictures are in their texture, see <see cref="SkinFrame"/>.
    /// </summary>
    private static List<(string Name, int[] Corners)> GetAreas(IEnumerable<tk2dSpriteDefinition> sprites, Texture texture) {
        var areas = new List<(string Name, int[] Corners)>();
        var known = new HashSet<string>();
        foreach (var sprite in sprites) {
            if (sprite.uvs is not { Length: 4 }) {
                continue;
            }

            var corners = new int[6];
            for (var i = 0; i < 3; i++) {
                corners[i * 2] = Mathf.RoundToInt(sprite.uvs[i].x * texture.width);
                corners[i * 2 + 1] = Mathf.RoundToInt(sprite.uvs[i].y * texture.height);
            }

            // Some pictures are empty and not really in the texture, and some are used more than once
            var isInside = Enumerable.Range(0, 6).All(i =>
                corners[i] >= 0 && corners[i] <= (i % 2 == 0 ? texture.width : texture.height)
            );
            var isRectangle = corners[0] == corners[2] != (corners[1] == corners[3]) &&
                              corners[0] == corners[4] != (corners[1] == corners[5]);
            if (isInside && isRectangle && known.Add(string.Join(",", corners))) {
                areas.Add((sprite.name ?? "", corners));
            }
        }

        return areas;
    }

    /// <summary>
    /// Draw a design onto all pictures in a texture.
    /// </summary>
    private static void Draw(byte[] pixels, int width, List<(string Name, int[] Corners)> areas, SkinDesign design) {
        // The game needs the other processors
        Parallel.ForEach(areas, new ParallelOptions { MaxDegreeOfParallelism = 2 }, area => {
            var frame = new SkinFrame(area.Name, pixels, width, area.Corners);
            SkinArtist.Draw(frame, HeadPose.Find(frame), design);
            frame.Write(pixels);
        });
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
