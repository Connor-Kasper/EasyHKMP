// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Util;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The health and soul in the corner with the pictures of our own skin. The files have the names that Custom Knight uses, so the
/// skins that are made for it work here too. Nobody else sees them, so they are not sent.
/// </summary>
internal static class HudSkin {
    /// <summary>
    /// The names of the files: all pictures of the health bar and the frame, the full soul vessel, and the soul in it.
    /// </summary>
    public static readonly string[] FileNames = ["Hud.png", "OrbFull.png", "Liquid.png"];

    private const int Sheet = 0;
    private const int Orb = 1;
    private const int Liquid = 2;

    /// <summary>
    /// The names of the objects with these pictures, and of the glow of the full vessel, which has the normal shape.
    /// </summary>
    private const string MaskName = "Health 1";
    private const string OrbName = "Orb Full";
    private const string LiquidName = "Liquid";
    private const string PulseName = "Pulse Sprite";

    /// <summary>
    /// The materials that have another texture right now, with the one they had before.
    /// </summary>
    private static readonly Dictionary<Material, Texture> Materials = new();

    /// <summary>
    /// The images that have another sprite right now, with the one they had before.
    /// </summary>
    private static readonly Dictionary<SpriteRenderer, Sprite> Images = new();

    /// <summary>
    /// The glows that are hidden right now.
    /// </summary>
    private static readonly List<SpriteRenderer> Hidden = [];

    private static readonly Texture2D[] Textures = new Texture2D[3];
    private static Sprite _orbSprite;

    /// <summary>
    /// The skin of the local player, or null for the default skin.
    /// </summary>
    private static SkinFiles _files;

    /// <summary>
    /// Set the skin of the local player. Called again when they enter a world, because the health bar can be a new one.
    /// </summary>
    /// <param name="files">The files of the skin, or null for the default skin.</param>
    public static void SetSkin(SkinFiles files) {
        if (files is { IsBuiltIn: true }) {
            files = null;
        }

        if (files == _files) {
            Apply();
            return;
        }

        Reset();
        _files = files;
        if (files != null) {
            MonoBehaviourUtil.Instance.StartCoroutine(Load(files));
        }
    }

    /// <summary>
    /// Get the normal texture for one that a material of the health bar has right now.
    /// </summary>
    public static Texture GetOriginal(Texture texture) {
        foreach (var pair in Materials) {
            if (texture && pair.Key && pair.Key.mainTexture == texture) {
                return pair.Value;
            }
        }

        return texture;
    }

    private static IEnumerator Load(SkinFiles files) {
        var paths = SkinLoader.FindHudTextures(files);
        for (var i = 0; i < paths.Length; i++) {
            if (paths[i] == null) {
                continue;
            }

            Texture2D loaded = null;
            yield return TextureUtil.LoadFile(paths[i], texture => loaded = texture);

            if (_files != files) {
                Object.Destroy(loaded);
                yield break;
            }

            Textures[i] = loaded;
        }

        Apply();
    }

    private static void Apply() {
        var cameras = GameCameras.instance;
        if (_files == null || !cameras || !cameras.hudCanvas) {
            return;
        }

        var sprites = cameras.hudCanvas.GetComponentsInChildren<tk2dSprite>(true);
        SetTexture(sprites, MaskName, Textures[Sheet]);
        SetTexture(sprites, LiquidName, Textures[Liquid]);

        if (!Textures[Orb]) {
            return;
        }

        foreach (var image in cameras.hudCanvas.GetComponentsInChildren<SpriteRenderer>(true)) {
            if (image.name == OrbName && image.sprite && !Images.ContainsKey(image)) {
                var texture = Textures[Orb];
                if (!_orbSprite) {
                    _orbSprite = Sprite.Create(
                        texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f),
                        image.sprite.pixelsPerUnit
                    );
                }

                Images[image] = image.sprite;
                image.sprite = _orbSprite;
            } else if (image.name == PulseName && image.enabled) {
                Hidden.Add(image);
                image.enabled = false;
            }
        }
    }

    /// <summary>
    /// Give the pictures with the given name, and all others from the same image, another texture.
    /// </summary>
    private static void SetTexture(IEnumerable<tk2dSprite> sprites, string name, Texture texture) {
        var sprite = sprites.FirstOrDefault(sprite => sprite.name == name && sprite.Collection);
        if (!texture || !sprite) {
            return;
        }

        var definition = sprite.GetCurrentSpriteDef();
        foreach (var material in new[] { definition.material, definition.materialInst }) {
            if (material && material.mainTexture != texture) {
                Materials[material] = material.mainTexture;
                material.mainTexture = texture;
            }
        }
    }

    private static void Reset() {
        foreach (var pair in Materials.Where(pair => pair.Key)) {
            pair.Key.mainTexture = pair.Value;
        }

        foreach (var pair in Images.Where(pair => pair.Key)) {
            pair.Key.sprite = pair.Value;
        }

        foreach (var image in Hidden.Where(image => image)) {
            image.enabled = true;
        }

        Materials.Clear();
        Images.Clear();
        Hidden.Clear();

        if (_orbSprite) {
            Object.Destroy(_orbSprite);
        }

        for (var i = 0; i < Textures.Length; i++) {
            if (Textures[i]) {
                Object.Destroy(Textures[i]);
            }

            Textures[i] = null;
        }

        _orbSprite = null;
    }
}
