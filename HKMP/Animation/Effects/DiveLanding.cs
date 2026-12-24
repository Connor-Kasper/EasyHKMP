// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Tells the rest of the mod when another player lands after a Desolate Dive or Descending Dark. The game tells every
/// enemy about this, but only for the local player.
/// </summary>
internal static class DiveLanding {
    /// <summary>
    /// The event that the game sends to every enemy when the local player lands.
    /// </summary>
    public const string EventName = "QUAKE FALL END";

    /// <summary>
    /// Event that is called when another player in the room lands.
    /// </summary>
    public static event Action Landed;

    /// <summary>
    /// Another player in the room landed.
    /// </summary>
    public static void Invoke() => Landed?.Invoke();
}
