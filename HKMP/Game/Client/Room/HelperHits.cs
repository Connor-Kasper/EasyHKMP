// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Animation;
using Hkmp.Game.Client.Entity;
using Hkmp.Networking.Packet.Data;
using UnityEngine;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Lets the helpers that come with charms, such as Grimmchild, hurt enemies that another player simulates. Other players
/// do not have a copy of these helpers, unlike of nail swings and spells, so their hits are sent.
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

    private void OnHit(On.HealthManager.orig_Hit orig, HealthManager self, HitInstance hit) {
        // This shows the hit here. The health comes from the player that simulates the enemy
        orig(self, hit);

        if (hit.DamageDealt > 0 && IsFromHelper(hit.Source)) {
            Send(
                self,
                hit.DamageDealt, (float) hit.AttackType, hit.Multiplier, hit.Direction, hit.MagnitudeMultiplier,
                hit.IgnoreInvulnerable ? 1 : 0
            );
        }
    }

    /// <summary>
    /// Callback method for when an FSM sets the health of an enemy, which is how Weaverlings and Dreamshield hurt it.
    /// </summary>
    private void OnSetHealth(On.SetHP.orig_OnEnter orig, SetHP self) {
        var enemy = IsFromHelper(self.Fsm.GameObject) ? self.Fsm.GetOwnerDefaultTarget(self.target) : null;
        var healthManager = enemy ? enemy.GetComponent<HealthManager>() : null;
        var damage = healthManager ? healthManager.hp - self.hp.Value : 0;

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
    /// Let the helper of another player hit an enemy that we simulate.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        var enemy = _entityManager.GetSimulated((ushort) roomEvent.Key);
        var healthManager = enemy ? enemy.GetComponent<HealthManager>() : null;
        var playerObject = _getPlayerObject.Invoke(roomEvent.PlayerId);
        if (!healthManager || !playerObject || healthManager.GetIsDead()) {
            return;
        }

        var values = roomEvent.Values;
        var damage = Mathf.Clamp((int) values[0], 0, MaxDamage);
        if (values.Length == 1) {
            // Some enemies wake up from this
            FSMUtility.SendEventToGameObject(enemy, "TOOK DAMAGE");
            healthManager.ApplyExtraDamage(damage);
            return;
        }

        healthManager.Hit(new HitInstance {
            // Marks the hit as one of that player, so we do not get soul for it
            Source = RemoteNail.Get(playerObject).gameObject,
            AttackType = (AttackTypes) (int) values[1],
            DamageDealt = damage,
            Multiplier = values[2],
            Direction = values[3],
            MagnitudeMultiplier = values[4],
            IgnoreInvulnerable = values[5] > 0
        });
    }
}
