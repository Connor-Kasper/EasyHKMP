// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Networking.Steam;

/// <summary>
/// Decides when to try again if Steam could not create the lobby of the host. Nothing in here calls Steam.
/// </summary>
internal sealed class HostLobbyRetry {
    /// <summary>
    /// The times in seconds before each new try.
    /// </summary>
    private static readonly int[] Delays = [5, 15];

    /// <summary>
    /// How many of the times were used.
    /// </summary>
    private int _numUsed;

    /// <summary>
    /// Start from the beginning, for a new game or a new connection to Steam.
    /// </summary>
    public void Reset() => _numUsed = 0;

    /// <summary>
    /// Get the time in seconds until the next try after one failed, or null to give up.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account, which another try would not change.</param>
    public int? GetNextDelay(bool isRefused) => isRefused || _numUsed >= Delays.Length ? null : Delays[_numUsed++];
}
