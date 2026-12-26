// Part of the HKMP Steam P2P fork (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using Hkmp.Ui;
using Hkmp.Util;
using Steamworks;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Steam lobbies, used only to find a host through Steam: the host of a server reachable over Steam P2P creates a
/// friends-only lobby, so friends can use "Join game" in the Steam friends list or accept an invite. Joining the
/// lobby gives the host's SteamID, after which the normal "steam:&lt;SteamID64&gt;" connection is made.
/// </summary>
internal static class SteamLobby {
    /// <summary>
    /// Command line argument and rich presence connect prefix that Steam uses for lobby joins.
    /// </summary>
    private const string ConnectLobbyArgument = "+connect_lobby";

    /// <summary>
    /// Lobby data key holding the host's SteamID64.
    /// </summary>
    private const string HostKey = "hkmp_host";

    /// <summary>
    /// Lobby data key holding the PIN of the session, so invited players do not have to enter the join code.
    /// </summary>
    private const string PinKey = "hkmp_pin";

    private const int MaxLobbyMembers = 16;

    /// <summary>
    /// The time in seconds to wait for Steam to open the lobby of a friend.
    /// </summary>
    private const float JoinTimeout = 15f;

    /// <summary>
    /// The most time in seconds that one frame counts for that. While the game loads, it can stand still for longer, and the
    /// answer of Steam only arrives after that.
    /// </summary>
    private const float MaxFrameTime = 0.25f;

    private static bool _initialized;

    // Steam callbacks must be referenced to not be garbage collected
    private static Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
    private static Callback<GameRichPresenceJoinRequested_t> _richPresenceJoinRequested;
    private static Callback<LobbyEnter_t> _lobbyEnter;
    private static CallResult<LobbyCreated_t> _lobbyCreated;
    private static Callback<SteamServersConnected_t> _steamConnected;

    /// <summary>
    /// The lobby of a friend that we are joining.
    /// </summary>
    private static readonly LobbyJoin CurrentJoin = new();

    /// <summary>
    /// The lobby that we host, or 0 if none.
    /// </summary>
    private static ulong _hostLobby;

    /// <summary>
    /// Whether we want a host lobby (a lobby being created after hosting stopped is left right away).
    /// </summary>
    private static bool _wantHostLobby;

    /// <summary>
    /// Whether Steam is creating a lobby for us. It answers that once it took the request, so there is only one at a time.
    /// </summary>
    private static bool _isCreatingLobby;

    /// <summary>
    /// The type of the lobby that is being created.
    /// </summary>
    private static ELobbyType _createdType;

    /// <summary>
    /// Decides when to try again if the lobby could not be created.
    /// </summary>
    private static readonly HostLobbyRetry HostRetry = new();

    /// <summary>
    /// The routine that waits until the next try, or null.
    /// </summary>
    private static Coroutine _retryCoroutine;

    /// <summary>
    /// Decides what the host is told if friends can't join through Steam.
    /// </summary>
    private static readonly HostFailureMessages FailureMessages = new();

    /// <summary>
    /// Called on the main thread with the host's SteamID64 and the session PIN when the user asked Steam to join a
    /// friend's game.
    /// </summary>
    public static event Action<ulong, uint> JoinHostRequested;

    /// <summary>
    /// Called on the main thread with a message for the user when a lobby could not be joined.
    /// </summary>
    public static event Action<string> JoinFailed;

    /// <summary>
    /// The PIN of the session that we host.
    /// </summary>
    private static uint _hostPin;

    /// <summary>
    /// Whether friends can see and join the lobby without an invite.
    /// </summary>
    private static bool _visibleToFriends;

    /// <summary>
    /// Whether we host a lobby that friends can join.
    /// </summary>
    public static bool IsHostingLobby => _hostLobby != 0;

    /// <summary>
    /// Whether Steam is looking for the game of a friend that we want to join.
    /// </summary>
    public static bool IsJoining => CurrentJoin.IsJoining;

