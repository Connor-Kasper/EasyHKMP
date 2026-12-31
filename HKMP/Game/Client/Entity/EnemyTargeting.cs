// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Animation;
using HutongGames.PlayMaker;
using UnityEngine;
using Object = UnityEngine.Object;
using Logger = Hkmp.Logging.Logger;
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
    /// How close the camera needs to be for an enemy that walks to start, as in the game.
    /// </summary>
    private const float WalkerCameraDistance = 60f;

    /// <summary>
    /// The lowest place of the camera in a room, as in the game.
    /// </summary>
    private const float CameraMinX = 14.6f;
    private const float CameraMinY = 8.3f;

    /// <summary>
    /// The layer for terrain.
    /// </summary>
    private const int TerrainMask = 1 << 8;

    /// <summary>
    /// About the size of the body of the knight, for players without a collider. The depth does not matter in 2D.
    /// </summary>
    private static readonly Vector3 KnightSize = new(0.5f, 1.3f, float.MaxValue);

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

    /// <summary>
    /// The alert ranges that only notice a player because we told them that another player is in them. The game itself
    /// only changes whether a range noticed the player when something enters or leaves it, so we must never tell it that
    /// nobody is there unless we were the ones who said somebody was.
    /// </summary>
    private readonly HashSet<AlertRange> _forcedRanges = [];

    /// <summary>
    /// The alert ranges of the enemies that we simulate, which we check for other players.
    /// </summary>
    private readonly HashSet<AlertRange> _checkedRanges = [];

    private float _nextCheckTime;

    /// <summary>
    /// The area around our camera in which the game switches enemies on.
    /// </summary>
    private BoxCollider2D _activeRegion;

    public EnemyTargeting(Func<IEnumerable<GameObject>> getOtherPlayers) {
        _getOtherPlayers = getOtherPlayers;
    }

    public void RegisterHooks() {
        On.LineOfSightDetector.Update += OnLineOfSightUpdate;
        On.AlertRange.OnTriggerEnter2D += OnAlertRangeEnter;
        On.AlertRange.OnTriggerExit2D += OnAlertRangeExit;
        On.EnemyWakeRegion.OnTriggerEnter2D += OnWakeRegionEnter;
        On.EnemyWakeRegion.OnTriggerExit2D += OnWakeRegionExit;
        On.HutongGames.PlayMaker.Actions.GetDistance.DoGetDistance += OnGetDistance;
        On.Walker.UpdateWaitingForConditions += OnWalkerWait;
    }

    public void DeregisterHooks() {
        On.LineOfSightDetector.Update -= OnLineOfSightUpdate;
        On.AlertRange.OnTriggerEnter2D -= OnAlertRangeEnter;
        On.AlertRange.OnTriggerExit2D -= OnAlertRangeExit;
        On.EnemyWakeRegion.OnTriggerEnter2D -= OnWakeRegionEnter;
        On.EnemyWakeRegion.OnTriggerExit2D -= OnWakeRegionExit;
        On.HutongGames.PlayMaker.Actions.GetDistance.DoGetDistance -= OnGetDistance;
        On.Walker.UpdateWaitingForConditions -= OnWalkerWait;

        Clear();
    }

    /// <summary>
    /// Forget everything about the room.
    /// </summary>
    public void Clear() {
        foreach (var range in _forcedRanges) {
            if (range) {
                SetInRange(range, false);
            }
        }

        _forcedRanges.Clear();
        _checkedRanges.Clear();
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
                if (_targets.TryGetValue(entity, out var gone)) {
                    Release(gone.AlertRanges);
                }

                continue;
            }

            // When the last other player left, this is the last check, so it also needs to reset enemies that are not active
            if (!enemy.activeInHierarchy && (_otherPlayers.Count > 0 || !_targets.ContainsKey(entity))) {
                continue;
            }

            if (!_targets.TryGetValue(entity, out var target)) {
                _targets[entity] = target = new EntityTarget(enemy, hero);
            }

            target.Update(GetTarget(enemy, target.Player, hero), hero);
            WakeNearOthers(enemy, target);

            // Enemies also notice other players that come close, while what the game noticed of our own player stays as it is
            target.FindMovedRanges();
            foreach (var alertRange in target.AlertRanges) {
                if (!alertRange) {
                    continue;
                }

                _checkedRanges.Add(alertRange);
                if (_otherPlayers.Any(player => IsInRange(alertRange, player))) {
                    if (!alertRange.IsHeroInRange) {
                        SetInRange(alertRange, true);
                        _forcedRanges.Add(alertRange);
                    }
                } else if (_forcedRanges.Remove(alertRange)) {
                    SetInRange(alertRange, false);
                }
            }
        }
    }

    private static void SetInRange(AlertRange range, bool value) =>
        ReflectionHelper.SetField(range, "isHeroInRange", value);

    /// <summary>
    /// Switch off the given ranges if they only noticed another player because of us.
    /// </summary>
    private void Release(IEnumerable<AlertRange> ranges) {
        foreach (var range in ranges) {
            if (_forcedRanges.Remove(range) && range) {
                SetInRange(range, false);
            }
        }
    }

    /// <summary>
    /// Whether a collider belongs to another player: their body, their attacks, or a spell they cast.
    /// </summary>
    private bool IsOtherPlayer(Collider2D other) {
        if (!other) {
            return false;
        }

        var transform = other.transform;
        if (transform.GetComponentInParent<RemoteNail>()) {
            return true;
        }

        foreach (var player in _getOtherPlayers.Invoke()) {
            if (player && transform.IsChildOf(player.transform.parent ? player.transform.parent : player.transform)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The game itself only gets to see our own player enter a range; other players are checked by <see cref="Update"/>.
    /// When our player enters a range that only notices another player because of us, find out whether the game itself
    /// now notices a player there, so that it stays noticed after the other player leaves.
    /// </summary>
    private void OnAlertRangeEnter(On.AlertRange.orig_OnTriggerEnter2D orig, AlertRange self, Collider2D other) {
        if (IsOtherPlayer(other)) {
            return;
        }

        if (!_forcedRanges.Contains(self)) {
            orig(self, other);
            return;
        }

        SetInRange(self, false);
        orig(self, other);

        if (self.IsHeroInRange) {
            _forcedRanges.Remove(self);
        } else {
            SetInRange(self, true);
        }
    }

    /// <summary>
    /// The game itself only gets to see our own player leave a range, since it would otherwise forget our player when
    /// another player leaves. If another player is still in the range, it keeps noticing them.
    /// </summary>
    private void OnAlertRangeExit(On.AlertRange.orig_OnTriggerExit2D orig, AlertRange self, Collider2D other) {
        if (IsOtherPlayer(other)) {
            return;
        }

        orig(self, other);

        if (_forcedRanges.Contains(self)) {
            SetInRange(self, true);
        } else if (!self.IsHeroInRange && _checkedRanges.Contains(self) &&
                   _otherPlayers.Any(player => IsInRange(self, player))) {
            SetInRange(self, true);
            _forcedRanges.Add(self);
        } else if (self.IsHeroInRange && _checkedRanges.Contains(self) && HeroController.instance &&
                   !IsInRange(self, HeroController.instance.gameObject) && _otherPlayers.Any(player => IsInRange(self, player))) {
            // A range of more than one collider stays on for another player still in it: then it is ours to switch off
            _forcedRanges.Add(self);
        }
    }

    /// <summary>
    /// A wake region, such as the one of a Fungling or a Fungoon, wakes its enemy when anything enters it and puts it to
    /// sleep when anything leaves it. The bodies of other players touch it too, so the enemy fell asleep and stood still
    /// next to a player as soon as another player left the region. Only our own player goes through here; the first other
    /// player that enters and the last one that leaves are passed on by <see cref="BattleTriggers"/>.
    /// </summary>
    private void OnWakeRegionEnter(On.EnemyWakeRegion.orig_OnTriggerEnter2D orig, EnemyWakeRegion self, Collider2D other) {
        if (IsOtherPlayer(other)) {
            return;
        }

        orig(self, other);
    }

    /// <summary>
    /// When our own player leaves a wake region, the enemy only sleeps if no other player is still in it.
    /// </summary>
    private void OnWakeRegionExit(On.EnemyWakeRegion.orig_OnTriggerExit2D orig, EnemyWakeRegion self, Collider2D other) {
        if (IsOtherPlayer(other)) {
            return;
        }

        var colliders = self.GetComponents<Collider2D>();
        if (_getOtherPlayers.Invoke().Any(player => player && player.activeInHierarchy && IsInRange(colliders, player))) {
            return;
        }

        orig(self, other);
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

    /// <summary>
    /// Whether the body of a player touches a range, like the game checks it for our own player. Only checking where the
    /// player is would miss them in flat ranges, such as the one of Massive Moss Charger.
    /// </summary>
    private static bool IsInRange(AlertRange range, GameObject player) =>
        IsInRange(ReflectionHelper.GetField<AlertRange, Collider2D[]>(range, "colliders"), player);

    /// <summary>
    /// Whether the body of a player touches any of the given colliders. A body that is switched off for a moment (in a
    /// shadow dash) counts by where the player is. <see cref="BattleTriggers"/> uses this too, so that both agree whether
    /// another player is still in a wake region.
    /// </summary>
    internal static bool IsInRange(Collider2D[] colliders, GameObject player) {
        if (!player || colliders == null) {
            return false;
        }

        var body = player.GetComponent<Collider2D>();
        var hasBody = body && body.enabled;
        var bounds = hasBody ? body.bounds : new Bounds(player.transform.position, KnightSize);

        return colliders.Any(collider => collider && collider.enabled && collider.gameObject.activeInHierarchy && (
            hasBody ? collider.Distance(body) is { isValid: true, isOverlapped: true } : collider.bounds.Intersects(bounds)
        ));
    }

    /// <summary>
    /// Enemies also see other players that are not behind a wall.
    /// </summary>
    private void OnLineOfSightUpdate(On.LineOfSightDetector.orig_Update orig, LineOfSightDetector self) {
        var alertRanges = _forcedRanges.Count > 0
            ? ReflectionHelper.GetField<LineOfSightDetector, AlertRange[]>(self, "alertRanges")
            : null;
        var forced = alertRanges?.Where(_forcedRanges.Contains).ToArray();

        // The game looks for our own player once a range notices somebody, so it must not see the ranges that only notice
        // other players, or the enemy would see us from across the room
        if (forced is { Length: > 0 }) {
            foreach (var range in forced) {
                SetInRange(range, false);
            }

            orig(self);

            foreach (var range in forced) {
                SetInRange(range, true);
            }
        } else {
            orig(self);
        }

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

        alertRanges ??= ReflectionHelper.GetField<LineOfSightDetector, AlertRange[]>(self, "alertRanges");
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
    /// Some enemies, such as Gruzzers, also wait until the camera comes close, see <see cref="WakeNearOthers"/>. The
    /// nearest player counts for them, as if each player had a camera.
    /// </summary>
    private void OnGetDistance(
        On.HutongGames.PlayMaker.Actions.GetDistance.orig_DoGetDistance orig,
        HutongGames.PlayMaker.Actions.GetDistance self
    ) {
        orig(self);

        if (_otherPlayers.Count == 0 || self.storeResult == null || self.target?.Value is not { } camera || !camera ||
            !camera.CompareTag("MainCamera")) {
            return;
        }

        var enemy = self.Fsm.GetOwnerDefaultTarget(self.gameObject);
        if (enemy && _targets.Keys.Any(entity => entity.Object.Host == self.Fsm.GameObject)) {
            self.storeResult.Value = Mathf.Min(self.storeResult.Value, GetCameraDistance(enemy, camera));
        }
    }

    /// <summary>
    /// Enemies that walk wait for the camera too, and some for a player at a certain place in the room.
    /// </summary>
    private void OnWalkerWait(On.Walker.orig_UpdateWaitingForConditions orig, Walker self) {
        if (_otherPlayers.Count > 0 && _targets.Keys.Any(entity => entity.Object.Host == self.gameObject)) {
            var camera = GameCameras.instance ? GameCameras.instance.mainCamera : null;
            if (camera && GetCameraDistance(self.gameObject, camera.gameObject) < WalkerCameraDistance) {
                ReflectionHelper.SetField(self, "didFulfilCameraDistanceCondition", true);
            }

            var waitX = ReflectionHelper.GetField<Walker, float>(self, "waitHeroX");
            if (_otherPlayers.Any(player => player && Mathf.Abs(player.transform.position.x - waitX) < 1f)) {
                ReflectionHelper.SetField(self, "didFulfilHeroXCondition", true);
            }
        }

        orig(self);
    }

    /// <summary>
    /// The game switches the FSMs of many enemies on when they come into the area around the camera, which only exists for
    /// our own player. In a large room, such as the tall one in the Forgotten Crossroads, the enemies near another player
    /// stayed frozen until we came there, and only took damage. Switch them on when another player would see them, too.
    /// </summary>
    private void WakeNearOthers(GameObject enemy, EntityTarget target) {
        if (target.Activators.Length == 0 || _otherPlayers.Count == 0) {
            return;
        }

        if (!_activeRegion) {
            var region = Object.FindObjectOfType<ActiveRegion>();
            _activeRegion = region ? region.GetComponent<BoxCollider2D>() : null;
            if (!_activeRegion) {
                return;
            }
        }

        var size = _activeRegion.bounds.size;
        Vector2 position = enemy.transform.position;
        if (_otherPlayers.SelectMany(GetCameraPositions).Any(camera =>
                Mathf.Abs(camera.x - position.x) < size.x / 2f && Mathf.Abs(camera.y - position.y) < size.y / 2f
            )) {
            foreach (var activator in target.Activators) {
                if (activator && activator.isActiveAndEnabled) {
                    // Does nothing if the game already did it
                    activator.Activate();
                }
            }

            target.Activators = [];
        }
    }

    /// <summary>
    /// Where the camera of another player can be: at the player, or further inside when they are at the edge of the room.
    /// </summary>
    private static IEnumerable<Vector2> GetCameraPositions(GameObject player) {
        if (!player) {
            yield break;
        }

        Vector2 position = player.transform.position;
        yield return position;

        var controller = GameCameras.instance ? GameCameras.instance.cameraController : null;
        if (controller) {
            yield return new Vector2(
                Mathf.Max(Mathf.Min(position.x, controller.xLimit), CameraMinX),
                Mathf.Max(Mathf.Min(position.y, controller.yLimit), CameraMinY)
            );
        }
    }

    /// <summary>
    /// How far an enemy would be from the camera of the nearest other player. The game measures this in 3D, and the camera
    /// is far in front of the room.
    /// </summary>
    private float GetCameraDistance(GameObject enemy, GameObject camera) {
        var position = enemy.transform.position;
        var depth = camera.transform.position.z - position.z;
        return _otherPlayers.SelectMany(GetCameraPositions)
            .Select(other => new Vector3(other.x - position.x, other.y - position.y, depth).magnitude)
            .DefaultIfEmpty(float.MaxValue)
            .Min();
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
        public AlertRange[] AlertRanges { get; private set; }

        /// <summary>
        /// What switches the FSMs of the entity on, until we did that because of another player.
        /// </summary>
        public FSMActivator[] Activators { get; set; }

        /// <summary>
        /// The object variables of the FSMs, which can hold an alert range that the FSM moved out of the entity.
        /// </summary>
        private readonly List<FsmObject> _objectVariables = [];

        public EntityTarget(GameObject enemy, GameObject hero) {
            AlertRanges = enemy.GetComponentsInChildren<AlertRange>(true);
            Activators = enemy.GetComponents<FSMActivator>();

            foreach (var fsm in enemy.GetComponentsInChildren<PlayMakerFSM>(true)) {
                _variables.AddRange(fsm.FsmVariables.GameObjectVariables.Select(variable => (fsm.Fsm, variable)));
                _variables.AddRange(CopyGlobalHero(fsm.Fsm, hero).Select(variable => (fsm.Fsm, variable)));
                _objectVariables.AddRange(fsm.FsmVariables.ObjectVariables);
            }
        }

        /// <summary>
        /// Some enemies find our player through a global variable, which is the same for every FSM and so can't point to
        /// another player. The Enraged Guardian noticed the nearest player with his own variables, but turned to the
        /// player in the global "Hero" and shot his laser that way, away from the player he was fighting. The actions
        /// of the given FSM get their own copy of such a variable instead, which can point to another player.
        /// </summary>
        private static List<FsmGameObject> CopyGlobalHero(PlayMakerFsm fsm, GameObject hero) {
            var copies = new Dictionary<FsmGameObject, FsmGameObject>();
            var globals = FsmVariables.GlobalVariables.GameObjectVariables;

            foreach (var state in fsm.States) {
                foreach (var action in state.Actions) {
                    var type = action.GetType();
                    if (!ActionFields.TryGetValue(type, out var fields)) {
                        ActionFields[type] = fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
                    }

                    foreach (var field in fields) {
                        var value = field.GetValue(action);
                        if (value is FsmGameObject gameObject && IsGlobalHero(gameObject)) {
                            field.SetValue(action, GetCopy(gameObject));
                        } else if (value is FsmOwnerDefault { OwnerOption: OwnerDefaultOption.SpecifyGameObject } owner &&
                                   IsGlobalHero(owner.GameObject)) {
                            owner.GameObject = GetCopy(owner.GameObject);
                        }
                    }
                }
            }

            if (copies.Count > 0) {
                var names = string.Join(", ", copies.Keys.Select(variable => variable.Name).ToArray());
                Logger.Info($"FSM '{fsm.GameObject.name}/{fsm.Name}' gets its own copy of global variable(s) {names}");
            }

            return copies.Values.ToList();

            bool IsGlobalHero(FsmGameObject variable) =>
                variable != null && hero && variable.Value == hero && globals.Any(global => ReferenceEquals(global, variable));

            FsmGameObject GetCopy(FsmGameObject global) {
                if (!copies.TryGetValue(global, out var copy)) {
                    copies[global] = copy = new FsmGameObject(global);
                }

                return copy;
            }
        }

        /// <summary>
        /// Add the alert ranges that the FSM found and then moved out of the entity, like Massive Moss Charger does with
        /// the range it waits in under the ground. Depending on when we first saw the entity, they are no longer children.
        /// </summary>
        public void FindMovedRanges() {
            foreach (var variable in _objectVariables) {
                if (variable.Value is AlertRange range && range && !AlertRanges.Contains(range)) {
                    AlertRanges = AlertRanges.Append(range).ToArray();
                }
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
