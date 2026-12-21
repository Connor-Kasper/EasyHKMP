// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Animation.Effects;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Room;
using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Animation;

/// <summary>
/// Remembers how hard the nail and the spells of another player hit. The attacks that we show for other players are copies
/// of our own, so without this, enemies would take the damage of our nail and charms instead of theirs.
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
    /// The FSM with which most attacks hurt enemies, its variable for the damage, and the FSM that gives Thorns of Agony the
    /// damage of our own nail.
    /// </summary>
    private const string DamageFsm = "damages_enemy";
    private const string DamageVariable = "damageDealt";
    private const string ThornsFsm = "set_thorn_damage";

    /// <summary>
    /// The damage and the scale of the flukes of Flukenest, without and with Shaman Stone.
    /// </summary>
    private const int FlukeDamage = 4;
    private const int StrongFlukeDamage = 5;
    private static readonly Vector2 FlukeScale = new(0.7f, 0.9f);
    private static readonly Vector2 StrongFlukeScale = new(0.9f, 1.2f);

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
    /// Whether the hit of another player that is applied right now already has the damage of that player, because it was
    /// sent by them.
    /// </summary>
    public static bool IsExactDamage { get; set; }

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
    /// Whether the player has the charm Shaman Stone.
    /// </summary>
    private bool _hasShamanStone;

    /// <summary>
    /// Register the hooks for hits by other players.
    /// </summary>
    public static void RegisterHooks() {
        On.HealthManager.Hit += OnHit;
        On.SpellFluke.DoDamage += OnFlukeDamage;
        On.DamageEffectTicker.Update += OnCloudUpdate;
        On.HutongGames.PlayMaker.Actions.PlayerDataBoolTest.OnEnter += OnCharmTest;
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
        On.HutongGames.PlayMaker.Actions.PlayerDataBoolTest.OnEnter -= OnCharmTest;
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
        return AddDamage(effectInfo, IsNailArt(effect) ? GetLocalNailArtDamage() : GetLocalDamage());
    }

    /// <summary>
    /// Add the given damage to an effect info, which can be null.
    /// </summary>
    private static bool[] AddDamage(bool[] effectInfo, int damage) {
        effectInfo ??= [];

        var length = effectInfo.Length;
        damage = Mathf.Clamp(damage, 0, (1 << Bits) - 1);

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
        var remoteNail = attack.AddComponent<RemoteNail>();
        var player = Get(playerObject);
        remoteNail._damage = player._damage;
        remoteNail._hasShamanStone = player._hasShamanStone;
    }

    /// <summary>
    /// Get the effect info of our spells that only depend on Shaman Stone.
    /// </summary>
    public static bool[] GetSpellInfo() => [PlayerData.instance.GetBool(nameof(PlayerData.equippedCharm_19))];

    /// <summary>
    /// Store whether the given player casts a spell with Shaman Stone.
    /// </summary>
    public static void SetShamanStone(GameObject playerObject, bool hasShamanStone) =>
        Get(playerObject)._hasShamanStone = hasShamanStone;

    /// <summary>
    /// Store the effect info of a spell that only depends on Shaman Stone for the given player.
    /// </summary>
    public static void TakeSpellInfo(GameObject playerObject, bool[] effectInfo) =>
        SetShamanStone(playerObject, effectInfo is { Length: > 0 } && effectInfo[0]);

    /// <summary>
    /// Get the effect info with the damage of our Thorns of Agony.
    /// </summary>
    public static bool[] GetThornsInfo() =>
        AddDamage(null, PlayerData.instance.GetInt(nameof(PlayerData.nailDamage)));

    /// <summary>
    /// Get the effect info with the damage of our Sharp Shadow, which the game updates when the nail or charms change.
    /// </summary>
    public static bool[] GetSharpShadowInfo() {
        var hero = HeroController.instance;
        var sharpShadow = hero ? hero.transform.Find("Attacks/Sharp Shadow") : null;
        var fsm = sharpShadow ? sharpShadow.gameObject.LocateMyFSM(DamageFsm) : null;
        return AddDamage(null, fsm ? fsm.FsmVariables.GetFsmInt(DamageVariable).Value : 0);
    }

    /// <summary>
    /// Let a copy of Thorns of Agony or Sharp Shadow do the damage in the given effect info. This needs to happen before the
    /// copy becomes active.
    /// </summary>
    public static void SetDamage(GameObject attack, bool[] effectInfo) {
        var damage = effectInfo is { Length: Bits } ? ReadDamage(effectInfo, 0) : 0;
        if (damage == 0) {
            return;
        }

        foreach (var fsm in attack.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (fsm.FsmName == ThornsFsm) {
                fsm.enabled = false;
                Destroy(fsm);
            } else if (fsm.FsmName == DamageFsm) {
                fsm.FsmVariables.GetFsmInt(DamageVariable).Value = damage;
            }
        }
    }

    /// <summary>
    /// Give the flukes of another player the damage and size that they have for that player.
    /// </summary>
    public static void SetUpFluke(SpellFluke fluke, bool hasShamanStone) {
        RoomObjects.Set(fluke, "damage", hasShamanStone ? StrongFlukeDamage : FlukeDamage);

        var range = hasShamanStone ? StrongFlukeScale : FlukeScale;
        var scale = UnityEngine.Random.Range(range.x, range.y);
        fluke.transform.localScale = new Vector3(scale, scale, 0f);
    }

    /// <summary>
    /// Make sure that our nail does not bounce off an attack of another player, like it does not bounce off our own.
    /// </summary>
    public static void PreventBounce(GameObject attack) {
        foreach (var collider in attack.GetComponentsInChildren<Collider2D>(true)) {
            if (!collider.GetComponent<NonBouncer>()) {
                collider.gameObject.AddComponent<NonBouncer>();
            }
        }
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
        var damage = ReadDamage(effectInfo, length);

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
    /// Read the damage that starts at the given index of an effect info.
    /// </summary>
    private static int ReadDamage(bool[] effectInfo, int start) {
        var damage = 0;
        for (var i = 0; i < Bits; i++) {
            if (effectInfo[start + i]) {
                damage |= 1 << i;
            }
        }

        return damage;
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
        var fsm = slash ? slash.gameObject.LocateMyFSM(DamageFsm) : null;
        if (!fsm) {
            return PlayerData.instance.GetInt(nameof(PlayerData.nailDamage));
        }

        var variables = fsm.FsmVariables;
        return Mathf.RoundToInt(
            variables.GetFsmInt(DamageVariable).Value * variables.GetFsmFloat("Multiplier").Value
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

        if (hitInstance.AttackType is AttackTypes.Nail or AttackTypes.NailBeam && !IsExactDamage) {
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

    /// <summary>
    /// Callback method for when an FSM asks whether a charm is equipped. Spells do this for Shaman Stone to choose their
    /// damage, and for a spell of another player, the charms of that player count.
    /// </summary>
    private static void OnCharmTest(
        On.HutongGames.PlayMaker.Actions.PlayerDataBoolTest.orig_OnEnter orig,
        PlayerDataBoolTest self
    ) {
        var remoteNail = self.boolName.Value == nameof(PlayerData.equippedCharm_19) && self.Owner
            ? self.Owner.GetComponentInParent<RemoteNail>()
            : null;
        if (!remoteNail) {
            orig(self);
            return;
        }

        self.Fsm.Event(remoteNail._hasShamanStone ? self.isTrue : self.isFalse);
        self.Finish();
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
