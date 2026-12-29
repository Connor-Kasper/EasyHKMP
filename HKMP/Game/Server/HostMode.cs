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
    Direct,

    /// <summary>
    /// Anyone with the join code can join, with or without Steam, because the router of the host passes on a port. Steam
    /// friends of the host can join as well, if the host has Steam.
    /// </summary>
    Internet,

    /// <summary>
    /// Only the hidden copy of the game on this computer joins, for two players with one screen. With the other ways, friends
    /// can join these two players online.
    /// </summary>
    LocalCoop
}
