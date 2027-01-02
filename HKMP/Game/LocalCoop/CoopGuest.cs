// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using GlobalEnums;
using Hkmp.Game.Client;
using Hkmp.Networking.Client;
using Hkmp.Ui;
using Hkmp.Util;
using InControl;
using Modding;
using Newtonsoft.Json;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Local co-op in the hidden copy of the game: joins the copy that is shown, moves the hero with the controller that it gets
/// from there, and stays in the same room as player 1.
/// </summary>
internal class CoopGuest {
    /// <summary>
    /// Whether player 2 has copied player 1's base masks, vessels and nail upgrades after joining.
    /// </summary>
    public static bool HasTakenStrength { get; private set; }

    /// <summary>
    /// How long after that the things that were found before player 2 joined can still come, in seconds.
    /// </summary>
    private const float CatchUpTime = 5f;

    /// <summary>
    /// How strong player 1 was when player 2 joined, by the names in PlayerData, and when that was.
    /// </summary>
    private static readonly Dictionary<string, int> TakenStrength = new();
    private static float _strengthTime;

    /// <summary>
    /// The entrance that stands for a position instead of a door.
    /// </summary>
    public const string DreamGate = "dreamGate";

    /// <summary>
    /// How long to wait for player 1 to leave a dream as well, in seconds.
    /// </summary>
    private const float DreamExitTime = 4f;

    /// <summary>
    /// How long dying in a dream can take, in seconds.
    /// </summary>
    private const float MaxDreamDeathTime = 10f;

    /// <summary>
    /// How often to try to join, and the time between two tries in seconds.
    /// </summary>
    private const int MaxJoins = 5;
    private const float JoinInterval = 2f;

    /// <summary>
    /// After how many seconds without a message all buttons count as released.
    /// </summary>
    private const float ReleaseTime = 0.5f;

    /// <summary>
    /// How long to wait after player 1 has entered a room, so that they are always the first one in it.
    /// </summary>
    private const float FollowDelay = 0.1f;

    /// <summary>
    /// How long getting into a room can take when it is loaded already, in seconds.
    /// </summary>
    private const float MaxEnterTime = 10f;

    /// <summary>
    /// After how long a room change that never ended is forgotten, in seconds.
    /// </summary>
    private const float MaxRoomChangeTime = 30f;

    /// <summary>
    /// How long player 2 waits in a door at most, in seconds.
    /// </summary>
    private const float MaxDoorTime = 8f;

    /// <summary>
    /// How long to try to come to player 1 in split screen, in seconds.
    /// </summary>
    private const float MaxCallTime = 3f;

    /// <summary>
    /// Whoever is below this fell out of the room.
    /// </summary>
    private const float FallOutHeight = -4f;

    private readonly UiManager _uiManager;
    private readonly NetClient _netClient;
    private readonly ClientManager _clientManager;
    private readonly CoopLink<GuestMessage, HostMessage> _link;
    private readonly GuestMessage _message = new();
    private readonly LinkedPad _pad = new();

    /// <summary>
    /// What draws the picture of player 2 in split screen, or null.
    /// </summary>
    private readonly SplitView _view;

    private HostMessage _host = new();

    /// <summary>
    /// What the buttons do, in the form in which the game saves it, or nothing if player 2 never changed that.
    /// </summary>
    private string _buttons = "";

    /// <summary>
    /// The last skin that the copy that is shown asked for, or null.
    /// </summary>
    private string _skin;

    private float _lastMessageTime;
    private int _numJoins;
    private float _nextJoinTime;
    private bool _wasPlaying;
    private bool _isPaused;
    private bool _isDead;
    private int _callNumber;
    private float? _callTime;
    private float _togetherSince = -1f;

    /// <summary>
    /// The door that player 2 stands in until player 1 is on the other side: how to go on, and the number of the door.
    /// </summary>
    private Action _waitingDoor;

    /// <summary>
    /// When player 2 died in a dream, or null.
    /// </summary>
    private float? _dreamDeathTime;

    /// <summary>
    /// When the game wanted to leave the dream, or null.
    /// </summary>
    private float? _dreamExitTime;

