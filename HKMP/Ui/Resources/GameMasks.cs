// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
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
    private const float Size = 1.6f;

    /// <summary>
    /// The width and height of each picture.
    /// </summary>
    private const int Pixels = 128;

    /// <summary>
    /// The middle of the masks, seen from their object in the health bar.
    /// </summary>
    private static readonly Vector2 Middle = new(-0.04f, 0.17f);

    private static readonly Dictionary<string, Sprite> Pictures = new();

    /// <summary>
    /// A mask that the player has.
    /// </summary>
    public static Sprite Full => Get("Health Idle", "health_full");

    /// <summary>
    /// A mask that the player lost.
    /// </summary>
    public static Sprite Empty => Get("Health Empty", "health_empty");

    /// <summary>
    /// A mask of lifeblood.
    /// </summary>
    public static Sprite Lifeblood => Get("Blue Idle", "health_blue");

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
        var cameras = GameCameras.instance;
        var clip = !cameras || !cameras.hudCanvas
            ? null
            : cameras.hudCanvas.GetComponentsInChildren<tk2dSpriteAnimator>(true)
                .Select(animator => animator.Library ? animator.Library.GetClipByName(clipName) : null)
                .FirstOrDefault(found => found != null && found.frames.Length > 0);
        var shader = Shader.Find("Hidden/BlitCopy") ?? Shader.Find("Sprites/Default");
        if (clip == null || !shader) {
            Logger.Warn($"The health bar has no picture for '{clipName}'");
            return null;
        }

        var frame = clip.frames[0].spriteCollection.spriteDefinitions[clip.frames[0].spriteId];
        var target = RenderTexture.GetTemporary(Pixels, Pixels, 0, RenderTextureFormat.ARGB32);
        var material = new Material(shader) { mainTexture = frame.material.mainTexture };

        var activeTexture = RenderTexture.active;
        RenderTexture.active = target;
        GL.Clear(false, true, Color.clear);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, Pixels, 0f, Pixels);
        material.SetPass(0);
        GL.Begin(GL.TRIANGLES);

        foreach (var index in frame.indices) {
            var position = ((Vector2) frame.positions[index] - Middle) / Size + new Vector2(0.5f, 0.5f);
            GL.TexCoord(frame.uvs[index]);
            GL.Vertex3(position.x * Pixels, position.y * Pixels, 0f);
        }

        GL.End();
        GL.PopMatrix();

        // They are shown smaller, which needs mipmaps to look smooth
        var texture = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, true) {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        texture.ReadPixels(new Rect(0f, 0f, Pixels, Pixels), 0, 0);
        texture.Apply(true, true);

        RenderTexture.active = activeTexture;
        RenderTexture.ReleaseTemporary(target);
        Object.Destroy(material);

        var sprite = Sprite.Create(
            texture, new Rect(0f, 0f, Pixels, Pixels), new Vector2(0.5f, 0.5f), Pixels / Size, 0, SpriteMeshType.FullRect
        );
        sprite.name = clipName;
        return sprite;
    }
}
