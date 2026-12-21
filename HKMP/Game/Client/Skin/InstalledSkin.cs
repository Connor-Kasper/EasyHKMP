// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Game.Client.Skin.Design;
using UnityEngine;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The files of a skin on this computer.
/// </summary>
internal class SkinFiles {
    /// <summary>
    /// The full path of the knight texture, or null if it is a built-in skin.
    /// </summary>
    public string KnightPath { get; }

    /// <summary>
    /// The full path of the sprint texture, or null if the skin does not have one.
    /// </summary>
    public string SprintPath { get; }

    /// <summary>
    /// The full paths of the textures for spells in the order of <see cref="SkinSharing.SkinSpells.FileNames"/>, each null if
    /// there is none. Null if the skin has none at all, or if they were not received yet.
    /// </summary>
    public string[] SpellPaths { get; set; }

    /// <summary>
    /// The hash of the <see cref="SkinSharing.SkinSpells"/>, or null if there are none that can be sent.
    /// </summary>
    public string SpellsHash { get; set; }

    /// <summary>
    /// The color of the cloak, or null if the skin has files or is a character.
    /// </summary>
    public Color32? Color { get; }

    /// <summary>
    /// How the character looks, or null if it is another kind of skin.
    /// </summary>
    public SkinDesign Design { get; }

    /// <summary>
    /// Whether everyone has this skin.
    /// </summary>
    public bool IsBuiltIn => KnightPath == null;

    public SkinFiles(string knightPath, string sprintPath, string[] spellPaths = null) {
        KnightPath = knightPath;
        SprintPath = sprintPath;
        SpellPaths = spellPaths;
    }

    public SkinFiles(Color32 color) {
        Color = color;
    }

    public SkinFiles(SkinDesign design) {
        Design = design;
    }
}

/// <summary>
/// A skin in the Skins folder, or one of those that everyone has.
/// </summary>
internal class InstalledSkin {
    /// <summary>
    /// The ID of the skin on this computer.
    /// </summary>
    public byte Id { get; set; }

    /// <summary>
    /// The name of the folder of the skin.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The files of the skin.
    /// </summary>
    public SkinFiles Files { get; set; }

    /// <summary>
    /// The <see cref="SkinSharing.SkinHash"/>, or null if it is not calculated yet or the skin can't be shared.
    /// </summary>
    public string Hash { get; set; }
}
