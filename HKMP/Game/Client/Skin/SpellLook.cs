// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Game.SkinSharing;
using UnityEngine;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The textures for the spells and the healing of players. The game draws them all from three images, which the effects of
/// all players share.
/// </summary>
internal static class SpellLook {
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");

    /// <summary>
    /// The effects of our own player that use the images in the order of <see cref="SkinSpells.FileNames"/>.
    /// </summary>
    private static readonly string[] EffectPaths = ["Focus Effects/Heal Anim", "Spells/Scr Heads", "Spells/Scr Heads 2"];

    /// <summary>
    /// The materials with the images. They are not looked up until a skin has textures for them.
    /// </summary>
    private static readonly Material[] Materials = new Material[EffectPaths.Length];

    /// <summary>
    /// The normal textures of the <see cref="Materials"/>.
    /// </summary>
    private static readonly Texture[] NormalTextures = new Texture[EffectPaths.Length];

    /// <summary>
    /// Whether our own player has textures for spells, so the materials don't have the normal ones.
    /// </summary>
    public static bool IsOwnUsed { get; private set; }

    /// <summary>
    /// Set the textures for the spells of a player.
    /// </summary>
    /// <param name="playerObject">The object of our own player or another one.</param>
    /// <param name="textures">The <see cref="PlayerSkin.SpellTextures"/> of their skin.</param>
    public static void Set(GameObject playerObject, Texture[] textures) {
        if (!HeroController.instance || playerObject != HeroController.instance.gameObject) {
            if (playerObject.TryGetComponent<Holder>(out var holder)) {
                holder.Textures = textures;
            } else if (textures != null) {
                playerObject.AddComponent<Holder>().Textures = textures;
            }

            return;
        }

        if (textures == null && !IsOwnUsed) {
            return;
        }

        FindMaterials();
        IsOwnUsed = textures != null;
        for (var i = 0; i < Materials.Length; i++) {
            if (Materials[i]) {
                Materials[i].mainTexture = GetTexture(textures, i);
            }
        }
    }

    /// <summary>
    /// Let an effect of another player, which is a copy of one of ours, look like their skin instead of like ours.
    /// </summary>
    /// <param name="effect">The effect.</param>
    /// <param name="playerObject">The object of the other player.</param>
    public static void Dress(GameObject effect, GameObject playerObject) {
        playerObject.TryGetComponent<Holder>(out var holder);
        if (!IsOwnUsed && (!holder || holder.Textures == null)) {
            return;
        }

        FindMaterials();
        foreach (var sprite in effect.GetComponentsInChildren<tk2dBaseSprite>(true)) {
            Dress(sprite, holder);
        }
    }

    /// <summary>
    /// Let something of the game that uses the same images, such as an enemy, keep the normal ones.
    /// </summary>
    public static void KeepNormal(tk2dBaseSprite sprite) {
        Dress(sprite, null);
    }

    private static void Dress(tk2dBaseSprite sprite, Holder holder) {
        if (!sprite.TryGetComponent<Dressed>(out var dressed)) {
            dressed = sprite.gameObject.AddComponent<Dressed>();
            dressed.Sprite = sprite;

            // An animation can change between the images
            sprite.SpriteChanged += dressed.OnSpriteChanged;
        }

        dressed.Player = holder;
        dressed.OnSpriteChanged(sprite);
    }

    /// <summary>
    /// Find the materials on our own player. The game can have loaded them again since the last time.
    /// </summary>
    private static void FindMaterials() {
        for (var i = 0; i < EffectPaths.Length; i++) {
            if (Materials[i]) {
                continue;
            }

            var effect = HeroController.instance ? HeroController.instance.transform.Find(EffectPaths[i]) : null;
            var sprite = effect ? effect.GetComponent<tk2dBaseSprite>() : null;
            Materials[i] = sprite ? GetMaterial(sprite) : null;
            NormalTextures[i] = Materials[i] ? Materials[i].mainTexture : null;
        }
    }

    private static Material GetMaterial(tk2dBaseSprite sprite) =>
        sprite.Collection ? sprite.Collection.spriteDefinitions[sprite.spriteId].material : null;

    private static Texture GetTexture(Texture[] textures, int index) {
        var texture = textures?[index];
        return texture ? texture : NormalTextures[index];
    }

    /// <summary>
    /// Remembers the textures on the object of another player.
    /// </summary>
    private class Holder : MonoBehaviour {
        public Texture[] Textures { get; set; }
    }

    /// <summary>
    /// A sprite that should not have the textures of our own player.
    /// </summary>
    private class Dressed : MonoBehaviour {
        private static MaterialPropertyBlock _properties;

        public tk2dBaseSprite Sprite { get; set; }

        /// <summary>
        /// The player whose textures it has, or null for the normal ones.
        /// </summary>
        public Holder Player { get; set; }

        private Texture _texture;

        public void OnSpriteChanged(tk2dBaseSprite sprite) {
            var material = GetMaterial(sprite);
            if (!material) {
                return;
            }

            var index = System.Array.IndexOf(Materials, material);
            var texture = index < 0 ? material.mainTexture : GetTexture(Player ? Player.Textures : null, index);
            var renderer = GetComponent<Renderer>();
            if (texture == _texture || !texture || !renderer) {
                return;
            }

            _texture = texture;
            _properties ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_properties);
            _properties.SetTexture(MainTexture, texture);
            renderer.SetPropertyBlock(_properties);
        }
    }
}
