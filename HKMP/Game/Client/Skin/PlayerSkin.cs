// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Data class for player skin textures.
/// </summary>
internal class PlayerSkin {
    /// <summary>
    /// The knight texture for the skin, or null if it is not loaded.
    /// </summary>
    public Texture KnightTexture { get; set; }

    /// <summary>
    /// The sprint texture for the skin, or null if it does not have it or it is not loaded.
    /// </summary>
    public Texture SprintTexture { get; set; }

    /// <summary>
    /// The files of the skin, or null if it is the default skin.
    /// </summary>
    public SkinFiles Files { get; set; }

    /// <summary>
    /// The textures for spells in the order of <see cref="SkinSharing.SkinSpells.FileNames"/>, each null if the skin does not
    /// have it. Null if it has none at all or they are not loaded.
    /// </summary>
    public Texture[] SpellTextures { get; set; }

    /// <summary>
    /// Whether loading the textures for spells was started.
    /// </summary>
    public bool AreSpellsRequested { get; set; }

    /// <summary>
    /// The look of the crystal dash, or null if it is the normal one.
    /// </summary>
    public DashLook Dash { get; set; }

    /// <summary>
    /// Whether the textures are still being loaded.
    /// </summary>
    public bool IsLoading { get; set; }

    /// <summary>
    /// The drawings of the textures of a built-in skin. They can continue after the skin is loaded.
    /// </summary>
    public SkinDrawing[] Drawings { get; set; } = [];

    /// <summary>
    /// Whether the memory was freed.
    /// </summary>
    public bool IsDestroyed { get; private set; }

    /// <summary>
    /// The time at which the skin was used last.
    /// </summary>
    public float LastUse { get; set; }

    /// <summary>
    /// Free the memory of the textures.
    /// </summary>
    public void Destroy() {
        IsDestroyed = true;
        foreach (var drawing in Drawings) {
            drawing.Destroy();
        }

        Dash?.Destroy();
        Object.Destroy(KnightTexture);
        Object.Destroy(SprintTexture);
        foreach (var texture in SpellTextures ?? []) {
            Object.Destroy(texture);
        }
    }
}
