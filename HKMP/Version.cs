// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
namespace Hkmp;

/// <summary>
/// Static class that stores the version.
/// </summary>
internal static class Version {
    /// <summary>
    /// The version as a string.
    /// </summary>
    public const string String = "3.0.0-easy16";

    /// <summary>
    /// The version of Hollow Knight that this build is for.
    /// </summary>
#if GAME_12620
    public const string Game = "1.5.12620";
#else
    public const string Game = "1.5.78";
#endif
}
