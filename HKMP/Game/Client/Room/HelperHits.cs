// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Animation;
using Hkmp.Game.Client.Entity;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using Modding;
using UnityEngine;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Sends the hits of the local player on shared enemies, so they count and show on every screen. This is done for the
/// nail, nail arts and spells, and for the helpers that come with charms, such as Grimmchild, of which other players have
/// no copy. The copies that we show of the attacks of other players do not hit shared enemies themselves: they are where
/// that player was a moment ago, so with some lag they would miss a moving enemy that the player hit on their own screen,
/// or hit it twice.
/// </summary>
internal class HelperHits {
    /// <summary>
    /// The start of the names of the helpers and of what they throw.
    /// </summary>
    private static readonly string[] HelperNames = ["Grimmball", "Weaverling", "Knight Hatchling", "Orbit Shield"];

    /// <summary>
    /// The most damage that one hit of a helper can do.
    /// </summary>
    private const int MaxDamage = 200;

    /// <summary>
    /// Whether a hit of another player that was sent is being applied right now.
    /// </summary>
    private bool _isApplying;

    private readonly Action<RoomEvent> _send;
    private readonly EntityManager _entityManager;
    private readonly Func<ushort, GameObject> _getPlayerObject;

    public HelperHits(Action<RoomEvent> send, EntityManager entityManager, Func<ushort, GameObject> getPlayerObject) {
        _send = send;
        _entityManager = entityManager;
        _getPlayerObject = getPlayerObject;
    }

    public void RegisterHooks() {
        On.HealthManager.Hit += OnHit;
        On.SetHP.OnEnter += OnSetHealth;
    }

    public void DeregisterHooks() {
        On.HealthManager.Hit -= OnHit;
        On.SetHP.OnEnter -= OnSetHealth;
    }

    /// <summary>
    /// Whether a hit comes from a helper of the local player.
    /// </summary>
    private static bool IsFromHelper(GameObject source) {
        for (var transform = source ? source.transform : null; transform; transform = transform.parent) {
            var name = transform.name;
            if (HelperNames.Any(helperName => name.StartsWith(helperName, StringComparison.Ordinal))) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a hit comes from the nail, a nail art or a spell of the local player. Our copies of the attacks of other
    /// players are marked with <see cref="RemoteNail"/>.
    /// </summary>
    private static bool IsOwnAttack(GameObject source, AttackTypes attackType) {
        if (!source || source.GetComponentInParent<RemoteNail>()) {
            return false;
        }

        // Spells and the beams of Grubberfly's Elegy fly by themselves, the other attacks are part of the player
        return source.transform.root.CompareTag("Player") ||
               attackType is AttackTypes.Spell or AttackTypes.NailBeam && !source.GetComponentInParent<HealthManager>();
    }

    private void OnHit(On.HealthManager.orig_Hit orig, HealthManager self, HitInstance hit) {
        if (_isApplying) {
            orig(self, hit);
            return;
        }

        var isShared = _entityManager.TryGetId(self.gameObject, out var id);
        if (isShared && hit.Source && hit.Source.GetComponentInParent<RemoteNail>()) {
            // That player sends the hits that they see
            return;
        }

        var isHelper = IsFromHelper(hit.Source);
        var isOwn = isShared && (isHelper || IsOwnAttack(hit.Source, hit.AttackType)) && IsHitTaken(self, hit);

        // This shows the hit here. The health comes from the player that simulates the enemy
        orig(self, hit);

        // Every hit that the enemy takes here is sent. The tries of the game in each frame while an attack touches the enemy
        // are already ignored by it after the first hit, and spells with several parts can hit it more than once at a time
        if (!isOwn) {
            return;
        }

        _send.Invoke(new RoomEvent {
            Type = RoomEventType.HelperHit,
            Key = id,
            Values = [
                hit.DamageDealt, (float) hit.AttackType, hit.Multiplier, hit.Direction, hit.MagnitudeMultiplier,
                hit.IgnoreInvulnerable ? 1 : 0
            ]
        });
    }

    /// <summary>
    /// Whether the enemy reacts to a hit, and does not ignore it because it was just hit or is dead. Like the game, a hit
    /// without damage is ignored.
    /// </summary>
    private static bool IsHitTaken(HealthManager healthManager, HitInstance hit) =>
        hit.DamageDealt > 0 && !healthManager.GetIsDead() &&
        ReflectionHelper.GetField<HealthManager, float>(healthManager, "evasionByHitRemaining") <= 0f;

    /// <summary>
    /// Callback method for when an FSM sets the health of an enemy, which is how Weaverlings and Dreamshield hurt it.
    /// </summary>
    private void OnSetHealth(On.SetHP.orig_OnEnter orig, SetHP self) {
        var enemy = IsFromHelper(self.Fsm.GameObject) ? self.Fsm.GetOwnerDefaultTarget(self.target) : null;
        var healthManager = enemy ? enemy.GetComponent<HealthManager>() : null;
        var damage = healthManager ? healthManager.hp - self.hp.Value : 0;
        if (damage > 0) {
            // The FSM uses the same variable afterwards to check whether the enemy is dead
            self.hp.Value = healthManager.hp - BossHealth.GetLoss(healthManager, damage);
        }

        orig(self);

        if (damage > 0) {
            Send(healthManager, damage);
        }
    }

    /// <summary>
    /// Send that a helper hit an enemy, if another player simulates it.
    /// </summary>
    /// <param name="healthManager">The health manager of our copy of the enemy.</param>
    /// <param name="values">The damage, followed by the details of the hit if it is a normal one.</param>
    private void Send(HealthManager healthManager, params float[] values) {
        if (_entityManager.TryGetIdOfCopy(healthManager.gameObject, out var id)) {
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.HelperHit,
                Key = id,
                Values = values
            });
        }
    }