    private float _doorTime;

    /// <summary>
    /// Where the hero appears in the next room without a door, or null. The game reads this from where the dream gate of the
    /// player is, which must stay the same in the world.
    /// </summary>
    private Vector2? _gatePosition;

    /// <summary>
    /// When we started to go to another room, until the hero is in it.
    /// </summary>
    private float? _roomChangeTime;

    /// <summary>
    /// Whether we are the ones who change the room right now.
    /// </summary>
    private bool _isFollowing;

    public CoopGuest(UiManager uiManager, NetClient netClient, ClientManager clientManager) {
        _uiManager = uiManager;
        _netClient = netClient;
        _clientManager = clientManager;
        _link = new CoopLink<GuestMessage, HostMessage>(SecondCopy.Token, SecondCopy.LinkPort);
        if (SecondCopy.IsSplit) {
            _view = new SplitView(SecondCopy.Token);
            _view.Register();
        }
    }

    public void Initialize() {
        HasTakenStrength = false;
        TakenStrength.Clear();
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;

        // Only the controller that player 1's copy passes on counts here
        On.InControl.InputManager.AttachDevice += (orig, device) => {
            if (device == _pad) {
                orig(device);
            }
        };

        // This copy has no settings of its own for the controller
        On.GameSettings.LoadGamepadSettings += (orig, self, type) => {
            if (_buttons == "") {
                return orig(self, type);
            }

            self.controllerMapping = JsonConvert.DeserializeObject<ControllerMapping>(_buttons);
            return true;
        };

        On.GameManager.BeginSceneTransition += OnBeginSceneTransition;
        On.GameManager.FinishedEnteringScene += (orig, self) => {
            orig(self);
            _roomChangeTime = null;
            _gatePosition = null;
        };
        On.GameManager.ReadyForRespawn += OnReadyForRespawn;
        ModHooks.BeforePlayerDeadHook += () => _isDead = true;
        On.HeroController.Die += (orig, self) => {
            // The game does not call this dead: it only leaves the dream after a while
            if (!SecondCopy.IsSplit && global::GameManager.instance.GetCurrentMapZone() is "DREAM_WORLD" or "GODS_GLORY") {
                _dreamDeathTime ??= Time.unscaledTime;
            }

            return orig(self);
        };
        ModHooks.GetPlayerFloatHook += (name, value) => _gatePosition == null ? value : name switch {
            "dreamGateX" => _gatePosition.Value.x,
            "dreamGateY" => _gatePosition.Value.y,
            _ => value
        };

        if (!SecondCopy.IsSplit) {
            // Nobody would see the texts and menus of these
            On.HeroController.CanTalk += (_, _) => false;
            On.HeroController.CanOpenInventory += (_, _) => false;
            On.HeroController.CanQuickMap += (_, _) => false;
        }

        _netClient.ConnectFailedEvent += result => {
            Logger.Warn($"Player 2 could not join: {result.Reason}");
            _message.Stage = GuestStage.Ready;
            _nextJoinTime = Time.unscaledTime + JoinInterval;
            if (_numJoins >= MaxJoins) {
                _message.Error = $"Player 2 can't join ({result.Reason}). Restart the game and try again.";
            }
        };
    }

    private void OnUpdate() {
        try {
            SecondCopy.KeepQuiet();
            AttachPad();

            while (_link.TryReceive(out var host)) {
                _host = host;
                _lastMessageTime = Time.unscaledTime;
                _pad.Set(host.Controls);
            }

            if (Time.unscaledTime - _lastMessageTime > ReleaseTime) {
                _pad.Release();
            }

            UpdateButtons();
            UpdateSkin();
            UpdateStage();
            if (_message.Stage == GuestStage.Playing) {
                UpdatePause();
                if (SecondCopy.IsSplit) {
                    UpdateCall();
                } else {
                    UpdateRoom();
                }
            }

            // In the same room, player 1's copy plays all sounds already
            var isHeard = SecondCopy.IsSplit && _message.Stage == GuestStage.Playing && !_host.IsPaused &&
                          _message.Scene != _host.Scene;
            SecondCopy.Volume = isHeard ? _host.Volume : 0f;
            _view?.Set(_message.Stage == GuestStage.Playing && !_host.IsPaused, _host.ViewWidth, _host.ViewHeight);

            UpdateMessage();
            _link.Send(_message);
        } catch (Exception e) {
            Logger.Error($"Error in local co-op:\n{e}");
        }
    }

