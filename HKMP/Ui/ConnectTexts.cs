// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Client;

namespace Hkmp.Ui;

/// <summary>
/// The ways to join a game.
/// </summary>
internal enum JoinKind {
    /// <summary>
    /// Our own game, that we are hosting.
    /// </summary>
    OwnGame,
    /// <summary>
    /// Over Steam: through the friend list, an invite or a code.
    /// </summary>
    Steam,
    /// <summary>
    /// Without Steam, with a code that has the IP address of the host in it.
    /// </summary>
    Code,
    /// <summary>
    /// With an IP address that the player entered.
    /// </summary>
    Address
}

/// <summary>
/// The messages about joining games.
/// </summary>
internal static class ConnectTexts {
    public const string SteamUnavailable =
        "Steam is not available.\nStart the game through Steam, or use an IP address.";

    public const string SteamOffline = "Steam is offline on this PC.\nGo online in Steam, then try again.";

    /// <summary>
    /// Only for when Steam itself says so, also for the host.
    /// </summary>
    public const string SteamRefused =
        "Steam refused: this account has no licence for the game.\nIf you own it, restart Steam and start the game there.";

    /// <summary>
    /// For the host if nobody can join, because the join code needs Steam too. Going online may restart Steam, and the game may
    /// not notice that.
    /// </summary>
    public const string HostSteamOffline =
        "Steam is offline on this PC, so friends can't join.\nGo online in Steam. If they still can't join, restart the game.";

    /// <summary>
    /// For the host if friends can't find the game through Steam, but the join code works.
    /// </summary>
    public const string InvitesFailed =
        "Steam invites and the friend list don't work right now.\nFriends can still join: pause the game and copy your code.";

    public const string NoFriends =
        "No open game of a friend found. This list updates by itself.\nFriend not here? Ask for an invite or the join code.";

    public const string LeaveFirst = "Leave this game first, then accept the invite again.";

    public const string FindingGame = "Finding your friend's game...";

    /// <summary>
    /// The response of Steam for a lobby that does not exist (anymore).
    /// </summary>
    private const uint LobbyDoesNotExist = 2;

    /// <summary>
    /// Get the text while we are connecting.
    /// </summary>
    /// <param name="kind">How the player joins.</param>
    /// <param name="seconds">For how many seconds we have been connecting.</param>
    public static string GetConnecting(JoinKind kind, int seconds) {
        var text = seconds switch {
            <= 0 => "Connecting...",
            1 => "Connecting... 1 second.",
            _ => $"Connecting... {seconds} seconds."
        };

        // The others are much faster
        return kind == JoinKind.Steam ? $"{text}\nThis can take up to a minute." : text;
    }

    /// <summary>
    /// Get the text for when connecting failed.
    /// </summary>
    /// <param name="reason">Why it failed.</param>
    /// <param name="kind">How the player tried to join.</param>
    /// <param name="isSteamOnline">Whether Steam has a connection to its servers.</param>
    /// <param name="hostMessage">The message of the host, if there is one.</param>
    public static string GetFailed(
        ConnectionFailedReason reason,
        JoinKind kind,
        bool isSteamOnline,
        string hostMessage
    ) => reason switch {
        ConnectionFailedReason.InvalidAddons =>
            "You and the host have different HKMP add-ons.\nInstall the same ones. The chat lists what differs.",
        ConnectionFailedReason.Other when !string.IsNullOrEmpty(hostMessage) => hostMessage,
        ConnectionFailedReason.SteamRefused => SteamRefused,
        ConnectionFailedReason.SteamUnreachable when !isSteamOnline => SteamOffline,
        ConnectionFailedReason.SteamUnreachable =>
            "Steam could not reach your friend. Are they still hosting?\n" +
            "If so, they pick \"People without Steam too\" and send a code.",
        ConnectionFailedReason.HostSilent =>
            "Your friend's PC was reached, but no game answered there.\n" +
            "Ask them to host again. Do you both have the newest version?",
        ConnectionFailedReason.TimedOut when kind == JoinKind.Code =>
            "No answer from the host. Check that they are still hosting,\n" +
            "and that they allowed the game in the Windows firewall.",
        ConnectionFailedReason.TimedOut when kind == JoinKind.Address =>
            "No answer from that address.\nCheck the IP and port, and that the host's router allows it.",
        _ when kind == JoinKind.OwnGame => "Could not start hosting. Restart the game and try again.",
        _ when kind == JoinKind.Address => "Could not connect. Check your internet connection and the address.",
        _ => "Could not connect.\nCheck your internet connection and try again."
    };

    /// <summary>
    /// Get the text for when Steam could not open the game of a friend.
    /// </summary>
    /// <param name="response">The response of Steam, or null if there was none.</param>
    /// <param name="isSteamOnline">Whether Steam has a connection to its servers.</param>
    public static string GetLobbyFailed(uint? response, bool isSteamOnline) => response switch {
        LobbyDoesNotExist => "That game is no longer open. Ask your friend to host again.",
        _ when !isSteamOnline => SteamOffline,
        null => "Steam did not answer. Try again, or ask for the join code.",
        _ => $"Steam could not open that game ({response}).\nAsk your friend for the join code."
    };

    /// <summary>
    /// Get the text for the host for when friends can't find the game through Steam.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account.</param>
    /// <param name="isSteamOnline">Whether Steam is running and has a connection to its servers.</param>
    /// <param name="codeNeedsSteam">Whether the join code only works over Steam.</param>
    public static string GetHostFailed(bool isRefused, bool isSteamOnline, bool codeNeedsSteam) =>
        isRefused ? SteamRefused :
        codeNeedsSteam && !isSteamOnline ? HostSteamOffline :
        InvitesFailed;
}
