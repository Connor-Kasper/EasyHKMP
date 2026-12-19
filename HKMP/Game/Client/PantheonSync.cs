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
/// of a player who is behind ends without a fight, until everyone is in the same room.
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
        On.HeroController.Die += OnDie;
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        On.BossSceneController.EndBossScene -= OnEndBossScene;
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
    }

    /// <summary>
    /// Callback method for when the progress of another player is received.
    /// </summary>
    public void OnProgress(PantheonProgress progress) {
        if (_others.TryGetValue(progress.Id, out var known) && known.Number > progress.Number) {
            return;
        }

        Logger.Info($"Player {progress.Id} is in pantheon '{progress.Name}' at {progress.Index}");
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
        } else {
            _isCatchingUp = false;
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
            Index = (byte) index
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

            return (GetPantheon()?.name ?? "", BossSequenceController.BossIndex);
        }

        // The game already counts on when it leaves a room. For the last room that is when the player has won
        return _own.IsInPantheon && BossSequenceController.BossIndex >= BossSequenceController.BossCount
            ? (_own.Name, BossSequenceController.BossCount)
            : (_own.Name, _own.Index);
    }

    private static BossSequence GetPantheon() =>
        ReflectionHelper.GetField<BossSequence>(typeof(BossSequenceController), "currentSequence");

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
