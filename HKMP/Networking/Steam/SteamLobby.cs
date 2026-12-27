// Part of the HKMP Steam P2P fork (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    /// The time in seconds to wait for Steam to create our host lobby.
    /// </summary>
    private const float CreateTimeout = 15f;

    /// <summary>
    /// The most time in seconds that one frame counts for that. While the game loads, it can stand still for longer, and the
    /// answer of Steam only arrives after that.
    /// </summary>
    private const float MaxFrameTime = 0.25f;

    private static bool _initialized;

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
    /// Whether Steam is creating a lobby for us.
    /// </summary>
    private static bool _isCreatingLobby;

    /// <summary>
    /// The number of times that we started to create a host lobby.
    /// </summary>
    private static int _createNumber;

    /// <summary>
    /// The first of those that belongs to the game we host now. A lobby from before that is never used.
    /// </summary>
    private static int _firstCreateNumber;

    /// <summary>
    /// The routine that times out creating the host lobby, or null.
    /// </summary>
    private static Coroutine _createTimeoutCoroutine;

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
        if (_initialized || SteamP2P.IsMissing) {
            return;
        }

        try {
            if (!SteamP2P.TryInitialize(out var error)) {
                Logger.Info($"Steam lobbies unavailable: {error}");
                return;
            }

            SteamworksBridge.RegisterCallbacks(OnLobbyJoinRequested, OnRichPresenceJoinRequested, OnSteamConnected);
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
        StopCreateTimeout();
        HostRetry.Reset();
        FailureMessages.Withdraw();
        _firstCreateNumber = _createNumber + 1;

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
            var createdVisibleToFriends = _visibleToFriends;
            var number = ++_createNumber;
            if (!SteamworksBridge.StartCreateLobby(
                    createdVisibleToFriends,
                    MaxLobbyMembers,
                    (ioFailure, resultText, isOk, isAccessDenied, lobbyId) =>
                        OnLobbyCreated(ioFailure, resultText, isOk, isAccessDenied, lobbyId, number, createdVisibleToFriends)
                )) {
                // There will be no answer to this one
                Logger.Warn("Could not create Steam lobby: Steam did not take the request");
                OnHostLobbyFailed(false);
                return;
            }

            _isCreatingLobby = true;
            _createTimeoutCoroutine = MonoBehaviourUtil.Instance.StartCoroutine(CreateTimeoutRoutine(number));
            Logger.Info($"Creating Steam lobby, visible to friends: {_visibleToFriends}");
        } catch (Exception e) {
            StopCreateTimeout();
            Logger.Error($"Could not create Steam lobby: {e}");
            OnHostLobbyFailed(false);
        }
    }

    private static IEnumerator CreateTimeoutRoutine(int number) {
        for (var time = 0f; time < CreateTimeout; time += Mathf.Min(Time.unscaledDeltaTime, MaxFrameTime)) {
            yield return null;
        }

        if (!_isCreatingLobby || number != _createNumber) {
            yield break;
        }

        _createTimeoutCoroutine = null;
        _isCreatingLobby = false;
        Logger.Warn("Steam did not answer the request to create a lobby");

        if (_wantHostLobby) {
            OnHostLobbyFailed(false);
        }
    }

    private static void StopCreateTimeout() {
        _isCreatingLobby = false;

        if (_createTimeoutCoroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(_createTimeoutCoroutine);
            _createTimeoutCoroutine = null;
        }
    }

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
        StopCreateTimeout();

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
            SteamworksBridge.OpenInviteDialog(_hostLobby);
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
        var lobby = _hostLobby;
        _hostLobby = 0;
        SteamworksBridge.LeaveLobby(lobby, true);
    }

    private static void OnLobbyCreated(
        bool ioFailure,
        string resultText,
        bool isOk,
        bool isAccessDenied,
        ulong lobbyId,
        int number,
        bool createdVisibleToFriends
    ) {
        var isCurrent = _isCreatingLobby && number == _createNumber;
        if (isCurrent) {
            StopCreateTimeout();
        }

        if (ioFailure || !isOk) {
            Logger.Warn($"Could not create Steam lobby: {(ioFailure ? "IO failure" : resultText)}");

            if (isCurrent && _wantHostLobby) {
                OnHostLobbyFailed(!ioFailure && isAccessDenied);
            }

            return;
        }

        // Steam can answer after we gave up on the request. That lobby is still good if we have none yet
        var isLateButGood = !isCurrent && _hostLobby == 0 && lobbyId != 0 && number >= _firstCreateNumber;

        if (!_wantHostLobby || !isCurrent && !isLateButGood) {
            // Hosting stopped, or we have another lobby by now
            if (lobbyId != 0 && lobbyId != _hostLobby) {
                Logger.Info($"Leaving unused Steam lobby {lobbyId}");
                SteamworksBridge.LeaveLobby(lobbyId, false);
            }

            return;
        }

        if (isLateButGood) {
            Logger.Info("Steam answered late, using that lobby");
            StopRetryCoroutine();
            StopCreateTimeout();
        }

        _hostLobby = lobbyId;
        FailureMessages.Withdraw();
        SteamworksBridge.ConfigureHostLobby(
            lobbyId,
            createdVisibleToFriends != _visibleToFriends,
            _visibleToFriends,
            HostKey,
            SteamP2P.LocalSteamId.ToString(),
            PinKey,
            _hostPin.ToString(),
            ConnectLobbyArgument
        );

        Logger.Info($"Created Steam lobby {_hostLobby}");
    }

    /// <summary>
    /// Callback for when Steam is connected again, for example after the internet was gone. The lobby is lost by then.
    /// </summary>
    private static void OnSteamConnected() {
        if (_wantHostLobby) {
            Logger.Info("Steam is connected again, creating a new lobby");
            RecreateHostLobby();
        }
    }

    private static void OnLobbyJoinRequested(ulong lobbyId, ulong friendId) {
        Logger.Info($"Steam join request for lobby {lobbyId} of friend {friendId}");
        JoinLobby(lobbyId);
    }

    private static void OnRichPresenceJoinRequested(ulong friendId, string connectText) {
        var lobby = ParseConnectLobby(connectText);
        Logger.Info($"Steam rich presence join request of friend {friendId}: '{connectText}'");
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
            if (!SteamworksBridge.StartJoinLobby(
                    lobby,
                    (ioFailure, enterResponse, lobbyId) => OnLobbyEnter(ioFailure, enterResponse, lobbyId, number)
                )) {
                Logger.Warn("Could not join Steam lobby: Steam did not take the request");
                CurrentJoin.Cancel();
                JoinFailed?.Invoke(ConnectTexts.GetLobbyFailed(null, SteamP2P.IsOnline()));
                return;
            }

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

    private static void OnLobbyEnter(bool ioFailure, uint enterResponse, ulong lobbyId, int number) {
        // 1 = k_EChatRoomEnterResponseSuccess
        var isEntered = !ioFailure && enterResponse == 1;

        var answer = CurrentJoin.OnAnswer(number, lobbyId, isEntered);
        if (answer != LobbyJoin.Answer.Use) {
            Logger.Info($"Not using Steam lobby {lobbyId}, " +
                        $"response: {(ioFailure ? "IO failure" : enterResponse.ToString())}");
            if (isEntered && answer == LobbyJoin.Answer.Leave &&
                lobbyId != 0 && lobbyId != _hostLobby) {
                SteamworksBridge.LeaveLobby(lobbyId, false);
            }

            return;
        }

        if (!isEntered) {
            Logger.Warn($"Could not enter Steam lobby {lobbyId}, " +
                        $"response: {(ioFailure ? "IO failure" : enterResponse.ToString())}");
            JoinFailed?.Invoke(ConnectTexts.GetLobbyFailed(
                ioFailure ? (uint?) null : enterResponse, SteamP2P.IsOnline()
            ));
            return;
        }

        if (lobbyId == _hostLobby) {
            // Entering our own lobby
            return;
        }

        var (hostId, pin) = SteamworksBridge.ReadHostAndLeave(lobbyId, HostKey, PinKey);

        Logger.Info($"Entered Steam lobby {lobbyId}, host: {hostId}");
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

    /// <summary>
    /// Holds all references to Steamworks types so <see cref="SteamLobby"/> can be loaded even when the
    /// Steamworks assembly is missing (such as Microsoft Store, GOG, or standalone installs).
    /// </summary>
    private static class SteamworksBridge {
        // Steam callbacks must be referenced to not be garbage collected
        private static Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
        private static Callback<GameRichPresenceJoinRequested_t> _richPresenceJoinRequested;
        private static Callback<SteamServersConnected_t> _steamConnected;

        /// <summary>
        /// Pending calls to create a lobby, kept so late answers still arrive and their lobbies are left.
        /// </summary>
        private static readonly HashSet<CallResult<LobbyCreated_t>> PendingCreates = [];

        /// <summary>
        /// Pending calls to join a lobby, kept so late answers still arrive and their lobbies are left.
        /// </summary>
        private static readonly HashSet<CallResult<LobbyEnter_t>> PendingJoins = [];

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RegisterCallbacks(
            Action<ulong, ulong> onLobbyJoin,
            Action<ulong, string> onRichPresenceJoin,
            Action onSteamConnected
        ) {
            _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(request =>
                onLobbyJoin(request.m_steamIDLobby.m_SteamID, request.m_steamIDFriend.m_SteamID));
            _richPresenceJoinRequested = Callback<GameRichPresenceJoinRequested_t>.Create(request =>
                onRichPresenceJoin(request.m_steamIDFriend.m_SteamID, request.m_rgchConnect));
            _steamConnected = Callback<SteamServersConnected_t>.Create(_ => onSteamConnected());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool StartCreateLobby(
            bool visibleToFriends,
            int maxMembers,
            Action<bool, string, bool, bool, ulong> onCreated
        ) {
            var call = SteamMatchmaking.CreateLobby(GetLobbyType(visibleToFriends), maxMembers);
            if (call == SteamAPICall_t.Invalid) {
                return false;
            }

            CallResult<LobbyCreated_t> callResult = null;
            callResult = CallResult<LobbyCreated_t>.Create((result, ioFailure) => {
                PendingCreates.Remove(callResult);
                onCreated(
                    ioFailure,
                    result.m_eResult.ToString(),
                    result.m_eResult == EResult.k_EResultOK,
                    result.m_eResult == EResult.k_EResultAccessDenied,
                    result.m_ulSteamIDLobby
                );
            });
            PendingCreates.Add(callResult);
            callResult.Set(call);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ConfigureHostLobby(
            ulong lobbyId,
            bool updateType,
            bool visibleToFriends,
            string hostKey,
            string hostId,
            string pinKey,
            string pin,
            string connectArg
        ) {
            var lobby = new CSteamID(lobbyId);
            if (updateType) {
                // The host stopped and started again in the meantime, with another choice
                SteamMatchmaking.SetLobbyType(lobby, GetLobbyType(visibleToFriends));
            }

            SteamMatchmaking.SetLobbyData(lobby, hostKey, hostId);
            SteamMatchmaking.SetLobbyData(lobby, pinKey, pin);
            SteamMatchmaking.SetLobbyJoinable(lobby, true);

            if (visibleToFriends) {
                // Makes "Join game" in the friends list deliver the lobby to the joining friend
                SteamFriends.SetRichPresence("connect", $"{connectArg} {lobbyId}");
            }

            SteamFriends.SetRichPresence("status", "HKMP");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OpenInviteDialog(ulong lobbyId) {
            SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(lobbyId));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LeaveLobby(ulong lobbyId, bool clearRichPresence) {
            SteamMatchmaking.LeaveLobby(new CSteamID(lobbyId));
            if (clearRichPresence) {
                SteamFriends.ClearRichPresence();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool StartJoinLobby(ulong lobbyId, Action<bool, uint, ulong> onEnter) {
            var call = SteamMatchmaking.JoinLobby(new CSteamID(lobbyId));
            if (call == SteamAPICall_t.Invalid) {
                return false;
            }

            CallResult<LobbyEnter_t> callResult = null;
            callResult = CallResult<LobbyEnter_t>.Create((result, ioFailure) => {
                PendingJoins.Remove(callResult);
                onEnter(ioFailure, result.m_EChatRoomEnterResponse, result.m_ulSteamIDLobby);
            });
            PendingJoins.Add(callResult);
            callResult.Set(call);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static (ulong HostId, uint Pin) ReadHostAndLeave(ulong lobbyId, string hostKey, string pinKey) {
            var lobby = new CSteamID(lobbyId);
            if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(lobby, hostKey), out var hostId) || hostId == 0) {
                hostId = SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
            }

            uint.TryParse(SteamMatchmaking.GetLobbyData(lobby, pinKey), out var pin);

            // The lobby is only used to find the host, the connection itself goes over Steam P2P
            SteamMatchmaking.LeaveLobby(lobby);
            return (hostId, pin);
        }

        private static ELobbyType GetLobbyType(bool visibleToFriends) =>
            visibleToFriends ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypePrivate;
    }
}
