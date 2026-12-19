// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Animation.Effects;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Room;
using Hkmp.Util;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Animation;

/// <summary>
/// Remembers how hard the nail of another player hits. The nail swings that we show for other players are copies of our
/// own, so without this, enemies would take the damage of our nail instead of theirs.
/// </summary>
internal class RemoteNail : MonoBehaviour {
    /// <summary>
    /// The number of bits that are used to send the damage.
    /// </summary>
    private const int Bits = 10;

    /// <summary>
    /// The FSM that nail arts have to calculate their damage, and how much stronger Fury of the Fallen makes them.
    /// </summary>
    private const string NailArtFsm = "nailart_damage";
    private const float FuryMultiplier = 1.75f;

    /// <summary>
    /// Whether attacks of other players go through the enemies in our game, because every player has their own enemies.
    /// </summary>
    public static bool IgnoreHits { get; set; }

    /// <summary>
    /// Whether attacks of other players go through the given enemy, because it only exists in our game.
    /// </summary>
    private static bool IsIgnoredBy(GameObject enemy) =>
        (IgnoreHits || OwnBosses.IsOn) && enemy && !ShadeSync.IsShade(enemy) &&
        (IgnoreHits || OwnBosses.IsOwnBoss(enemy));

    /// <summary>
    /// Whether an attack of another player is hitting an enemy right now.
    /// </summary>
    private static bool _isRemoteHit;

    /// <summary>
    /// The damage of a nail swing of the player, including charms, or 0 if it is not known yet.
    /// </summary>
    private int _damage;

    /// <summary>
    /// The damage on which the nail arts of the player are based, or 0 if it is not known yet. Unlike nail swings, they do
    /// not get stronger with the charm Strength.
    /// </summary>
    private int _nailArtDamage;

    /// <summary>
    /// Register the hooks for hits by other players.
    /// </summary>
    public static void RegisterHooks() {
        On.HealthManager.Hit += OnHit;
        On.SpellFluke.DoDamage += OnFlukeDamage;
        On.DamageEffectTicker.Update += OnCloudUpdate;
        On.HeroController.SoulGain += OnSoulGain;
        On.HeroController.RecoilLeft += OnRecoilLeft;
        On.HeroController.RecoilRight += OnRecoilRight;
        On.HeroController.RecoilDown += OnRecoilDown;
        On.TinkEffect.OnTriggerEnter2D += OnTink;
        IL.TinkEffect.OnTriggerEnter2D += UseRemotePosition;
    }

    /// <summary>
    /// Deregister the hooks for hits by other players.
    /// </summary>
    public static void DeregisterHooks() {
        On.HealthManager.Hit -= OnHit;
        On.SpellFluke.DoDamage -= OnFlukeDamage;
        On.DamageEffectTicker.Update -= OnCloudUpdate;
        On.HeroController.SoulGain -= OnSoulGain;
        On.HeroController.RecoilLeft -= OnRecoilLeft;
        On.HeroController.RecoilRight -= OnRecoilRight;
        On.HeroController.RecoilDown -= OnRecoilDown;
        On.TinkEffect.OnTriggerEnter2D -= OnTink;
        IL.TinkEffect.OnTriggerEnter2D -= UseRemotePosition;
    }

    /// <summary>
    /// Whether an attack with the nail is a nail art instead of a swing.
    /// </summary>
    private static bool IsNailArt(IAnimationEffect effect) => effect is not SlashBase;

    /// <summary>
    /// Add the damage of our nail for the given effect to its effect info.
    /// </summary>
    public static bool[] AddDamage(bool[] effectInfo, IAnimationEffect effect) {
        effectInfo ??= [];

        var length = effectInfo.Length;
        var damage = Mathf.Clamp(IsNailArt(effect) ? GetLocalNailArtDamage() : GetLocalDamage(), 0, (1 << Bits) - 1);

        Array.Resize(ref effectInfo, length + Bits);
        for (var i = 0; i < Bits; i++) {
            effectInfo[length + i] = (damage & (1 << i)) != 0;
        }

        return effectInfo;
    }

