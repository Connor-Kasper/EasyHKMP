// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Game.Settings;

/// <summary>
/// What is shared and saved while playing together. Chosen by the host.
/// </summary>
public enum SaveMode {
    /// <summary>
    /// Everyone plays on their own save file, with their own enemies and progress.
    /// </summary>
    OwnFiles,

    /// <summary>
    /// Everyone plays on their own save file, but fights the same enemies and bosses.
    /// </summary>
    OwnFilesSharedEnemies,

    /// <summary>
    /// Everyone plays in the world of the host, whose save file also stores the character and location of each
    /// player. The save files of the other players are not used or changed.
    /// </summary>
    SharedWorld
}