    /// <summary>
    /// Register the Steam callbacks and handle a lobby join passed on the command line (when Steam started the game
    /// to join a friend). Can be called repeatedly, does nothing once initialized or without Steam.
    /// </summary>
    public static void Initialize() {
        if (_initialized) {
            return;
        }

        try {
            if (!SteamP2P.TryInitialize(out var error)) {
                Logger.Info($"Steam lobbies unavailable: {error}");
                return;
            }

            _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnLobbyJoinRequested);
            _richPresenceJoinRequested =
                Callback<GameRichPresenceJoinRequested_t>.Create(OnRichPresenceJoinRequested);
            _lobbyEnter = Callback<LobbyEnter_t>.Create(OnLobbyEnter);
            _lobbyCreated = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
            _steamConnected = Callback<SteamServersConnected_t>.Create(OnSteamConnected);
            _initialized = true;

            Logger.Info("Steam lobbies initialized");

            var commandLineLobby = ParseConnectLobby(string.Join(" ", Environment.GetCommandLineArgs()));
            if (commandLineLobby != 0) {
                Logger.Info($"Joining Steam lobby {commandLineLobby} from the command line");
                JoinLobby(commandLineLobby);
            }
        } catch (Exception e) {
            Logger.Error($"Could not initialize Steam lobbies: {e}");
        }
    }

    /// <summary>
    /// Create a lobby for the server we host, so friends can join through Steam.
    /// </summary>
    /// <param name="pin">The PIN of the session.</param>
    /// <param name="visibleToFriends">Whether friends can join without an invite.</param>
    /// <param name="codeNeedsSteam">Whether the join code only works over Steam.</param>
    public static void CreateHostLobby(uint pin, bool visibleToFriends, bool codeNeedsSteam) {
        CancelJoin();

        _wantHostLobby = true;
        _hostPin = pin;
        _visibleToFriends = visibleToFriends;
        FailureMessages.Reset(codeNeedsSteam);

        RecreateHostLobby();
    }

    /// <summary>
    /// Create the lobby now if we should have one, but don't, because the host wants to invite friends. That is one of the tries
    /// that are left. If they started again each time, a host who keeps pressing the button would never be told what is wrong.
    /// </summary>
    public static void RetryHostLobby() {
        if (!_wantHostLobby || _hostLobby != 0) {
            return;
        }

        FailureMessages.OnAskedAgain();
        StopRetryCoroutine();
        CreateLobby();
    }

    /// <summary>
    /// Leave the lobby we host, if there is one, and create a new one, with all tries again.
    /// </summary>
    private static void RecreateHostLobby() {
        StopRetryCoroutine();
        HostRetry.Reset();
        FailureMessages.Withdraw();

        try {
            LeaveHostLobby();
        } catch (Exception e) {
            Logger.Error($"Could not leave Steam lobby: {e}");
        }

        CreateLobby();
    }

    private static void CreateLobby() {
        // If it is still creating one from before, that one will be used
        if (_isCreatingLobby) {
            return;
        }

        Initialize();
        if (!_initialized) {
            OnHostLobbyFailed(false);
            return;
        }

        try {
            _createdType = GetLobbyType();
            var call = SteamMatchmaking.CreateLobby(_createdType, MaxLobbyMembers);
            if (call == SteamAPICall_t.Invalid) {
                // There will be no answer to this one
                Logger.Warn("Could not create Steam lobby: Steam did not take the request");
                OnHostLobbyFailed(false);
                return;
            }

            _lobbyCreated.Set(call);
            _isCreatingLobby = true;
            Logger.Info($"Creating Steam lobby, visible to friends: {_visibleToFriends}");
        } catch (Exception e) {
            Logger.Error($"Could not create Steam lobby: {e}");
            OnHostLobbyFailed(false);
        }
    }

    private static ELobbyType GetLobbyType() =>
        _visibleToFriends ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypePrivate;

    /// <summary>
    /// Try again later if the lobby could not be created, or tell the host about it.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account.</param>
    private static void OnHostLobbyFailed(bool isRefused) {
        var delay = HostRetry.GetNextDelay(isRefused);
        if (delay != null) {
            Logger.Info($"Trying to create a Steam lobby again in {delay} seconds");
            _retryCoroutine = MonoBehaviourUtil.Instance.StartCoroutine(RetryRoutine(delay.Value));
            return;
        }

        ShowHostFailure(isRefused);
    }

    private static IEnumerator RetryRoutine(float delay) {
        yield return new WaitForSecondsRealtime(delay);

        _retryCoroutine = null;
        CreateLobby();
    }

    private static void StopRetryCoroutine() {
        if (_retryCoroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(_retryCoroutine);
            _retryCoroutine = null;
        }
    }

    /// <summary>
    /// Tell the host that friends can't join through Steam, as soon as <see cref="TakeHostMessage"/> is called.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account.</param>
    public static void ShowHostFailure(bool isRefused) {
        if (_wantHostLobby) {
            FailureMessages.OnFailed(isRefused);
        }
    }

    /// <summary>
    /// Get the message for the host for when friends can't join through Steam, with what still works, or null if there is none.
    /// Only call this while the host can see it, because each message comes once.
    /// </summary>
    public static string TakeHostMessage() {
        if (!_wantHostLobby || !FailureMessages.IsWaiting) {
            return null;
        }

        // Steam can also have been closed since the start
        var isOnline = SteamP2P.TryInitialize(out _) && SteamP2P.IsOnline();
        var message = FailureMessages.TakeNext(isOnline);
        if (message != null) {
            Logger.Info($"Telling the host that friends can't join through Steam, Steam online: {isOnline}");
        }

        return message;
    }

    /// <summary>
    /// Leave the lobby we host, e.g. when the server stops.
    /// </summary>
    public static void CloseHostLobby() {
        _wantHostLobby = false;
        StopRetryCoroutine();

        try {
            LeaveHostLobby();
        } catch (Exception e) {
            Logger.Error($"Could not leave Steam lobby: {e}");
        }
    }

    /// <summary>
    /// Open the Steam overlay dialog for inviting friends to the lobby we host.
    /// </summary>
    /// <returns>True if the dialog was opened, false if we do not host a lobby.</returns>
    public static bool OpenInviteDialog() {
        if (_hostLobby == 0) {
            return false;
        }

        try {
            SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(_hostLobby));
            return true;
        } catch (Exception e) {
            Logger.Error($"Could not open Steam invite dialog: {e}");
            return false;
        }
    }

    private static void LeaveHostLobby() {
        if (_hostLobby == 0) {
            return;
        }

        Logger.Info($"Leaving Steam lobby {_hostLobby}");
        SteamMatchmaking.LeaveLobby(new CSteamID(_hostLobby));
        SteamFriends.ClearRichPresence();
        _hostLobby = 0;
    }

    private static void OnLobbyCreated(LobbyCreated_t result, bool ioFailure) {
        _isCreatingLobby = false;

        if (ioFailure || result.m_eResult != EResult.k_EResultOK) {
            Logger.Warn($"Could not create Steam lobby: {(ioFailure ? "IO failure" : result.m_eResult.ToString())}");

            if (_wantHostLobby) {
                OnHostLobbyFailed(!ioFailure && result.m_eResult == EResult.k_EResultAccessDenied);
            }

            return;
        }

        var lobby = new CSteamID(result.m_ulSteamIDLobby);
        if (!_wantHostLobby) {
            // Hosting stopped while the lobby was being created
            SteamMatchmaking.LeaveLobby(lobby);
            return;
        }

        _hostLobby = result.m_ulSteamIDLobby;
        FailureMessages.Withdraw();
        if (_createdType != GetLobbyType()) {
            // The host stopped and started again in the meantime, with another choice
            SteamMatchmaking.SetLobbyType(lobby, GetLobbyType());
        }

        SteamMatchmaking.SetLobbyData(lobby, HostKey, SteamP2P.LocalSteamId.ToString());
        SteamMatchmaking.SetLobbyData(lobby, PinKey, _hostPin.ToString());
        SteamMatchmaking.SetLobbyJoinable(lobby, true);

        if (_visibleToFriends) {
            // Makes "Join game" in the friends list deliver the lobby to the joining friend
            SteamFriends.SetRichPresence("connect", $"{ConnectLobbyArgument} {_hostLobby}");
        }

        SteamFriends.SetRichPresence("status", "HKMP");

        Logger.Info($"Created Steam lobby {_hostLobby}");
    }

    /// <summary>
    /// Callback for when Steam is connected again, for example after the internet was gone. The lobby is lost by then.
    /// </summary>
    private static void OnSteamConnected(SteamServersConnected_t result) {
        if (_wantHostLobby && !_isCreatingLobby) {
            Logger.Info("Steam is connected again, creating a new lobby");
            RecreateHostLobby();
        }
    }

    private static void OnLobbyJoinRequested(GameLobbyJoinRequested_t request) {
        Logger.Info($"Steam join request for lobby {request.m_steamIDLobby.m_SteamID} " +
                    $"of friend {request.m_steamIDFriend.m_SteamID}");
        JoinLobby(request.m_steamIDLobby.m_SteamID);
    }

    private static void OnRichPresenceJoinRequested(GameRichPresenceJoinRequested_t request) {
        var lobby = ParseConnectLobby(request.m_rgchConnect);
        Logger.Info($"Steam rich presence join request of friend {request.m_steamIDFriend.m_SteamID}: " +
                    $"'{request.m_rgchConnect}'");
        if (lobby != 0) {
            JoinLobby(lobby);
        }
    }

    /// <summary>
    /// Join the given lobby to find its host. Either <see cref="JoinHostRequested"/> or <see cref="JoinFailed"/> is called
    /// after that, unless it is cancelled.
    /// </summary>
    public static void JoinLobby(ulong lobby) {
        Initialize();
        if (!_initialized) {
            JoinFailed?.Invoke(ConnectTexts.SteamUnavailable);
            return;
        }

        if (lobby == _hostLobby) {
            return;
        }

        if (_wantHostLobby) {
            Logger.Info("Ignoring Steam join request, because we are hosting");
            JoinFailed?.Invoke(ConnectTexts.LeaveFirst);
            return;
        }

        if (!CurrentJoin.TryStart(lobby, out var number)) {
            // The player asked for the same one twice
            return;
        }

        try {
            SteamMatchmaking.JoinLobby(new CSteamID(lobby));
            MonoBehaviourUtil.Instance.StartCoroutine(JoinTimeoutRoutine(number));
        } catch (Exception e) {
            Logger.Error($"Could not join Steam lobby: {e}");
            CurrentJoin.Cancel();
            JoinFailed?.Invoke(ConnectTexts.GetLobbyFailed(null, SteamP2P.IsOnline()));
        }
    }

    /// <summary>
    /// Stop joining the lobby of a friend, because the player does something else now.
    /// </summary>
    public static void CancelJoin() => CurrentJoin.Cancel();

    private static IEnumerator JoinTimeoutRoutine(int number) {
        for (var time = 0f; time < JoinTimeout; time += Mathf.Min(Time.unscaledDeltaTime, MaxFrameTime)) {
            yield return null;
        }

        if (CurrentJoin.TryTimeOut(number)) {
            Logger.Warn("Steam did not answer the request to enter a lobby");
            JoinFailed?.Invoke(ConnectTexts.GetLobbyFailed(null, SteamP2P.IsOnline()));
        }
    }

    private static void OnLobbyEnter(LobbyEnter_t result) {
        if (result.m_ulSteamIDLobby == _hostLobby) {
            // Entering our own lobby after creating it
            return;
        }

        var lobby = new CSteamID(result.m_ulSteamIDLobby);
        // 1 = k_EChatRoomEnterResponseSuccess
        var isEntered = result.m_EChatRoomEnterResponse == 1;

        var answer = CurrentJoin.OnAnswer(result.m_ulSteamIDLobby);
        if (answer != LobbyJoin.Answer.Use) {
            Logger.Info($"Not using Steam lobby {lobby.m_SteamID}, response: {result.m_EChatRoomEnterResponse}");
            if (isEntered && answer == LobbyJoin.Answer.Leave) {
                SteamMatchmaking.LeaveLobby(lobby);
            }

            return;
        }

        if (!isEntered) {
            Logger.Warn($"Could not enter Steam lobby {lobby.m_SteamID}, response: {result.m_EChatRoomEnterResponse}");
            JoinFailed?.Invoke(ConnectTexts.GetLobbyFailed(result.m_EChatRoomEnterResponse, SteamP2P.IsOnline()));
            return;
        }

        if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(lobby, HostKey), out var hostId) || hostId == 0) {
            hostId = SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
        }

        uint.TryParse(SteamMatchmaking.GetLobbyData(lobby, PinKey), out var pin);

        // The lobby is only used to find the host, the connection itself goes over Steam P2P
        SteamMatchmaking.LeaveLobby(lobby);

        Logger.Info($"Entered Steam lobby {lobby.m_SteamID}, host: {hostId}");
        JoinHostRequested?.Invoke(hostId, pin);
    }

    /// <summary>
    /// Get the lobby ID from a string containing "+connect_lobby &lt;id&gt;", or 0 if there is none.
    /// </summary>
    private static ulong ParseConnectLobby(string text) {
        if (string.IsNullOrEmpty(text)) {
            return 0;
        }

        var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length - 1; i++) {
            if (parts[i] == ConnectLobbyArgument && ulong.TryParse(parts[i + 1], out var lobby)) {
                return lobby;
            }
        }

        return 0;
    }
}