    /// <summary>
    /// Mark an attack that is not attached to the object of the player as an attack of that player.
    /// </summary>
    public static void Mark(GameObject attack, GameObject playerObject) {
        attack.AddComponent<RemoteNail>()._damage = Get(playerObject)._damage;
    }

    /// <summary>
    /// Get the component for the given player, and add it if the player does not have it yet. This also marks all attacks
    /// that are attached to the player.
    /// </summary>
    public static RemoteNail Get(GameObject playerObject) {
        // Some attacks are attached to the container of the player object
        var container = playerObject.transform.parent ? playerObject.transform.parent.gameObject : playerObject;
        var remoteNail = container.GetComponent<RemoteNail>();
        return remoteNail ? remoteNail : container.AddComponent<RemoteNail>();
    }

    /// <summary>
    /// Store the damage in the info of the given effect for the given player, and return the effect info without it.
    /// </summary>
    public static bool[] TakeDamage(GameObject playerObject, bool[] effectInfo, IAnimationEffect effect) {
        if (effectInfo == null || effectInfo.Length < Bits) {
            return effectInfo;
        }

        var length = effectInfo.Length - Bits;
        var damage = 0;
        for (var i = 0; i < Bits; i++) {
            if (effectInfo[length + i]) {
                damage |= 1 << i;
            }
        }

        var remoteNail = Get(playerObject);
        if (IsNailArt(effect)) {
            remoteNail._nailArtDamage = damage;
        } else {
            remoteNail._damage = damage;
        }

        Array.Resize(ref effectInfo, length);
        return effectInfo;
    }

    /// <summary>
    /// Get the damage of our own nail swings, including charms.
    /// </summary>
    private static int GetLocalDamage() {
        var hero = HeroController.instance;
        if (!hero) {
            return 0;
        }

        var slash = hero.transform.Find("Attacks/Slash");
        var fsm = slash ? slash.gameObject.LocateMyFSM("damages_enemy") : null;
        if (!fsm) {
            return PlayerData.instance.GetInt(nameof(PlayerData.nailDamage));
        }

        var variables = fsm.FsmVariables;
        return Mathf.RoundToInt(
            variables.GetFsmInt("damageDealt").Value * variables.GetFsmFloat("Multiplier").Value
        );
    }

    /// <summary>
    /// Get the damage on which our own nail arts are based, which the game calculates when they start.
    /// </summary>
    private static int GetLocalNailArtDamage() {
        var damage = PlayerData.instance.GetInt(nameof(PlayerData.nailDamage));
        if (BossSequenceController.BoundNail) {
            damage = Mathf.Min(damage, BossSequenceController.BoundNailDamage);
        }

        var hero = HeroController.instance;
        var greatSlash = hero ? hero.transform.Find("Attacks/Great Slash") : null;
        var fsm = greatSlash ? greatSlash.gameObject.LocateMyFSM(NailArtFsm) : null;
        var hasFury = fsm && fsm.FsmVariables.GetFsmBool("Fury").Value;
        return hasFury ? Mathf.RoundToInt(damage * FuryMultiplier) : damage;
    }

    private static void OnHit(On.HealthManager.orig_Hit orig, HealthManager self, HitInstance hitInstance) {
        var remoteNail = hitInstance.Source ? hitInstance.Source.GetComponentInParent<RemoteNail>() : null;
        if (!remoteNail) {
            orig(self, hitInstance);
            return;
        }

        if (IsIgnoredBy(self.gameObject)) {
            return;
        }

        if (hitInstance.AttackType is AttackTypes.Nail or AttackTypes.NailBeam) {
            var isNailArt = hitInstance.Source.LocateMyFSM(NailArtFsm);
            var remoteDamage = isNailArt ? remoteNail._nailArtDamage : remoteNail._damage;
            var localDamage = isNailArt ? GetLocalNailArtDamage() : GetLocalDamage();
            if (remoteDamage > 0 && localDamage > 0) {
                hitInstance.DamageDealt = Mathf.Max(
                    1,
                    Mathf.RoundToInt(hitInstance.DamageDealt * (remoteDamage / (float) localDamage))
                );
            }
        }

        _isRemoteHit = true;
        try {
            orig(self, hitInstance);
        } finally {
            _isRemoteHit = false;
        }
    }

