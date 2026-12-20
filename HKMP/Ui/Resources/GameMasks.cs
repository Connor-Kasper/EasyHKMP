// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Skin.Design;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Ui.Resources;

/// <summary>
/// The masks of the health bar of the game as pictures, so that the health of others looks the same as our own.
/// They are taken from the running game, and include a changed health bar.
/// </summary>
internal static class GameMasks {
    /// <summary>
    /// The size of the square around a mask in the units of the game. It has space for the glow of lifeblood.
    /// </summary>
    public const float Size = 1.6f;

    /// <summary>
    /// The width and height of each picture.
    /// </summary>
    public const int Pixels = 128;

    /// <summary>
    /// The middle of the masks, seen from their object in the health bar.
    /// </summary>
    public static readonly Vector2 Middle = new(-0.04f, 0.17f);

    private static readonly Dictionary<string, Sprite> Pictures = new();

    /// <summary>
    /// The pictures of full masks that belong to characters.
    /// </summary>
    private static readonly Dictionary<MaskLook, Sprite> LookPictures = new();

    /// <summary>
    /// The pictures that were copied already, and the textures that they are from. Reading one makes the game wait.
    /// </summary>
    private static readonly Dictionary<tk2dSpriteDefinition, (Texture Sheet, byte[] Pixels)> Copies = new();

    /// <summary>
    /// The name of the animation of a mask that the player has.
    /// </summary>
    public const string FullClip = "Health Idle";

    /// <summary>
    /// A mask that the player has.
    /// </summary>
    public static Sprite Full => Get(FullClip, "health_full");

    /// <summary>
    /// A mask that the player lost.
    /// </summary>
    public static Sprite Empty => Get("Health Empty", "health_empty");

    /// <summary>
    /// A mask of lifeblood.
    /// </summary>
    public static Sprite Lifeblood => Get("Blue Idle", "health_blue");

    /// <summary>
    /// Get a mask that a player has.
    /// </summary>
    /// <param name="look">The look of the masks of the character of the player, or null for the normal one.</param>
    public static Sprite GetFull(MaskLook look) {
        if (look == null) {
            return Full;
        }

        if (!LookPictures.TryGetValue(look, out var picture) || !picture) {
            var clip = FindClip(FullClip);
            var pixels = clip == null ? null : CopyPixels(clip.frames[0].spriteCollection.spriteDefinitions[clip.frames[0].spriteId]);
            if (pixels == null) {
                return Full;
            }

            look.Draw(pixels, Pixels);
            LookPictures[look] = picture = CreateSprite(CreateTexture(pixels, 1), FullClip);
        }

        return picture;
    }

    /// <summary>
    /// Get the first picture of an animation of the health bar.
    /// </summary>
    /// <param name="clipName">The name of the animation.</param>
    /// <param name="replacement">The name of our own picture, in case the game does not have the animation.</param>
    private static Sprite Get(string clipName, string replacement) {
        if (!Pictures.TryGetValue(clipName, out var picture) || !picture) {
            picture = Create(clipName) ?? TextureManager.GetPicture(replacement);
            Pictures[clipName] = picture;
        }

        return picture;
    }

    private static Sprite Create(string clipName) {
        var clip = FindClip(clipName);
        var pixels = clip == null ? null : CopyPixels(clip.frames[0].spriteCollection.spriteDefinitions[clip.frames[0].spriteId]);
        if (pixels == null) {
            Logger.Warn($"The health bar has no picture for '{clipName}'");
            return null;
        }

        return CreateSprite(CreateTexture(pixels, 1), clipName);
    }

    /// <summary>
    /// Find an animation of the health bar.
    /// </summary>
    /// <returns>The animation, or null if there is none.</returns>
    public static tk2dSpriteAnimationClip FindClip(string clipName) {
        var cameras = GameCameras.instance;
        return !cameras || !cameras.hudCanvas
            ? null
            : cameras.hudCanvas.GetComponentsInChildren<tk2dSpriteAnimator>(true)
                .Select(animator => animator.Library ? animator.Library.GetClipByName(clipName) : null)
                .FirstOrDefault(found => found != null && found.frames.Length > 0);
    }

    /// <summary>
    /// Copy a picture of the health bar. The masks are always in the same place of the copy.
    /// </summary>
    /// <param name="sprite">The picture.</param>
    /// <returns>The pixels, or null if it can't be copied.</returns>
    public static byte[] CopyPixels(tk2dSpriteDefinition sprite) {
        // The health bar can have the masks of a character right now
        var (uvs, sheet) = OwnMasks.GetOriginal(sprite);
        if (Copies.TryGetValue(sprite, out var copy) && copy.Sheet == sheet) {
            return (byte[]) copy.Pixels.Clone();
        }

        var shader = Shader.Find("Hidden/BlitCopy") ?? Shader.Find("Sprites/Default");
        if (!shader) {
            return null;
        }

        var target = RenderTexture.GetTemporary(Pixels, Pixels, 0, RenderTextureFormat.ARGB32);
        var material = new Material(shader) { mainTexture = sheet };

        var activeTexture = RenderTexture.active;
        RenderTexture.active = target;
        GL.Clear(false, true, Color.clear);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, Pixels, 0f, Pixels);
        material.SetPass(0);
        GL.Begin(GL.TRIANGLES);

        foreach (var index in sprite.indices) {
            var position = GetPlace(sprite.positions[index]);
            GL.TexCoord(uvs[index]);
            GL.Vertex3(position.x * Pixels, position.y * Pixels, 0f);
        }

        GL.End();
        GL.PopMatrix();

        var texture = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, false);
        texture.ReadPixels(new Rect(0f, 0f, Pixels, Pixels), 0, 0);
        var pixels = texture.GetRawTextureData();

        RenderTexture.active = activeTexture;
        RenderTexture.ReleaseTemporary(target);
        Object.Destroy(material);
        Object.Destroy(texture);
        Copies[sprite] = (sheet, pixels);
        return (byte[]) pixels.Clone();
    }

    /// <summary>
    /// Get where a point of the health bar is in the copy of a picture, from 0 to 1.
    /// </summary>
    public static Vector2 GetPlace(Vector2 position) => (position - Middle) / Size + new Vector2(0.5f, 0.5f);

    /// <summary>
    /// Create a texture from pictures above each other.
    /// </summary>
    /// <param name="pixels">The pixels.</param>
    /// <param name="count">The number of pictures.</param>
    public static Texture2D CreateTexture(byte[] pixels, int count) {
        // They are shown smaller, which needs mipmaps to look smooth
        var texture = new Texture2D(Pixels, Pixels * count, TextureFormat.RGBA32, true) {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        texture.SetPixelData(pixels, 0);
        texture.Apply(true, true);
        return texture;
    }

    private static Sprite CreateSprite(Texture2D texture, string name) {
        var sprite = Sprite.Create(
            texture, new Rect(0f, 0f, Pixels, Pixels), new Vector2(0.5f, 0.5f), Pixels / Size, 0, SpriteMeshType.FullRect
        );
        sprite.name = name;
        return sprite;
    }
}
