// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HutongGames.PlayMaker;
using UnityEngine;
using PlayMakerFsm = HutongGames.PlayMaker.Fsm;
using ReflectionHelper = Modding.ReflectionHelper;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Makes the enemies that we simulate for everyone in the room go after the nearest player instead of always us.
/// </summary>
internal class EnemyTargeting {
    /// <summary>
    /// The time in seconds between checks for which player is the nearest.
    /// </summary>
    private const float CheckTime = 0.25f;

    /// <summary>
    /// How much nearer another player needs to be before an enemy switches, so it does not keep turning around.
    /// </summary>
    private const float SwitchFactor = 0.8f;

    /// <summary>
    /// The layer for terrain.
    /// </summary>
    private const int TerrainMask = 1 << 8;

    /// <summary>
    /// The starts of the names of actions that do something with a game object, rather than only looking at where it is.
    /// These need to keep using our own player, since they can for example take control away and give it back later.
    /// </summary>
    private static readonly string[] UnsafeActions = [
        "Activate", "Add", "Call", "Destroy", "Enable", "GetFsm", "GetPlayerData", "iTween", "Play", "Recycle", "Send",
        "Set", "Spawn", "Take", "Tk2d", "Translate"
    ];

    /// <summary>
    /// Actions that start with one of <see cref="UnsafeActions"/>, but only pass a game object on.
    /// </summary>
    private static readonly string[] SafeActions = ["SetGameObject", "SetFsmGameObject"];

    private static readonly Dictionary<Type, FieldInfo[]> ActionFields = new();

    /// <summary>
    /// The current target of each entity.
    /// </summary>
    private readonly Dictionary<Entity, EntityTarget> _targets = new();

    /// <summary>
    /// Function to get the objects of the other players in the room.
    /// </summary>
    private readonly Func<IEnumerable<GameObject>> _getOtherPlayers;

    private List<GameObject> _otherPlayers = [];

    /// <summary>
    /// Whether each line of sight belongs to a boss that only exists in our game.
    /// </summary>
    private readonly Dictionary<LineOfSightDetector, bool> _isOwnBoss = new();

    private float _nextCheckTime;

    public EnemyTargeting(Func<IEnumerable<GameObject>> getOtherPlayers) {
        _getOtherPlayers = getOtherPlayers;
    }

    public void RegisterHooks() {
        On.LineOfSightDetector.Update += OnLineOfSightUpdate;
    }

    public void DeregisterHooks() {
        On.LineOfSightDetector.Update -= OnLineOfSightUpdate;

        Clear();
    }

    /// <summary>
    /// Forget everything about the room.
    /// </summary>
    public void Clear() {
        _targets.Clear();
        _isOwnBoss.Clear();
        _otherPlayers.Clear();
    }

    /// <summary>
    /// Update the targets of the given entities, which are simulated by us.
    /// </summary>
    public void Update(IEnumerable<Entity> entities) {
        if (Time.time < _nextCheckTime && Time.time > _nextCheckTime - CheckTime) {
            return;
        }

        _nextCheckTime = Time.time + CheckTime;

        var hero = HeroController.instance ? HeroController.instance.gameObject : null;
        if (!hero) {
            return;
        }

        var hadOtherPlayers = _otherPlayers.Count > 0;
        _otherPlayers = _getOtherPlayers.Invoke().Where(player => player && player.activeInHierarchy).ToList();

        if (_otherPlayers.Count == 0 && !hadOtherPlayers) {
            return;
        }

        foreach (var entity in entities) {
            var enemy = entity.Object.Host;
            if (!enemy) {
                continue;
            }

            // When the last other player left, this is the last check, so it also needs to reset enemies that are not active
            if (!enemy.activeInHierarchy && (_otherPlayers.Count > 0 || !_targets.ContainsKey(entity))) {
                continue;
            }

            if (!_targets.TryGetValue(entity, out var target)) {
                _targets[entity] = target = new EntityTarget(enemy);
            }

            target.Update(GetTarget(enemy, target.Player, hero), hero);

            // Enemies also notice other players that come close
            foreach (var alertRange in target.AlertRanges) {
                if (alertRange) {
                    ReflectionHelper.SetField(
                        alertRange,
                        "isHeroInRange",
                        IsInRange(alertRange, hero) || _otherPlayers.Any(player => IsInRange(alertRange, player))
                    );
                }
            }
        }
    }

