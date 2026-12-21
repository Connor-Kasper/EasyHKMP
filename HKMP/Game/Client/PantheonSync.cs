// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui;
using Hkmp.Util;
using Modding;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client;

/// <summary>
/// Keeps players together in a pantheon if they share bosses. The game of every player goes through the pantheon by
/// itself, so somebody who was still loading when the boss died would be alone in front of a new one. Instead, the room
/// of a player who is behind ends without a fight, and the game then goes straight to the room of the player who is
/// furthest. A player who enters a pantheon that others are already in starts in their room.
/// </summary>
internal class PantheonSync {
    private readonly NetClient _netClient;

    /// <summary>
    /// Function to get whether players share the bosses of Godhome.
    /// </summary>
    private readonly Func<bool> _areBossesShared;

    /// <summary>
    /// Function to get the name of another player.
    /// </summary>
    private readonly Func<ushort, string> _getUsername;

    /// <summary>
    /// The last progress that was received from each of the other players.
    /// </summary>
    private readonly Dictionary<ushort, PantheonProgress> _others = new();

    /// <summary>
    /// The last progress that was sent.
    /// </summary>
    private PantheonProgress _own = new();

    /// <summary>
    /// The boss room that we last arrived in.
    /// </summary>
    private BossSceneController _room;

    /// <summary>
    /// The boss room that we last died in. In Godhome, the game does not mark the player as dead.
    /// </summary>
    private BossSceneController _deathRoom;

    /// <summary>
    /// Whether the player was already told that they are catching up.
    /// </summary>
    private bool _isCatchingUp;

    /// <summary>
    /// The other players that were already in the pantheon when we entered it, or that we are catching up with, until we
    /// are in their room.
    /// </summary>
    private readonly HashSet<ushort> _runFriends = new();

    /// <summary>
    /// Whether the players that were already in the pantheon when we entered it are known.
    /// </summary>
    private bool _isRunStarted;

    public PantheonSync(NetClient netClient, Func<bool> areBossesShared, Func<ushort, string> getUsername) {
        _netClient = netClient;
        _areBossesShared = areBossesShared;
        _getUsername = getUsername;
    }

    /// <summary>
    /// Register the hooks.
    /// </summary>
    public void RegisterHooks() {
        Clear();
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        On.BossSceneController.EndBossScene += OnEndBossScene;
        On.BossSequenceController.FinishBossScene += OnFinishBossScene;
        On.BossDoorChallengeUI.Begin += OnBeginPantheon;
        On.HeroController.Die += OnDie;
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        On.BossSceneController.EndBossScene -= OnEndBossScene;
        On.BossSequenceController.FinishBossScene -= OnFinishBossScene;
        On.BossDoorChallengeUI.Begin -= OnBeginPantheon;
        On.HeroController.Die -= OnDie;
        Clear();
    }

    /// <summary>
    /// Forget where everyone is.
    /// </summary>
    private void Clear() {
        _others.Clear();
        _own = new PantheonProgress();
        _room = null;
        _deathRoom = null;
        _isCatchingUp = false;
        _runFriends.Clear();
        _isRunStarted = false;
    }

    /// <summary>
    /// Callback method for when the progress of another player is received.
    /// </summary>
    public void OnProgress(PantheonProgress progress) {
        if (_others.TryGetValue(progress.Id, out var known) && known.Number > progress.Number) {
            return;
        }

        Logger.Info($"Player {progress.Id} is in pantheon '{progress.Name}' at {progress.Index} after {progress.Timer:F1}s");
        progress.ReceivedAt = PantheonProgress.Now;
        _others[progress.Id] = progress;
    }

    /// <summary>
    /// Callback method for when another player disconnects.
    /// </summary>
    public void OnPlayerDisconnect(ushort id) => _others.Remove(id);

    /// <summary>
    /// Callback method for when our player dies.
    /// </summary>
    private IEnumerator OnDie(On.HeroController.orig_Die orig, HeroController self) {
        _deathRoom = BossSceneController.Instance;

        return orig(self);
    }

    /// <summary>
    /// Whether our player died in a boss room, so the game takes them out of the pantheon.
    /// </summary>
    private bool HasDiedIn(BossSceneController room) => room && room == _deathRoom;

    /// <summary>
    /// Callback method for when the fight in a boss room is over. Another player can win it while we are still arriving, and
    /// then the game would never leave the room. In that case, it ends when we are there. If we are dead, another player can
    /// win it too, but then the game already brings us somewhere else.
    /// </summary>
    private void OnEndBossScene(On.BossSceneController.orig_EndBossScene orig, BossSceneController self) {
        if (HasDiedIn(self)) {
            Logger.Info("The fight is over, but we died in it");
            return;
        }

        if (HasArrived(self)) {
            orig(self);
            return;
        }

        Logger.Info("The fight is over before we arrived, waiting with leaving the room");
        self.StartCoroutine(Wait());
        return;

        IEnumerator Wait() {
            while (!HasArrived(self)) {
                yield return null;
            }

            if (!HasDiedIn(self)) {
                orig(self);
            }
        }
    }

