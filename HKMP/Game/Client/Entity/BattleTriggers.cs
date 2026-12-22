// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using Hkmp.Logging;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Lets other players start fights in the room that we simulate, by walking into the area that starts them. The game
/// only notices our own player there, so a boss would keep waiting if another player gets to it first.
/// </summary>
internal class BattleTriggers {
    /// <summary>
    /// Events that are only sent by objects that start fights or wake up enemies. Other areas that notice the player,
    /// such as those for the camera, music and conversations, should only work for the local player.
    /// </summary>
    private static readonly HashSet<string> BattleEvents = [
        "BG CLOSE", "BATTLE START", "WAKE", "ALERT", "PHASE 2", "PHASE2 RISE", "DUNG START"
    ];

    /// <summary>
    /// Names of FSMs that make enemies appear without sending one of the <see cref="BattleEvents"/>.
    /// </summary>
    private static readonly HashSet<string> SpawnFsmNames = ["activate", "Spawn"];

    /// <summary>
    /// The time in seconds between checks. Short enough to notice a player that dashes through a narrow area.
    /// </summary>
    private const float CheckTime = 1f / 30f;

    private float _nextCheckTime;

    /// <summary>
    /// The areas in the current room, or null if they were not searched for yet.
    /// </summary>
    private List<Area> _areas;

    /// <summary>
    /// Forget the areas, so they are searched for again when needed.
    /// </summary>
    public void Clear() {
        _areas = null;
    }

    /// <summary>
    /// Check whether other players entered or left an area. Only used by the player that simulates the room.
    /// </summary>
    /// <param name="players">The objects of the other players in the room.</param>
    /// <param name="entities">The entities in the room.</param>
    public void Update(IEnumerable<GameObject> players, IEnumerable<Entity> entities) {
        if (Time.time < _nextCheckTime && Time.time > _nextCheckTime - CheckTime) {
            return;
        }

        _nextCheckTime = Time.time + CheckTime;

        var playerColliders = players
            .Where(player => player && player.activeInHierarchy)
            .Select(player => player.GetComponent<Collider2D>())
            .Where(collider => collider)
            .ToList();

        if (playerColliders.Count == 0 && _areas == null) {
            return;
        }

        var hero = HeroController.instance;
        var heroCollider = hero ? hero.GetComponent<Collider2D>() : null;
        if (!heroCollider) {
            return;
        }

        _areas ??= FindAreas(entities);

        foreach (var area in _areas) {
            area.Update(playerColliders, heroCollider);
        }
    }

    /// <summary>
    /// Find the areas in all loaded scenes, including areas that are not active yet.
    /// </summary>
    private static List<Area> FindAreas(IEnumerable<Entity> entities) {
        var enemies = new HashSet<Transform>(
            entities
                .Where(entity => entity.Object.Host && entity.Type is not (EntityType.BattleGate or EntityType.CameraLockArea))
                .Select(entity => entity.Object.Host.transform)
        );

        var objects = new HashSet<GameObject>();
        foreach (var fsm in Resources.FindObjectsOfTypeAll<PlayMakerFSM>()) {
            try {
                // Objects that are not in a scene are prefabs
                if (!fsm.gameObject.scene.IsValid() || !fsm.GetComponent<Collider2D>() || !HasTrigger(fsm)) {
                    continue;
                }

                // If bosses are not shared, other players do not start our fights. Areas outside of fights can belong to a boss
                // in the same room
                if (IsPartOfEnemy(fsm.transform) || !OwnBosses.IsInRoom && StartsBattle(fsm)) {
                    objects.Add(fsm.gameObject);
                }
            } catch (Exception e) {
                Logger.Warn($"Could not check whether '{fsm.name}' starts a fight: {e.Message}");
            }
        }

        // The regions that wake sleeping enemies, such as Funglings and Fungoons. They have no FSM of their own
        foreach (var region in Resources.FindObjectsOfTypeAll<EnemyWakeRegion>()) {
            if (region.gameObject.scene.IsValid() && region.GetComponent<Collider2D>() &&
                IsPartOfEnemy(region.fsm ? region.fsm.transform : region.transform)) {
                objects.Add(region.gameObject);
            }
        }

        return objects.Select(obj => new Area(obj)).ToList();

        bool IsPartOfEnemy(Transform transform) {
            for (; transform; transform = transform.parent) {
                if (enemies.Contains(transform)) {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether the FSM waits for something to enter its area.
    /// </summary>
    private static bool HasTrigger(PlayMakerFSM fsm) => fsm.Fsm.States.Any(state =>
        state.Actions.Any(action => action.GetType().Name is var name &&
                                    (name.StartsWith("Trigger2dEvent") || name.StartsWith("SendTrigger2DEvent")))
    );

    /// <summary>
    /// Whether the FSM starts a fight or makes enemies appear.
    /// </summary>
    private static bool StartsBattle(PlayMakerFSM fsm) =>
        SpawnFsmNames.Contains(fsm.FsmName) ||
        fsm.Fsm.States.SelectMany(state => state.Actions).Any(action => {
            if (!action.GetType().Name.StartsWith("SendEvent")) {
                return false;
            }

            return action.GetType().GetField("sendEvent")?.GetValue(action) switch {
                FsmString text => BattleEvents.Contains(text.Value),
                FsmEvent fsmEvent => BattleEvents.Contains(fsmEvent.Name),
                _ => false
            };
        });

    /// <summary>
    /// A single area that notices players.
    /// </summary>
    private class Area {
        private readonly GameObject _object;

        private readonly Collider2D[] _colliders;

        /// <summary>
        /// Whether another player was in the area at the last check.
        /// </summary>
        private bool _wasInside;

        public Area(GameObject obj) {
            _object = obj;
            _colliders = obj.GetComponents<Collider2D>();
        }

        /// <summary>
        /// Tell the object when the first of the other players enters and the last one leaves. Objects expect this to be
        /// the local player, whose collider is passed on.
        /// </summary>
        public void Update(List<Collider2D> playerColliders, Collider2D heroCollider) {
            // Enemies that move often notice other players by themselves, but enemies that sleep do not. Telling the object
            // twice is not a problem, because it is no longer waiting for a player the second time.
            if (!_object || !_object.activeInHierarchy || _colliders.Any(collider => !collider)) {
                _wasInside = false;
                return;
            }

            var isInside = playerColliders.Any(IsInside);
            if (isInside) {
                if (!_wasInside) {
                    Logger.Info($"Another player entered the area of '{_object.name}'");
                    Send("OnTriggerEnter2D");
                }

                // The object may only start waiting for a player after it was entered
                Send("OnTriggerStay2D");
            } else if (_wasInside && !IsInside(heroCollider)) {
                Send("OnTriggerExit2D");
            }

            _wasInside = isInside;

            return;

            void Send(string message) {
                if (_object) {
                    _object.SendMessage(message, heroCollider, SendMessageOptions.DontRequireReceiver);
                }
            }
        }

        /// <summary>
        /// Whether the body of a player touches the area, checked like <see cref="EnemyTargeting"/> does. Before, a body
        /// switched off in a shadow dash counted as gone: the area was told that the player left, but a wake region's
        /// enemy stayed awake because that check still saw the player, and nothing told it again once they really left.
        /// </summary>
        private bool IsInside(Collider2D player) => EnemyTargeting.IsInRange(_colliders, player.gameObject);
    }
}