    private void AttachPad() {
        if (!InputManager.IsSetup || _pad.IsAttached) {
            return;
        }

        // This copy is never the window in front
        InputManager.SuspendInBackground = false;

        for (var i = InputManager.Devices.Count - 1; i >= 0; i--) {
            InputManager.DetachDevice(InputManager.Devices[i]);
        }

        InputManager.AttachDevice(_pad);
    }

    /// <summary>
    /// Let the buttons do what player 2 chose in the menu of the copy that is shown.
    /// </summary>
    private void UpdateButtons() {
        var input = InputHandler.Instance;
        if (_host.Buttons == _buttons || !input || !_pad.IsAttached || input.gamepadState == GamepadState.DETACHED) {
            return;
        }

        _buttons = _host.Buttons;
        Logger.Info($"Buttons of player 2: {(_buttons == "" ? "normal" : _buttons)}");
        input.SetActiveGamepadType(_pad);
    }

    /// <summary>
    /// Wear the skin that was chosen for player 2 in the copy that is shown.
    /// </summary>
    private void UpdateSkin() {
        if (_message.Stage != GuestStage.Playing || _host.Skin == _skin) {
            return;
        }

        _skin = _host.Skin;
        if (!_clientManager.ChooseSkin(_skin)) {
            // The folder of this copy is made when local co-op starts
            Logger.Info($"Player 2 does not have the skin '{_skin}'");
            _message.Error = $"'{_skin}' is new. {SecondCopy.Username} can wear it after you start local co-op again.";
        }
    }

    private void UpdateStage() {
        var ui = UIManager.instance;

        switch (_message.Stage) {
            case GuestStage.Starting:
                if (SceneUtil.GetCurrentSceneName() == "Menu_Title" && ui && ui.uiState == UIState.MAIN_MENU_HOME) {
                    _message.Stage = GuestStage.Ready;
                }

                break;
            case GuestStage.Ready:
                // Player 1 has to be in the world, because we go to where they are
                if (_host.GamePort != 0 && _host.IsInScene && _numJoins < MaxJoins && Time.unscaledTime >= _nextJoinTime) {
                    _numJoins++;
                    _message.Stage = GuestStage.Joining;
                    _clientManager.HostWorldManager.FixedLocation = GetHostLocation();
                    _uiManager.JoinLocalGame(_host.GamePort, SecondCopy.Username);
                }

                break;
            case GuestStage.Joining:
                if (IsInRoom()) {
                    _message.Stage = GuestStage.Playing;
                    _wasPlaying = true;
                    TakeStrength();
                }

                break;
            case GuestStage.Playing:
                break;
        }

        if (_wasPlaying && !_netClient.IsConnected) {
            // The copy of player 1 starts a new one if it still needs player 2
            HiddenProcess.EndNow();
        }
    }

    /// <summary>
    /// Get as many masks, soul vessels and nail upgrades as player 1. Both get what is found from then on.
    /// </summary>
    private void TakeStrength() {
        var data = PlayerData.instance;
        for (var i = 0; i < _host.Strength.Length; i++) {
            // Not with its methods, or it would count as something that player 2 found
            ReflectionHelper.SetField(data, HostMessage.StrengthNames[i], (int) _host.Strength[i]);
            TakenStrength[HostMessage.StrengthNames[i]] = _host.Strength[i];
        }

        data.maxHealth = data.maxHealthBase;

        var hero = HeroController.instance;
        hero.CharmUpdate();
        hero.MaxHealth();
        HasTakenStrength = true;
        _strengthTime = Time.time;

        // The display only shows other masks and vessels when it is told
        PlayMakerFSM.BroadcastEvent("MAX HP UP");
        PlayMakerFSM.BroadcastEvent("NEW SOUL ORB");
    }

