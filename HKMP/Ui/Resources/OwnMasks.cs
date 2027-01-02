// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.Client.Skin.Design;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Ui.Resources;

/// <summary>
/// Gives the masks in our own health bar the look of our character. The game goes on showing the same pictures of its masks,
/// only these few are taken from a small texture of ours.
/// </summary>
internal static class OwnMasks {
    /// <summary>
    /// The pictures of the game that have another look right now, with what they had before.
    /// </summary>
    private static readonly Dictionary<tk2dSpriteDefinition, (Vector2[] Uvs, Material Material)> Changed = new();

    /// <summary>
    /// The health bar with these pictures. It is loaded again when the game goes back to the main menu.
    /// </summary>
    private static GameObject _healthBar;

    private static MaskLook _look;
    private static Material _material;

    /// <summary>
    /// Give the masks another look.
    /// </summary>
    /// <param name="look">The look, or null for the normal masks.</param>
    public static void SetLook(MaskLook look) {
        var cameras = GameCameras.instance;
        var healthBar = cameras ? cameras.hudCanvas : null;
        if (look == _look && (look == null || healthBar == _healthBar && Changed.Count > 0)) {
            return;
        }

        var lastMaterial = _material;
        Reset();
        _look = look;
        _healthBar = healthBar;

        if (look != null) {
            Apply(look);
        }

        if (healthBar) {
            // Those that are shown now keep their picture until it changes
            foreach (var sprite in healthBar.GetComponentsInChildren<tk2dSprite>(true)) {
                if (sprite.Collection && GetDefinition(sprite) is { } definition &&
                    (Changed.ContainsKey(definition) || lastMaterial && sprite.GetComponent<Renderer>().sharedMaterial == lastMaterial)) {
                    sprite.ForceBuild();
                }
            }
        }

        if (lastMaterial) {
            Object.Destroy(lastMaterial.mainTexture);
            Object.Destroy(lastMaterial);
        }
    }

    /// <summary>
    /// Get where a picture of the game is normally.
    /// </summary>
    public static (Vector2[] Uvs, Texture Sheet) GetOriginal(tk2dSpriteDefinition sprite) => Changed.TryGetValue(sprite, out var original)
        ? (original.Uvs, HudSkin.GetOriginal(original.Material.mainTexture))
        : (sprite.uvs, HudSkin.GetOriginal(sprite.material.mainTexture));

    private static tk2dSpriteDefinition GetDefinition(tk2dSprite sprite) {
        var definitions = sprite.Collection.inst.spriteDefinitions;
        return sprite.spriteId >= 0 && sprite.spriteId < definitions.Length ? definitions[sprite.spriteId] : null;
    }

    private static void Reset() {
        foreach (var pair in Changed) {
            pair.Key.uvs = pair.Value.Uvs;
            pair.Key.materialInst = pair.Value.Material;
        }

        Changed.Clear();
        _material = null;
    }

    private static void Apply(MaskLook look) {
        var sprites = GameMasks.FindClip(GameMasks.FullClip)?.frames
            .Select(frame => frame.spriteCollection.inst.spriteDefinitions[frame.spriteId])
            .Distinct()
            .Where(sprite => sprite.materialInst && sprite.material && sprite.uvs.Length == sprite.positions.Length)
            .ToList();
        if (sprites == null || sprites.Count == 0) {
            Logger.Warn("The health bar has no masks that can be changed");
            return;
        }

        var sheet = new List<byte>();
        foreach (var sprite in sprites) {
            var pixels = GameMasks.CopyPixels(sprite);
            if (pixels == null) {
                return;
            }

            look.Draw(pixels, GameMasks.Pixels);
            sheet.AddRange(pixels);
        }

        _material = new Material(sprites[0].materialInst) { mainTexture = GameMasks.CreateTexture(sheet.ToArray(), sprites.Count) };
        for (var i = 0; i < sprites.Count; i++) {
            var row = i;
            Changed[sprites[i]] = (sprites[i].uvs, sprites[i].materialInst);
            sprites[i].uvs = sprites[i].positions.Select(position => {
                var place = GameMasks.GetPlace(position);
                return new Vector2(place.x, (place.y + row) / sprites.Count);
            }).ToArray();
            sprites[i].materialInst = _material;
        }
    }
}