    /// <summary>
    /// Let another player hit an enemy. If we simulate it, this hurts it. If we have a copy, this shows the hit on it.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        var enemy = values.Length == 1
            ? _entityManager.GetSimulated((ushort) roomEvent.Key)
            : _entityManager.GetActive((ushort) roomEvent.Key);
        var healthManager = enemy ? enemy.GetComponent<HealthManager>() : null;
        var playerObject = _getPlayerObject.Invoke(roomEvent.PlayerId);
        if (!healthManager || !playerObject || healthManager.GetIsDead() || values.Length is not (1 or 6)) {
            return;
        }

        var damage = Mathf.Clamp((int) values[0], 0, MaxDamage);
        if (values.Length == 1) {
            // Some enemies wake up from this
            FSMUtility.SendEventToGameObject(enemy, "TOOK DAMAGE");
            healthManager.ApplyExtraDamage(damage);
            return;
        }

        // The attacks of the player are inside the object that is marked as theirs, so we do not get soul or recoil for the
        // hit, and the effects appear between them and the enemy
        RemoteNail.Get(playerObject);
        var attacks = playerObject.FindGameObjectInChildren("Attacks");

        // On our copy, the health comes from the player that simulates the enemy, which may already include this hit
        var isCopy = !_entityManager.GetSimulated((ushort) roomEvent.Key);
        var health = healthManager.hp;

        // That player only sends hits that the enemy did not ignore on their screen. Hits that arrive close together because
        // of lag should not be ignored here. Afterwards the enemy ignores the hits of the local player only as long as it did
        // before, because of their own last hit, and not because of this one
        var evasion = ReflectionHelper.GetField<HealthManager, float>(healthManager, "evasionByHitRemaining");
        ReflectionHelper.SetField(healthManager, "evasionByHitRemaining", 0f);

        _isApplying = true;
        RemoteNail.IsExactDamage = true;
        try {
            healthManager.Hit(new HitInstance {
                Source = attacks ? attacks : RemoteNail.Get(playerObject).gameObject,
                AttackType = (AttackTypes) (int) values[1],
                DamageDealt = damage,
                Multiplier = values[2],
                Direction = values[3],
                MagnitudeMultiplier = values[4],
                IgnoreInvulnerable = values[5] > 0
            });
        } finally {
            _isApplying = false;
            RemoteNail.IsExactDamage = false;
            ReflectionHelper.SetField(healthManager, "evasionByHitRemaining", evasion);
        }

        if (isCopy && !healthManager.GetIsDead()) {
            healthManager.hp = health;
        }
    }
}