    /// <summary>
    /// Whether player 2 already has something that is counted, because it was found before they joined and they have been as
    /// strong as player 1 since then. Getting it again would give them more masks and vessels than there are.
    /// </summary>
    /// <param name="name">The name in PlayerData of what is counted.</param>
    /// <param name="amount">How many they would get.</param>
    /// <param name="time">When they were told that they get it.</param>
    public static bool IsInStrength(string name, int amount, float time) {
        if (!SecondCopy.IsOn || Array.IndexOf(HostMessage.StrengthNames, name) < 0) {
            return false;
        }

        // What comes before they are as strong as player 1 is part of that
        if (!HasTakenStrength) {
            return true;
        }

        if (time > _strengthTime + CatchUpTime) {
            return false;
        }

        var data = PlayerData.instance;
        return name switch {
            nameof(PlayerData.heartPieces) =>
                data.maxHealthBase * 4 + data.heartPieces + amount >
                TakenStrength[nameof(PlayerData.maxHealthBase)] * 4 + TakenStrength[name],
            nameof(PlayerData.vesselFragments) =>
                data.MPReserveMax / 33 * 3 + data.vesselFragments + amount >
                TakenStrength[nameof(PlayerData.MPReserveMax)] / 33 * 3 + TakenStrength[name],
            _ => data.GetIntInternal(name) + amount > TakenStrength[name]
        };
    }

    private void UpdatePause() {
        if (_isPaused == _host.IsPaused) {
            return;
        }

        _isPaused = _host.IsPaused;
        TimeController.GenericTimeScale = _isPaused ? 0f : 1f;
    }

    private void UpdateMessage() {
        var isInRoom = IsInRoom();
        if (isInRoom && _isDead && !HeroController.instance.cState.dead) {
            _isDead = false;
        }

        _message.IsInScene = isInRoom;
        _message.IsDead = _isDead || _dreamDeathTime != null;

        var gm = global::GameManager.UnsafeInstance;
        _message.Scene = gm ? gm.sceneName : "";

        if (isInRoom) {
            var position = HeroController.instance.transform.position;
            _message.X = position.x;
            _message.Y = position.y;
        }

        var data = PlayerData.instance;
        if (data != null) {
            _message.Soul = (short) data.GetInt("MPCharge");
            _message.ReserveSoul = (short) data.GetInt("MPReserve");
        }
    }

    /// <summary>
    /// Whether the hero is completely in a room, also while the game is paused.
    /// </summary>
    private bool IsInRoom() {
        if (_roomChangeTime != null && Time.unscaledTime - _roomChangeTime < MaxRoomChangeTime) {
            return false;
        }

        var gm = global::GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        return gm && hero && gm.gameState == GameState.PLAYING && !hero.cState.transitioning &&
               !SceneUtil.IsNonGameplayScene(gm.sceneName);
    }

    private Server.Save.PlayerLocation GetHostLocation() => new() { Scene = _host.Scene, X = _host.X, Y = _host.Y };

    #region Rooms

    /// <summary>
    /// Whether this leaves a dream or a fight in Godhome: after dying, falling, or beating the boss.
    /// </summary>
    private static bool IsDreamExit(global::GameManager.SceneLoadInfo info) =>
        info.EntryGateName?.StartsWith("door_dreamReturn") == true || BossSceneController.Instance;

    /// <summary>
    /// Leave a dream together with player 1, or come back to them if they are still in it.
    /// </summary>
    /// <returns>Whether there is nothing else to do right now.</returns>
    private bool UpdateDreamExit(string scene) {
        if (_dreamExitTime == null && Time.unscaledTime - _dreamDeathTime > MaxDreamDeathTime) {
            _dreamExitTime = Time.unscaledTime;
        }

        if (_dreamExitTime == null) {
            return false;
        }

        var isTogether = scene == _host.Scene;
        if (isTogether && _dreamDeathTime == null && Time.unscaledTime - _dreamExitTime < DreamExitTime) {
            // Player 1 may be about to leave as well
            return true;
        }

        ResetHero(_dreamDeathTime != null);
        _dreamExitTime = null;
        _dreamDeathTime = null;
        GoToRoom(isTogether ? "" : _host.Gate);
        return true;
    }