    /// <summary>
    /// Whether the player finished entering a boss room.
    /// </summary>
    private static bool HasArrived(BossSceneController room) {
        var hero = HeroController.SilentInstance;

        return room.HasTransitionedIn && hero && !hero.cState.transitioning;
    }

    /// <summary>
    /// Callback method for every frame.
    /// </summary>
    private void OnUpdate() {
        if (!_areBossesShared.Invoke()) {
            return;
        }

        SendOwnProgress();

        if (_own.IsInPantheon) {
            CatchUp();
            CarryOverRunTime();
        } else {
            _isCatchingUp = false;
            _runFriends.Clear();
            _isRunStarted = false;
        }
    }

    /// <summary>
    /// Tell the other players where we are in a pantheon, if that changed.
    /// </summary>
    private void SendOwnProgress() {
        var (name, index) = GetOwnProgress();
        if (name == _own.Name && index == _own.Index) {
            return;
        }

        Logger.Info($"We are in pantheon '{name}' at {index}");

        _own = new PantheonProgress {
            Number = _own.Number + 1,
            Name = name,
            Index = (byte) index,
            Timer = name.Length > 0 && BossSequenceController.IsInSequence ? BossSequenceController.Timer : 0f
        };
        _netClient.UpdateManager.AddPantheonProgress(_own);
    }

    /// <summary>
    /// Get where we are in a pantheon. While a room loads, that is still the previous one.
    /// </summary>
    private (string Name, int Index) GetOwnProgress() {
        var hero = HeroController.SilentInstance;
        var room = BossSceneController.Instance;
        if (!BossSequenceController.IsInSequence || !hero || HasDiedIn(room)) {
            return ("", 0);
        }

        var isPlaying = global::GameManager.instance.gameState == GameState.PLAYING;

        if (!room) {
            // After the last boss there is a short scene. Somewhere else means that the pantheon is over
            if (isPlaying && !SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName())) {
                return ("", 0);
            }
        } else if (room != _room && isPlaying && room.HasTransitionedIn) {
            _room = room;

            // In a rest room, the game already counts the room after it, but others need to know which room we are in
            var index = BossSequenceController.BossIndex - (room.customExitPoint ? 1 : 0);
            return (GetPantheon()?.name ?? "", index);
        }

