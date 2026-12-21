// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Game.Client.Entity;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Lets Grimmkin appear if any player in the room wears Grimmchild. The game only looks at the player that simulates the
/// enemies of the room, and only when that player enters. Only in a shared world, where the Grimmchild level and the
/// collected flames that this player checks are the same for everyone.
/// </summary>
internal class GrimmkinSync {
    /// <summary>
    /// The name of the FSM that lets a Grimmkin appear.
    /// </summary>
    private const string FsmName = "Spawn Control";

    private readonly Action<RoomEvent> _send;
    private readonly EntityManager _entityManager;
    private readonly Func<bool> _isWorldShared;

    /// <summary>
    /// Whether we told the player that simulates the enemies of this room that we wear Grimmchild, or don't need to.
    /// </summary>
    private bool _isDone;

    /// <summary>
    /// Whether another player in this room wears Grimmchild, and the place of the Grimmkin was not checked yet.
    /// </summary>
    private bool _isWanted;

    public GrimmkinSync(Action<RoomEvent> send, EntityManager entityManager, Func<bool> isWorldShared) {
        _send = send;
        _entityManager = entityManager;
        _isWorldShared = isWorldShared;
    }

    /// <summary>
    /// Forget the previous room.
    /// </summary>
    public void Clear() {
        _isDone = false;
        _isWanted = false;
    }

    public void Update() {
        if (_isDone && !_isWanted || !_entityManager.IsSceneHostDetermined) {
            return;
        }

        if (!_isDone) {
            _isDone = true;
            if (!_entityManager.IsSceneHost && _isWorldShared() &&
                PlayerData.instance.GetBool(nameof(PlayerData.equippedCharm_40)) &&
                _entityManager.Find(EntityType.GrimmkinSpawner) != null) {
                _send.Invoke(new RoomEvent {
                    Type = RoomEventType.GrimmchildWorn, Key = SceneTag.Get(SceneUtil.GetCurrentSceneName())
                });
            }
        }

        if (_isWanted && _entityManager.IsSceneHost) {
            TrySpawn();
        }
    }

    /// <summary>
    /// Another player in the room wears Grimmchild. The event can still arrive from the room before.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        if (EntityManager.IsForCurrentScene((ushort) roomEvent.Key, "Grimmchild of another player")) {
            _isWanted = true;
        }
    }

    /// <summary>
    /// Let the Grimmkin appear, if the game decided not to because we don't wear Grimmchild.
    /// </summary>
    private void TrySpawn() {
        var spawner = _entityManager.Find(EntityType.GrimmkinSpawner)?.Object.Host;
        var fsm = spawner ? spawner.LocateMyFSM(FsmName) : null;
        if (!fsm) {
            _isWanted = false;
            return;
        }

        if (spawner.activeSelf) {
            // The game did not decide yet, or the Grimmkin is there already
            _isWanted = fsm.ActiveStateName is null or "" or "Pause" or "Extra Wait" or "State";
            return;
        }

        _isWanted = false;

        var playerData = PlayerData.instance;
        var level = fsm.FsmVariables.GetFsmInt("Level").Value;
        if (fsm.FsmVariables.GetFsmBool("Activated").Value ||
            playerData.GetInt(nameof(PlayerData.grimmChildLevel)) != level ||
            playerData.GetInt(nameof(PlayerData.flamesCollected)) >= playerData.GetInt(nameof(PlayerData.flamesRequired))) {
            return;
        }

        Logger.Info($"Letting a Grimmkin of level {level} appear for another player");
        spawner.SetActive(true);
        fsm.SetState($"Level {level}");
    }
}