    /// <summary>
    /// Undo what the game does to the hero when they die in a dream or leave it.
    /// </summary>
    private static void ResetHero(bool wasDead) {
        var hero = HeroController.instance;
        var data = PlayerData.instance;

        var animation = ReflectionHelper.GetField<HeroController, GameObject>(hero, "heroDeathPrefab");
        if (animation) {
            animation.SetActive(false);
        }

        hero.GetComponent<MeshRenderer>().enabled = true;
        hero.GetComponent<Rigidbody2D>().isKinematic = false;
        hero.AffectedByGravity(true);
        ReflectionHelper.CallMethod(hero, "ResetMotion");
        data.SetBool("disablePause", false);
        data.SetBool("isInvincible", false);
        if (wasDead) {
            hero.MaxHealth();
        }

        hero.StartAnimationControl();
        hero.RegainControl();
        hero.AcceptInput();
    }

    /// <summary>
    /// Go to the room of player 1, or to where they are in this room.
    /// </summary>
    private void UpdateRoom() {
        var gm = global::GameManager.instance;

        if (!_host.IsInScene || _isPaused) {
            _togetherSince = -1f;
            return;
        }

        if (_togetherSince < 0f) {
            _togetherSince = Time.unscaledTime;
        }

        if (Time.unscaledTime - _togetherSince < FollowDelay) {
            return;
        }

        var roomChangeTime = Time.unscaledTime - _roomChangeTime;
        if (roomChangeTime > MaxRoomChangeTime ||
            roomChangeTime > MaxEnterTime && gm.sceneName == _host.Scene && gm.gameState == GameState.ENTERING_LEVEL) {
            // The game waits forever if the room does not have the door that it looks for
            Logger.Warn($"Could not get into {gm.sceneName}, trying again");
            GoToRoom("");
            return;
        }

        if (UpdateDreamExit(gm.sceneName)) {
            return;
        }

        if (_waitingDoor != null) {
            if (_message.DoorScene == _host.Scene) {
                var door = _waitingDoor;
                _waitingDoor = null;
                door();
                return;
            }

            if (_host.RefusedDoor != _message.DoorNumber && gm.sceneName == _host.Scene &&
                Time.unscaledTime - _doorTime < MaxDoorTime) {
                return;
            }

            // Player 1 stays, or went somewhere else
            _waitingDoor = null;
            _message.DoorScene = "";
            LeaveDoor();
            if (gm.sceneName == _host.Scene) {
                MoveTo(_host.X, _host.Y);
                return;
            }
        }

        if (!IsInRoom() || _isDead || _dreamDeathTime != null) {
            _callNumber = _host.CallNumber;
            return;
        }

        if (gm.sceneName != _host.Scene) {
            GoToRoom(_host.Gate);
        } else if (_clientManager.IsSceneHost) {
            // Player 1 died and came back to this room. Enter it again too, so that their copy moves the enemies again, which is
            // the one that is seen
            GoToRoom("");
        } else if (_callNumber != _host.CallNumber || HeroController.instance.transform.position.y < FallOutHeight) {
            MoveTo(_host.X, _host.Y);
        }

        _callNumber = _host.CallNumber;
    }

    /// <summary>
    /// In split screen player 2 goes where they want, and only comes to player 1 if they ask for it.
    /// </summary>
    private void UpdateCall() {
        if (_callNumber == _host.CallNumber) {
            _callTime = null;
            return;
        }

        // It may not be possible right away, such as in the middle of a hit
        _callTime ??= Time.unscaledTime;
        if (Time.unscaledTime - _callTime > MaxCallTime) {
            _callNumber = _host.CallNumber;
            return;
        }

        var hero = HeroController.SilentInstance;
        if (!_host.IsInScene || _isPaused || !IsInRoom() || _isDead || !hero.acceptingInput || hero.controlReqlinquished || PlayerData.instance.GetBool("atBench")) {
            return;
        }

        _callNumber = _host.CallNumber;
        if (global::GameManager.instance.sceneName == _host.Scene) {
            MoveTo(_host.X, _host.Y);
        } else {
            GoToRoom("");
        }
    }