    /// <summary>
    /// Callback method for when a fluke hits an enemy, which does not use the normal method for hits.
    /// </summary>
    private static void OnFlukeDamage(
        On.SpellFluke.orig_DoDamage orig,
        SpellFluke self,
        GameObject obj,
        int upwardRecursionAmount,
        bool burst
    ) {
        if (!self.GetComponent<RemoteNail>() || !IsIgnoredBy(obj)) {
            orig(self, obj, upwardRecursionAmount, burst);
        }
    }

    /// <summary>
    /// Callback method for clouds that keep hurting the enemies in them, which do not use the normal method for hits.
    /// </summary>
    private static void OnCloudUpdate(On.DamageEffectTicker.orig_Update orig, DamageEffectTicker self) {
        if (!IgnoreHits && !OwnBosses.IsOn || !self.GetComponentInParent<RemoteNail>()) {
            orig(self);
            return;
        }

        var enemies = self.enemyList;
        var ignored = enemies.Where(IsIgnoredBy).ToList();
        enemies.RemoveAll(ignored.Contains);
        try {
            orig(self);
        } finally {
            // They stay in the list until they leave the cloud, like other enemies
            enemies.AddRange(ignored);
        }
    }

    private static void OnSoulGain(On.HeroController.orig_SoulGain orig, HeroController self) {
        if (!_isRemoteHit) {
            orig(self);
        }
    }

    private static void OnRecoilLeft(On.HeroController.orig_RecoilLeft orig, HeroController self) {
        if (!_isRemoteHit) {
            orig(self);
        }
    }

    private static void OnRecoilRight(On.HeroController.orig_RecoilRight orig, HeroController self) {
        if (!_isRemoteHit) {
            orig(self);
        }
    }

    private static void OnRecoilDown(On.HeroController.orig_RecoilDown orig, HeroController self) {
        if (!_isRemoteHit) {
            orig(self);
        }
    }

    /// <summary>
    /// Callback method for when a nail hits something hard, such as spikes. If it is the nail of another player, we should
    /// see the sparks, but our own player and camera should not react.
    /// </summary>
    private static void OnTink(On.TinkEffect.orig_OnTriggerEnter2D orig, TinkEffect self, Collider2D collision) {
        if (!collision.GetComponentInParent<RemoteNail>()) {
            orig(self, collision);
            return;
        }

        var cameras = RoomObjects.Get<GameCameras>(self, "gameCam");
        var nextTinkTime = RoomObjects.Get<float>(self, "nextTinkTime");

        RoomObjects.Set(self, "gameCam", null);
        _isRemoteHit = true;
        try {
            orig(self, collision);
        } finally {
            _isRemoteHit = false;
            RoomObjects.Set(self, "gameCam", cameras);
            // Otherwise our own nail would do nothing for a moment
            RoomObjects.Set(self, "nextTinkTime", nextTinkTime);
        }
    }

    /// <summary>
    /// IL hook that lets the sparks of another player appear at that player instead of at the local player.
    /// </summary>
    private static void UseRemotePosition(ILContext il) {
        try {
            var c = new ILCursor(il);

            // Vector3 position = HeroController.instance.transform.position;
            c.GotoNext(
                MoveType.After,
                i => i.MatchCall(typeof(HeroController), "get_instance"),
                i => i.MatchCallvirt(typeof(Component), "get_transform"),
                i => i.MatchCallvirt(typeof(Transform), "get_position")
            );

            c.Emit(OpCodes.Ldarg_1);
            c.EmitDelegate<Func<Vector3, Collider2D, Vector3>>((position, collision) => {
                var remoteNail = collision.GetComponentInParent<RemoteNail>();
                return remoteNail ? remoteNail.transform.position : position;
            });
        } catch (Exception e) {
            Logger.Error($"Could not change TinkEffect#OnTriggerEnter2D IL:\n{e}");
        }
    }
}