        // The game already counts on when it leaves a room. For the last room that is when the player has won
        return _own.IsInPantheon && BossSequenceController.BossIndex >= BossSequenceController.BossCount
            ? (_own.Name, BossSequenceController.BossCount)
            : (_own.Name, _own.Index);
    }

    private static BossSequence GetPantheon() =>
        ReflectionHelper.GetField<BossSequence>(typeof(BossSequenceController), "currentSequence");

    private static void SetBossIndex(int index) =>
        ReflectionHelper.SetField(typeof(BossSequenceController), "bossIndex", index);

    /// <summary>
    /// The room of a pantheon that another player is furthest in, if that is further than the given room.
    /// </summary>
    private bool TryGetFurthestRoom(BossSequence pantheon, int from, out int room, out ushort id) {
        room = -1;
        id = 0;

        // Somebody who won does not count, like in IsAhead
        foreach (var other in _others.Values) {
            if (other.Name == pantheon.name && other.Index < pantheon.Count && other.Index > room) {
                room = other.Index;
                id = other.Id;
            }
        }

        return room > from && pantheon.CanLoad(room);
    }

    /// <summary>
    /// Callback method for when the game goes on to the next room of a pantheon. If another player is further than that,
    /// it goes to their room instead, the same way.
    /// </summary>
    private void OnFinishBossScene(
        On.BossSequenceController.orig_FinishBossScene orig,
        BossSceneController self,
        BossSceneController.SetupEventDelegate setupEvent
    ) {
        var pantheon = GetPantheon();
        var next = BossSequenceController.BossIndex + 1;
        if (_areBossesShared.Invoke() && pantheon && TryGetFurthestRoom(pantheon, next, out var room, out var id)) {
            Logger.Info($"Going to room {room} of the pantheon instead of {next}, because player {id} is there");

            // The game counts on by itself and skips rooms that this player has not unlocked
            SetBossIndex(room - 1);
        }

        orig(self, setupEvent);
    }

    /// <summary>
    /// Callback method for when the player enters a pantheon at its door. If other players are already further in it, the
    /// player starts in their room. The game itself can start a pantheon in another room, but only puts the bindings on in
    /// the first one, so that happens in the room that the player starts in.
    /// </summary>
    private void OnBeginPantheon(On.BossDoorChallengeUI.orig_Begin orig, BossDoorChallengeUI self) {
        var door = ReflectionHelper.GetField<BossDoorChallengeUI, BossSequenceDoor>(self, "door");
        var pantheon = door ? door.bossSequence : null;
        if (!_areBossesShared.Invoke() || !pantheon || !TryGetFurthestRoom(pantheon, 0, out var room, out var id)) {
            orig(self);
            return;
        }

        var doorFsm = ReflectionHelper.GetField<BossSequenceDoor, PlayMakerFSM>(door, "challengeFSM");
        var toScene = doorFsm ? doorFsm.FsmVariables.FindFsmString("To Scene") : null;
        if (toScene == null) {
            orig(self);
            return;
        }

        Logger.Info($"Starting the pantheon in room {room}, because player {id} is there");
        UiManager.InternalChatBox.AddMessage($"Catching up with {_getUsername.Invoke(id)}");

        // The door sets the first room again when the Atrium loads anew
        toScene.Value = pantheon.GetSceneAt(room);
        orig(self);
        SetBossIndex(room);

        var setup = BossSceneController.SetupEvent;
        BossSceneController.SetupEvent = bossRoom => {
            setup?.Invoke(bossRoom);
            BossSequenceController.ApplyBindings();
        };
    }

    /// <summary>
    /// End the room that we are in if another player is already further in the same pantheon.
    /// </summary>
    private void CatchUp() {
        var ahead = _others.Values.Where(IsAhead).OrderByDescending(other => other.Index).FirstOrDefault();
        if (ahead == null) {
            _isCatchingUp = false;
            return;
        }

        var room = BossSceneController.Instance;

        // Rooms with their own exit are for resting, so players leave those when they want to
        if (!room || room != _room || room.customExitPoint ||
            global::GameManager.instance.gameState != GameState.PLAYING ||
            !HasArrived(room) || PlayerData.instance.health <= 0 ||
            ReflectionHelper.GetField<BossSceneController, bool>(room, "endedScene")) {
            return;
        }

        Logger.Info($"Ending room {_own.Index} of the pantheon, because player {ahead.Id} is at {ahead.Index}");

        if (!_isCatchingUp) {
            _isCatchingUp = true;
            UiManager.InternalChatBox.AddMessage($"Catching up with {_getUsername.Invoke(ahead.Id)}");
        }

        // There is no death of a boss to wait for, and the player can only be hurt until the transition starts
        room.bossesDeadWaitTime = 0f;
        room.EndBossScene();
    }

    /// <summary>
    /// The game shows how long a pantheon took at its end, but counts from when the player entered it. Somebody who joins
    /// the others in their run takes over its time instead, so everyone ends with the time of the whole run. These are the
    /// players who were already in the pantheon when we entered it, and those we catch up with later. Until we arrive in
    /// their room, the time becomes that of the longest run among them, if it is longer than our own.
    /// </summary>
    private void CarryOverRunTime() {
        if (!_isRunStarted) {
            _isRunStarted = true;

            foreach (var other in _others.Values.Where(other => other.Name == _own.Name && other.Index >= _own.Index &&
                                                                 other.Index < BossSequenceController.BossCount)) {
                _runFriends.Add(other.Id);
            }
        }

        foreach (var other in _others.Values.Where(IsAhead)) {
            _runFriends.Add(other.Id);
        }

        if (_runFriends.Count == 0 || !BossSequenceController.IsInSequence) {
            return;
        }

        var room = BossSceneController.Instance;
        var hasArrived = room && room == _room && HasArrived(room);
        var timer = BossSequenceController.Timer;

        foreach (var id in _runFriends.ToList()) {
            if (!_others.TryGetValue(id, out var other) || other.Name != _own.Name || other.Index < _own.Index) {
                _runFriends.Remove(id);
                continue;
            }

            timer = System.Math.Max(timer, other.GetTimerNow());

            if (hasArrived && other.Index == _own.Index) {
                Logger.Info($"In the room of player {id}, the time of the run is {timer:F1}s");
                _runFriends.Remove(id);
            }
        }

        BossSequenceController.Timer = timer;
    }

    /// <summary>
    /// Whether another player is further in the pantheon that we are in.
    /// </summary>
    private bool IsAhead(PantheonProgress other) {
        if (other.Name != _own.Name || other.Index <= _own.Index) {
            return false;
        }

        // Somebody who won does not skip a whole pantheon for a player who starts again right away
        var count = BossSequenceController.BossCount;
        return other.Index < count || _own.Index == count - 1;
    }
}