    /// <summary>
    /// Get the player that the given enemy should go after.
    /// </summary>
    private GameObject GetTarget(GameObject enemy, GameObject current, GameObject hero) {
        Vector2 position = enemy.transform.position;

        var nearest = hero;
        var nearestDistance = GetDistance(hero);
        foreach (var player in _otherPlayers) {
            var distance = GetDistance(player);
            if (distance < nearestDistance) {
                nearest = player;
                nearestDistance = distance;
            }
        }

        var isCurrentHere = current && (current == hero || _otherPlayers.Contains(current));
        return isCurrentHere && nearestDistance > GetDistance(current) * SwitchFactor ? current : nearest;

        float GetDistance(GameObject player) => Vector2.Distance(position, player.transform.position);
    }

    private static bool IsInRange(AlertRange range, GameObject player) =>
        player && ReflectionHelper.GetField<AlertRange, Collider2D[]>(range, "colliders") is { } colliders && colliders.Any(
            collider => collider && collider.enabled && collider.OverlapPoint(player.transform.position)
        );

    /// <summary>
    /// Enemies also see other players that are not behind a wall.
    /// </summary>
    private void OnLineOfSightUpdate(On.LineOfSightDetector.orig_Update orig, LineOfSightDetector self) {
        orig(self);

        if (_otherPlayers.Count == 0 || self.CanSeeHero) {
            return;
        }

        if (OwnBosses.IsOn) {
            if (!_isOwnBoss.TryGetValue(self, out var isOwnBoss)) {
                _isOwnBoss[self] = isOwnBoss = OwnBosses.IsOwnBoss(self.gameObject);
            }

            if (isOwnBoss) {
                return;
            }
        }

        var alertRanges = ReflectionHelper.GetField<LineOfSightDetector, AlertRange[]>(self, "alertRanges");
        Vector2 position = self.transform.position;

        foreach (var player in _otherPlayers) {
            if (!player) {
                continue;
            }

            if (alertRanges is { Length: > 0 } && !alertRanges.Any(range => range && IsInRange(range, player))) {
                continue;
            }

            if (!Physics2D.Linecast(position, player.transform.position, TerrainMask)) {
                ReflectionHelper.SetField(self, "canSeeHero", true);
                return;
            }
        }
    }

    /// <summary>
    /// Whether the given variable is only used for looking at where a player is.
    /// </summary>
    private static bool IsSafe(PlayMakerFsm fsm, FsmGameObject variable) {
        foreach (var state in fsm.States) {
            foreach (var action in state.Actions) {
                var type = action.GetType();

                if (SafeActions.Contains(type.Name) || !UnsafeActions.Any(type.Name.StartsWith)) {
                    continue;
                }

                if (!ActionFields.TryGetValue(type, out var fields)) {
                    ActionFields[type] = fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
                }

                if (fields.Any(field => IsVariable(field.GetValue(action)))) {
                    return false;
                }
            }
        }

        return true;

        bool IsVariable(object value) => value switch {
            FsmOwnerDefault owner => owner.OwnerOption != OwnerDefaultOption.UseOwner && IsVariable(owner.GameObject),
            FsmEventTarget target => target.gameObject != null && IsVariable(target.gameObject),
            FsmGameObject gameObject => gameObject.Name == variable.Name && !string.IsNullOrEmpty(variable.Name),
            _ => false
        };
    }

    /// <summary>
    /// The target of a single entity.
    /// </summary>
    private class EntityTarget {
        /// <summary>
        /// The game object variables that may point to a player.
        /// </summary>
        private readonly List<(PlayMakerFsm Fsm, FsmGameObject Variable)> _variables = [];

        /// <summary>
        /// For the variables that did point to a player, whether they may be changed.
        /// </summary>
        private readonly Dictionary<FsmGameObject, bool> _isSafe = new();

        /// <summary>
        /// The player that the entity goes after.
        /// </summary>
        public GameObject Player { get; private set; }

        /// <summary>
        /// The areas in which the entity notices players.
        /// </summary>
        public AlertRange[] AlertRanges { get; }

        public EntityTarget(GameObject enemy) {
            AlertRanges = enemy.GetComponentsInChildren<AlertRange>(true);

            foreach (var fsm in enemy.GetComponentsInChildren<PlayMakerFSM>(true)) {
                _variables.AddRange(fsm.FsmVariables.GameObjectVariables.Select(variable => (fsm.Fsm, variable)));
            }
        }

        /// <summary>
        /// Make the entity go after the given player.
        /// </summary>
        public void Update(GameObject player, GameObject hero) {
            var previous = Player;
            Player = player;

            foreach (var (fsm, variable) in _variables) {
                var value = variable.Value;
                if (value == player || value != hero && (!previous || value != previous)) {
                    continue;
                }

                if (!_isSafe.TryGetValue(variable, out var isSafe)) {
                    _isSafe[variable] = isSafe = IsSafe(fsm, variable);
                }

                if (isSafe) {
                    variable.Value = player;
                }
            }
        }
    }
}
