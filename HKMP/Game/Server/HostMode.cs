// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Game.Server;

/// <summary>
/// The ways in which a player can host a game.
/// </summary>
internal enum HostMode {
    /// <summary>
    /// Steam friends of the host can join, and anyone with the join code.
    /// </summary>
    SteamFriends,

    /// <summary>
    /// Only players with the join code or a Steam invite can join.
    /// </summary>
    CodeOnly,

    /// <summary>
    /// Players connect using the IP address and port of the host, without Steam.
    /// </summary>
    Direct
}