    private void GoToRoom(string gate) {
        if (string.IsNullOrEmpty(gate) || gate.StartsWith("door_dreamReturn")) {
            // Player 1 did not come through a door, or the game chose another one for them, so appear where they are
            _gatePosition = new Vector2(_host.X, _host.Y);
            gate = DreamGate;
        }

        Logger.Info($"Following player 1 to {_host.Scene}, {gate}");

        _isFollowing = true;
        try {
            global::GameManager.instance.BeginSceneTransition(new global::GameManager.SceneLoadInfo {
                SceneName = _host.Scene,
                EntryGateName = gate,
                PreventCameraFadeOut = true,
                WaitForSceneTransitionCameraFade = false,
                Visualization = global::GameManager.SceneLoadVisualizations.Default
            });
        } finally {
            _isFollowing = false;
        }
    }

    private static void MoveTo(float x, float y) {
        var hero = HeroController.instance;
        if (hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning || hero.cState.transitioning ||
            PlayerData.instance.GetBool("atBench")) {
            return;
        }

        ReflectionHelper.CallMethod(hero, "ResetMotion");
        hero.transform.position = new Vector3(x, y + 0.05f, hero.transform.position.z);
    }

    /// <summary>
    /// Get out of a door that player 1 does not follow through, so that it works again later.
    /// </summary>
    private static void LeaveDoor() {
        foreach (var door in TransitionPoint.TransitionPoints) {
            if (door) {
                ReflectionHelper.SetField(door, "activated", false);
            }
        }

        HeroController.instance.RegainControl();
        HeroController.instance.AcceptInput();
    }

    private void OnBeginSceneTransition(
        On.GameManager.orig_BeginSceneTransition orig,
        global::GameManager self,
        global::GameManager.SceneLoadInfo info
    ) {
        if (SecondCopy.IsSplit) {
            _roomChangeTime = Time.unscaledTime;
            orig(self, info);
            return;
        }

        if (!_isFollowing && _message.Stage == GuestStage.Playing && IsDreamExit(info)) {
            Logger.Info($"Not leaving to {info.SceneName}, {info.EntryGateName} without player 1");
            _dreamExitTime ??= Time.unscaledTime;
            HeroController.SilentInstance?.RelinquishControl();
            return;
        }

        if (_isFollowing || _isDead || _message.Stage != GuestStage.Playing || self.RespawningHero ||
            info.SceneName == _host.Scene || !_host.IsInScene) {
            _waitingDoor = null;
            _roomChangeTime = Time.unscaledTime;
            orig(self, info);
            return;
        }

        // Player 1 goes first, so that their copy is the one that moves the enemies
        Logger.Info($"Waiting for player 1 before going to {info.SceneName}, {info.EntryGateName}");
        _message.DoorNumber++;
        _message.DoorScene = info.SceneName;
        _message.DoorGate = info.EntryGateName ?? "";
        _doorTime = Time.unscaledTime;
        _waitingDoor = () => {
            _roomChangeTime = Time.unscaledTime;
            orig(self, info);
        };

        var hero = HeroController.SilentInstance;
        if (hero) {
            hero.RelinquishControl();
        }
    }

    /// <summary>
    /// After dying, player 2 comes back where player 1 is instead of at a bench. If player 1 is also dying or
    /// changing rooms (such as after a Shared Health wipe), go to the bench and follow player 1 once they arrive.
    /// </summary>
    private void OnReadyForRespawn(
        On.GameManager.orig_ReadyForRespawn orig,
        global::GameManager self,
        bool isFirstLevelForPlayer
    ) {
        if (_message.Stage == GuestStage.Playing && !SecondCopy.IsSplit) {
            _clientManager.HostWorldManager.Enter(
                _host.IsInScene && !string.IsNullOrEmpty(_host.Scene) ? GetHostLocation() : null
            );
        }

        orig(self, isFirstLevelForPlayer);
    }

    #endregion
}
