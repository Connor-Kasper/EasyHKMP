// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Game.Settings;

/// <summary>
/// A skin that the player saved to find it again quickly.
/// </summary>
internal class SkinPreset {
    /// <summary>
    /// The name of the skin, or null for the default skin.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The hash of its files, or null if it is not known.
    /// </summary>
    public string Hash { get; set; }
}
