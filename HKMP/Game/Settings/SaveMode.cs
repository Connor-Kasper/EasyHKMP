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
    SharedWorld,

    /// <summary>
    /// Like <see cref="SharedWorld"/>, but everyone fights their own enemies and bosses.
    /// </summary>
    SharedWorldOwnEnemies,

    /// <summary>
    /// Like <see cref="SharedWorld"/>, but everyone fights their own bosses.
    /// </summary>
    SharedWorldOwnBosses,

    /// <summary>
    /// Like <see cref="OwnFilesSharedEnemies"/>, but everyone fights their own bosses.
    /// </summary>
    OwnFilesOwnBosses
}

/// <summary>
/// Which enemies players share.
/// </summary>
internal enum EnemyMode {
    /// <summary>
    /// Everyone fights their own enemies and bosses.
    /// </summary>
    Own,

    /// <summary>
    /// Everyone fights the same enemies, but their own bosses and arenas.
    /// </summary>
    SharedOwnBosses,

    /// <summary>
    /// Everyone fights the same enemies and bosses.
    /// </summary>
    Shared
}

/// <summary>
/// Methods for the two choices that make up a <see cref="SaveMode"/>.
/// </summary>
internal static class SaveModeExtensions {
    /// <summary>
    /// Whether everyone plays in the world of the host.
    /// </summary>
    public static bool HasSharedWorld(this SaveMode mode) =>
        mode is SaveMode.SharedWorld or SaveMode.SharedWorldOwnEnemies or SaveMode.SharedWorldOwnBosses;

    /// <summary>
    /// Whether everyone fights the same enemies. Bosses can still be different, see <see cref="HasOwnBosses"/>.
    /// </summary>
    public static bool HasSharedEnemies(this SaveMode mode) => mode.GetEnemyMode() != EnemyMode.Own;

    /// <summary>
    /// Whether everyone fights the same enemies, but their own bosses.
    /// </summary>
    public static bool HasOwnBosses(this SaveMode mode) => mode.GetEnemyMode() == EnemyMode.SharedOwnBosses;

    /// <summary>
    /// Get which enemies players share.
    /// </summary>
    public static EnemyMode GetEnemyMode(this SaveMode mode) => mode switch {
        SaveMode.SharedWorld or SaveMode.OwnFilesSharedEnemies => EnemyMode.Shared,
        SaveMode.SharedWorldOwnBosses or SaveMode.OwnFilesOwnBosses => EnemyMode.SharedOwnBosses,
        _ => EnemyMode.Own
    };

    /// <summary>
    /// Get the mode with the given choices.
    /// </summary>
    public static SaveMode Create(bool sharedWorld, EnemyMode enemyMode) => enemyMode switch {
        EnemyMode.Shared => sharedWorld ? SaveMode.SharedWorld : SaveMode.OwnFilesSharedEnemies,
        EnemyMode.SharedOwnBosses => sharedWorld ? SaveMode.SharedWorldOwnBosses : SaveMode.OwnFilesOwnBosses,
        _ => sharedWorld ? SaveMode.SharedWorldOwnEnemies : SaveMode.OwnFiles
    };
}
