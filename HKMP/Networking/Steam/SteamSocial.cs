// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Steamworks;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Steamworks calls about the local user and their friends. Only called through <see cref="SteamP2P"/>, which handles
/// Steam not being available.
/// </summary>
internal static class SteamSocial {
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool IsFriend(ulong steamId) =>
        SteamFriends.HasFriend(new CSteamID(steamId), EFriendFlags.k_EFriendFlagImmediate);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string GetLocalName() => SteamFriends.GetPersonaName();

    /// <summary>
    /// Get the friends in this game that have a lobby we can see. Only hosts stay in a lobby, players that join leave
    /// it right away.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static List<(ulong LobbyId, string Name)> GetJoinableFriends() {
        var result = new List<(ulong, string)>();
        var appId = SteamUtils.GetAppID().m_AppId;

        var count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
        for (var i = 0; i < count; i++) {
            var friend = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
            if (SteamFriends.GetFriendGamePlayed(friend, out var game)
                && game.m_gameID.AppID().m_AppId == appId
                && game.m_steamIDLobby.IsValid()
            ) {
                result.Add((game.m_steamIDLobby.m_SteamID, SteamFriends.GetFriendPersonaName(friend)));
            }
        }

        return result;
    }
}
