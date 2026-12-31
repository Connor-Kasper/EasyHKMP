// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Server;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui.Chat;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The client side of the mode Shared Health: keeps the local player's masks in sync with the server's shared pool,
/// leaves lifeblood masks private, refills the pool on bench rests and triggers death once when the pool empties.
/// Never writes a changed maxHealth into PlayerData.
/// </summary>
internal class HealthSync {
    /// <summary>
    /// Delay in seconds before re-checking HUD masks in case two health changes overlapped during a mask animation.
    /// </summary>
    private const float HudRecheckDelay = 0.35f;

    /// <summary>
    /// How long after sitting on a bench to clamp local MaxHealth refills to the pool maximum without sending a heal.
    /// </summary>
    private const float RestClampWindow = 0.5f;

    /// <summary>
    /// Minimum time in seconds after starting Die before checking whether the hero came back in the same scene.
    /// </summary>
    private const float MinDeathRecoveryTime = 0.5f;

    /// <summary>
    /// After this many seconds a death is over even if the player still cannot move, so that their next one counts again.
    /// </summary>
    private const float MaxDeathRecoveryTime = 15f;

    private static readonly MethodInfo FlashMethod = typeof(SpriteFlash).GetMethod(
        "flash",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
        null,
        [typeof(Color), typeof(float), typeof(float), typeof(float), typeof(float)],
        null
    );

    private static readonly MethodInfo FlashQuickMethod = typeof(SpriteFlash).GetMethod(
        "flashWhiteQuick",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
        null,
        Type.EmptyTypes,
        null
    );

    private readonly Action<RoomEvent> _send;

    /// <summary>
    /// Local health deltas not yet confirmed by the server, keyed by change ID.
    /// </summary>
    private readonly Dictionary<int, int> _unconfirmed = new();

    private float _lastSequence;
    private int _generation;
    private int _handledWipeGeneration;
    private int _handledRadiantWipe;
    private int _localDeathGeneration;
    private int _localDeathKey;
    private int _localRadiantKey;
    private int _pendingRestKey;
    private int _lastChangeId;
    private int _lastSentMax;
    private int _lastSentHealth;
    private int _knownHealth;
    private int _serverHealth;
    private int _poolMax;
    private bool _isShared;
    private bool _isDying;
    private bool _isApplyingDeath;
    private bool _isTransitioning;
    private bool _needsSceneSync;
    private bool _needsInfoOnScene;
    private bool _wasAtBench;
    private bool _wasJoni;
    private bool _pendingDeath;
    private bool _pendingDeathIsDream;
    private bool _needsApply;
    private bool _pendingDamageFlash;
    private float _dieTime;
    private float _justRestedUntil;
    private float? _hudRecheckTime;

    /// <summary>
    /// The ID of the local player.
    /// </summary>
    public ushort LocalId { get; set; }

    /// <summary>
    /// Whether Shared Health is currently active for this client.
    /// </summary>
    public bool IsShared => _isShared;

    public HealthSync(Action<RoomEvent> send) {
        _send = send;
    }

    public void RegisterHooks() {
        ResetState();

        On.HeroController.Die += OnHeroDie;
        On.HeroController.Respawn += OnHeroRespawn;
        On.HeroController.AddHealth += OnHeroAddHealth;
        On.HeroController.MaxHealth += OnHeroMaxHealth;
        On.GameManager.BeginSceneTransition += OnBeginSceneTransition;
        On.GameManager.FinishedEnteringScene += OnFinishedEnteringScene;
    }

    public void DeregisterHooks() {
        On.HeroController.Die -= OnHeroDie;
        On.HeroController.Respawn -= OnHeroRespawn;
        On.HeroController.AddHealth -= OnHeroAddHealth;
        On.HeroController.MaxHealth -= OnHeroMaxHealth;
        On.GameManager.BeginSceneTransition -= OnBeginSceneTransition;
        On.GameManager.FinishedEnteringScene -= OnFinishedEnteringScene;

        ResetState();
    }

    /// <summary>
    /// Called when the active Unity scene changes.
    /// </summary>
    public void OnLeaveRoom() {
        _needsSceneSync = true;
        _needsInfoOnScene = true;
        _hudRecheckTime = null;
    }

    private void ResetState() {
        _unconfirmed.Clear();
        _lastSequence = 0f;
        _generation = 0;
        _handledWipeGeneration = 0;
        _handledRadiantWipe = 0;
        _localDeathGeneration = 0;
        _localDeathKey = 0;
        _localRadiantKey = 0;
        _pendingRestKey = 0;
        _lastChangeId = 0;
        _lastSentMax = 0;
        _lastSentHealth = -1;
        _knownHealth = 0;
        _serverHealth = 0;
        _poolMax = 0;
        _isShared = false;
        _isDying = false;
        _isApplyingDeath = false;
        _isTransitioning = false;
        _needsSceneSync = true;
        _needsInfoOnScene = true;
        _wasAtBench = true;
        _wasJoni = false;
        _pendingDeath = false;
        _pendingDeathIsDream = false;
        _needsApply = false;
        _pendingDamageFlash = false;
        _dieTime = 0f;
        _justRestedUntil = 0f;
        _hudRecheckTime = null;
    }

    public void Update() {
        var gm = global::GameManager.UnsafeInstance;
        var hero = HeroController.SilentInstance;
        var data = PlayerData.instance;
        if (!gm || !hero || data == null) {
            return;
        }

        // In local co-op, wait until player 2 has copied player 1's base masks before reporting max health
        if (SecondCopy.IsOn && !CoopGuest.HasTakenStrength) {
            return;
        }

        var isWorldRunning = gm.gameState == GameState.PLAYING ||
                             gm.gameState == GameState.PAUSED && TimeController.GenericTimeScale > 0f;
        var inGameplay = isWorldRunning && !gm.IsInSceneTransition &&
                         !hero.cState.transitioning && !SceneUtil.IsNonGameplayScene(gm.sceneName);

        if (inGameplay && _isTransitioning && !gm.RespawningHero) {
            _isTransitioning = false;
        }

        // Dream deaths, Godhome exits and local co-op dream resets do not go through HeroController.Respawn
        if (_isDying && inGameplay && !gm.RespawningHero && !hero.cState.dead &&
            Time.unscaledTime - _dieTime > (hero.acceptingInput ? MinDeathRecoveryTime : MaxDeathRecoveryTime) &&
            data.health > 0) {
            _isDying = false;
            _needsSceneSync = true;
            _pendingDamageFlash = false;
        }

        if (_needsSceneSync && inGameplay && !_isDying && !gm.RespawningHero) {
            _needsSceneSync = false;
            _wasAtBench = data.atBench;
            if (_isShared) {
                _needsApply = true;
            }
        }

        if (!inGameplay || _isDying || _isTransitioning || gm.RespawningHero || hero.cState.dead ||
            data.permadeathMode == 2) {
            return;
        }

        // Report max health first so an increased max (such as a new mask) arrives before its heal delta
        var raisedFromPoolMax = SendMaxHealth(data);

        if (!_isShared) {
            _wasAtBench = data.atBench;
            return;
        }

        if (_pendingDeath) {
            if (_pendingDeathIsDream && !IsDreamZone(gm)) {
                _pendingDeath = false;
                _pendingDeathIsDream = false;
                _needsApply = true;
            } else {
                if (CanApplyDeath(hero, gm, data)) {
                    TriggerPoolDeath(hero, data);
                }

                return;
            }
        }

        if (_needsApply) {
            _needsApply = false;
            var flash = _pendingDamageFlash;
            _pendingDamageFlash = false;
            ApplyTarget(hero, data, flash);
        }

        var atBench = data.atBench;
        if (atBench && !_wasAtBench) {
            _wasAtBench = true;
            SendRest(data);
        } else {
            _wasAtBench = atBench;
        }

        if (_justRestedUntil > Time.unscaledTime && data.health > _knownHealth) {
            ApplyTarget(hero, data, false);
        }

        SendChange(hero, data, raisedFromPoolMax);

        if (_hudRecheckTime != null && Time.unscaledTime >= _hudRecheckTime) {
            _hudRecheckTime = null;
            RecheckHudMasks(data);
        }
    }

    /// <summary>
    /// Handle an authoritative shared health update from the server.
    /// </summary>
    public void ApplyState(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (values.Length < 9) {
            return;
        }

        var serverHealth = (int) values[0];
        var poolMax = (int) values[1];
        var sequence = values[2];
        var generation = (int) values[3];
        var wipeGeneration = (int) values[4];
        var cause = (int) values[5];
        var sourceId = (int) values[6];
        var realWipeGeneration = (int) values[7];
        var radiantWipe = (int) values[8];

        var confirmed = false;
        var confirmedLocalRadiant = false;
        if (sourceId == LocalId && roomEvent.Key != 0) {
            confirmed = _unconfirmed.Remove(roomEvent.Key);
            if (roomEvent.Key == _pendingRestKey) {
                _pendingRestKey = 0;
                confirmed = true;
            }

            if (roomEvent.Key == _localDeathKey) {
                _localDeathKey = 0;
                if (wipeGeneration < _localDeathGeneration) {
                    // Someone else healed before our lethal hit reached the server, so this generation did not wipe
                    _localDeathGeneration = 0;
                }
            }

            if (roomEvent.Key == _localRadiantKey) {
                _localRadiantKey = 0;
                confirmedLocalRadiant = true;
            }
        }

        // Messages can arrive in a different order; still apply if a late message confirmed our own change
        if (sequence <= _lastSequence) {
            if (confirmed && _isShared) {
                ApplyOrDefer(false);
            }

            return;
        }

        _lastSequence = sequence;

        if (serverHealth <= 0) {
            _isShared = false;
            _lastSentHealth = -1;
            _unconfirmed.Clear();
            _pendingRestKey = 0;
            _localDeathKey = 0;
            _localDeathGeneration = 0;
            _localRadiantKey = 0;
            _pendingDeath = false;
            _pendingDeathIsDream = false;
            _needsApply = false;
            _pendingDamageFlash = false;
            return;
        }

        var wasShared = _isShared;
        _isShared = true;
        _serverHealth = serverHealth;
        _poolMax = System.Math.Max(1, poolMax);

        if (!wasShared) {
            _generation = generation;
            _handledWipeGeneration = wipeGeneration;
            _handledRadiantWipe = radiantWipe;
            _unconfirmed.Clear();
            _pendingRestKey = 0;
            _localDeathKey = 0;
            _localDeathGeneration = 0;
            _localRadiantKey = 0;
            _pendingDeath = false;
            _pendingDeathIsDream = false;
            ApplyOrDefer(false);
            return;
        }

        if (generation > _generation) {
            _generation = generation;
            _unconfirmed.Clear();
            _pendingRestKey = 0;
        }

        var gm = global::GameManager.UnsafeInstance;
        var hasPoolWipe = wipeGeneration > _handledWipeGeneration;
        var hasRadiantWipe = radiantWipe > _handledRadiantWipe;

        if (hasPoolWipe || hasRadiantWipe) {
            var oldHandledWipe = _handledWipeGeneration;
            if (hasPoolWipe) {
                _handledWipeGeneration = wipeGeneration;
            }

            if (hasRadiantWipe) {
                _handledRadiantWipe = radiantWipe;
            }

            var hasRealWipe = hasPoolWipe && realWipeGeneration > oldHandledWipe;
            var inDream = IsDreamZone(gm);
            var shouldDieFromPool = hasRealWipe || hasPoolWipe && inDream;
            var shouldDieFromRadiant = hasRadiantWipe && IsGodhomeFight(gm) && !confirmedLocalRadiant;

            var relevantWipeGen = inDream ? wipeGeneration : realWipeGeneration;
            var alreadyDiedPool = _isDying || _localDeathGeneration > 0 && _localDeathGeneration == relevantWipeGen;
            if (hasPoolWipe && _localDeathGeneration > 0 && wipeGeneration >= _localDeathGeneration) {
                _localDeathGeneration = 0;
                _localDeathKey = 0;
            }

            var alreadyDiedRadiant = _isDying || _localRadiantKey != 0;
            if (hasRadiantWipe) {
                _localRadiantKey = 0;
            }

            if (shouldDieFromPool && !alreadyDiedPool || shouldDieFromRadiant && !alreadyDiedRadiant) {
                var wasRealPending = _pendingDeath && !_pendingDeathIsDream;
                _pendingDeath = true;
                _pendingDeathIsDream = !wasRealPending && !hasRealWipe;
                _needsApply = true;
                _pendingDamageFlash = false;

                var hero = HeroController.SilentInstance;
                var data = PlayerData.instance;
                if (CanApplyDeath(hero, gm, data)) {
                    TriggerPoolDeath(hero, data);
                }

                return;
            }

            if (hasPoolWipe) {
                ApplyOrDefer(false);
                return;
            }
        }

        // Something can have changed in this frame before this packet was handled
        if (CanSyncNow(out var currentHero, out var currentData)) {
            SendChange(currentHero, currentData);
        }

        var isPoolDamage = cause == SharedHealth.CauseDamage && sourceId != LocalId;
        ApplyOrDefer(isPoolDamage);
    }

    private static bool IsGodhome(global::GameManager gm) =>
        gm && gm.GetCurrentMapZone() == "GODS_GLORY";

    private static bool IsDreamZone(global::GameManager gm) =>
        gm && gm.GetCurrentMapZone() is "DREAM_WORLD" or "GODS_GLORY";

    private static bool IsGodhomeFight(global::GameManager gm) =>
        IsGodhome(gm) && BossSceneController.Instance;

    private static bool IsRadiantFight() =>
        BossSceneController.Instance && BossSceneController.Instance.BossLevel == 2;

    private static int GetReportedMaxHealth(PlayerData data) {
        if (data.equippedCharm_27) {
            return System.Math.Max(1, data.maxHealthBase + (data.equippedCharm_23 ? 2 : 0));
        }

        return System.Math.Max(1, data.CurrentMaxHealth);
    }

    private bool SendMaxHealth(PlayerData data) {
        var isJoni = data.equippedCharm_27;
        var maxHealth = GetReportedMaxHealth(data);
        var health = isJoni && data.health > 0 ? maxHealth : System.Math.Max(0, data.health);

        if (_wasJoni != isJoni) {
            _wasJoni = isJoni;
            _knownHealth = System.Math.Max(0, data.health);
            if (!isJoni && _isShared) {
                // Unequipping Joni's Blessing refills masks on the bench; sync to the pool instead of healing it
                _needsApply = true;
            }
        }

        var needsSend = _lastSentMax == 0 || maxHealth != _lastSentMax ||
                        !_isShared && (_needsInfoOnScene || health != _lastSentHealth);
        if (!needsSend) {
            return false;
        }

        var raisedFromPoolMax = _lastSentMax > 0 && _poolMax > 0 && _lastSentMax <= _poolMax && maxHealth > _lastSentMax;

        // Lowering max health (such as unequipping Fragile Heart) also clamps local health; adjust _knownHealth so
        // that clamp is not sent as damage
        if (_lastSentMax > 0 && maxHealth < _lastSentMax && _knownHealth > maxHealth) {
            _knownHealth = maxHealth;
        }

        _lastSentMax = maxHealth;
        _lastSentHealth = health;
        _needsInfoOnScene = false;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.HealthInfo,
            Key = ++_lastChangeId,
            Values = [maxHealth, health]
        });

        return raisedFromPoolMax;
    }

    private void SendRest(PlayerData data) {
        var id = ++_lastChangeId;
        _pendingRestKey = id;
        _justRestedUntil = Time.unscaledTime + RestClampWindow;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.HealthRest,
            Key = id,
            Values = [_generation]
        });

        // Fill locally up to the pool maximum without sending a separate heal delta
        var max = System.Math.Max(1, data.CurrentMaxHealth);
        var target = _poolMax > 0 ? System.Math.Min(_poolMax, max) : data.health;
        if (data.health != target) {
            SetLocalHealth(data, target, false);
        } else {
            _knownHealth = target;
        }
    }

    private int SendChange(HeroController hero, PlayerData data, bool allowAbovePoolMax = false) {
        if (!_isShared || !hero || data == null) {
            return 0;
        }

        var health = System.Math.Max(0, data.health);
        var isJoni = data.equippedCharm_27;
        if (isJoni != _wasJoni) {
            _wasJoni = isJoni;
            _knownHealth = health;
            if (!isJoni) {
                _needsApply = true;
            }

            return 0;
        }

        if (isJoni && health > 0) {
            // With Joni's Blessing, non-lethal hits only drain private lifeblood
            _knownHealth = health;
            return 0;
        }

        if (!allowAbovePoolMax && _poolMax > 0 && health > _poolMax) {
            // Masks above the maximum of the pool are not damage when they go, such as when a friend with fewer masks joins
            var previousKnown = System.Math.Min(_knownHealth, _poolMax);
            health = _poolMax;
            SetLocalHealth(data, health, false, hero);
            _knownHealth = previousKnown;
        }

        int delta;
        if (isJoni && health <= 0) {
            if (_knownHealth <= 0) {
                return 0;
            }

            delta = -SharedHealth.MaxAllowedHealth;
            _knownHealth = 0;
        } else {
            if (health == _knownHealth) {
                return 0;
            }

            delta = health - _knownHealth;
            if (delta < 0 && IsRadiantFight()) {
                _knownHealth = health;
                return 0;
            }

            _knownHealth = health;
        }

        var deathKind = IsDreamZone(global::GameManager.UnsafeInstance)
            ? SharedHealth.DeathDream
            : SharedHealth.DeathNormal;
        var id = ++_lastChangeId;
        _unconfirmed[id] = delta;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.HealthChange,
            Key = id,
            Values = [delta, _generation, deathKind, GetReportedMaxHealth(data)]
        });

        return id;
    }

    private int SendRadiantWipe(PlayerData data) {
        _knownHealth = 0;
        var id = ++_lastChangeId;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.HealthChange,
            Key = id,
            Values = [0, _generation, SharedHealth.DeathRadiant, GetReportedMaxHealth(data)]
        });

        return id;
    }

    private void ApplyOrDefer(bool playDamageFlash) {
        if (playDamageFlash) {
            _pendingDamageFlash = true;
        }

        if (CanSyncNow(out var hero, out var data) && !_pendingDeath) {
            var flash = _pendingDamageFlash;
            _pendingDamageFlash = false;
            _needsApply = false;
            ApplyTarget(hero, data, flash);
        } else {
            _needsApply = true;
        }
    }

    private void ApplyTarget(HeroController hero, PlayerData data, bool playDamageFlash) {
        var max = System.Math.Min(_poolMax, System.Math.Max(1, data.CurrentMaxHealth));
        var target = _pendingRestKey != 0
            ? max
            : System.Math.Max(1, System.Math.Min(max, _serverHealth + _unconfirmed.Values.Sum()));

        if (target != data.health) {
            SetLocalHealth(data, target, playDamageFlash && target < data.health, hero);
        } else {
            _knownHealth = target;
        }
    }

    private void SetLocalHealth(PlayerData data, int target, bool playDamageFlash, HeroController hero = null) {
        var oldHealth = data.health;
        _knownHealth = target;
        data.health = target;

        if (target == oldHealth) {
            return;
        }

        var decreased = target < oldHealth;
        UpdateHud(decreased, data);
        _hudRecheckTime = Time.unscaledTime + HudRecheckDelay;

        if (playDamageFlash && decreased) {
            PlayDamageFeedback(hero ? hero : HeroController.SilentInstance);
        }
    }

    private bool CanSyncNow(out HeroController hero, out PlayerData data) {
        hero = HeroController.SilentInstance;
        data = PlayerData.instance;
        var gm = global::GameManager.UnsafeInstance;
        if (!gm || !hero || data == null || _isDying || _pendingDeath || _isTransitioning || _needsSceneSync ||
            gm.RespawningHero || hero.cState.dead || hero.cState.transitioning || data.permadeathMode == 2) {
            return false;
        }

        var isWorldRunning = gm.gameState == GameState.PLAYING ||
                             gm.gameState == GameState.PAUSED && TimeController.GenericTimeScale > 0f;
        return isWorldRunning && !gm.IsInSceneTransition && !SceneUtil.IsNonGameplayScene(gm.sceneName);
    }

    private static bool CanApplyDeath(HeroController hero, global::GameManager gm, PlayerData data) {
        if (!hero || !gm || data == null || gm.gameState != GameState.PLAYING ||
            gm.IsInSceneTransition || gm.RespawningHero || SceneUtil.IsNonGameplayScene(gm.sceneName)) {
            return false;
        }

        var state = hero.cState;
        if (state.dead || state.transitioning || state.hazardDeath || state.hazardRespawning ||
            data.permadeathMode == 2) {
            return false;
        }

        // Wait out in-room cutscenes, shops, dialogue and menus so nothing gets stuck, unless sitting on a bench
        if (hero.controlReqlinquished && !data.atBench) {
            return false;
        }

        return !ChatBox.IsInventoryOpen() && !ChatBox.IsGodHomeMenuOpen();
    }

    private void TriggerPoolDeath(HeroController hero, PlayerData data) {
        Logger.Info("Shared health pool is empty, dying");

        _pendingDeath = false;
        _pendingDeathIsDream = false;
        _pendingDamageFlash = false;
        _isDying = true;
        _dieTime = Time.unscaledTime;
        _knownHealth = 0;
        data.health = 0;
        if (data.atBench) {
            data.atBench = false;
            foreach (var fsm in Object.FindObjectsOfType<PlayMakerFSM>()) {
                if (fsm.FsmName == "Bench Control" && fsm.ActiveStateName == "Resting") {
                    fsm.enabled = false;
                }
            }
        }

        UpdateHud(true, data);

        _isApplyingDeath = true;
        try {
            // The method is private, so it is started by its name
            hero.StartCoroutine("Die");
        } finally {
            _isApplyingDeath = false;
        }
    }

    private IEnumerator OnHeroDie(On.HeroController.orig_Die orig, HeroController self) {
        if (!_isApplyingDeath && !_isDying) {
            var data = PlayerData.instance;
            var gm = global::GameManager.UnsafeInstance;
            var pendingApplies = _pendingDeath && (!_pendingDeathIsDream || IsDreamZone(gm));

            if (_isShared && !pendingApplies) {
                if (IsRadiantFight()) {
                    if (data != null && data.health <= 0) {
                        _localRadiantKey = SendRadiantWipe(data);
                    }
                } else if (data != null) {
                    var sentKey = SendChange(self, data);
                    if (data.health <= 0) {
                        _localDeathGeneration = _generation;
                        _localDeathKey = sentKey != 0 ? sentKey : _lastChangeId;
                    }
                }
            }

            _isDying = true;
            _dieTime = Time.unscaledTime;
            _pendingDeath = false;
            _pendingDeathIsDream = false;
        }

        return orig(self);
    }

    private void OnHeroAddHealth(On.HeroController.orig_AddHealth orig, HeroController self, int amount) {
        if (_isShared && _poolMax > 0 && PlayerData.instance is { } data && amount > 0) {
            amount = System.Math.Min(amount, System.Math.Max(0, _poolMax - data.health));
            if (amount <= 0) {
                return;
            }
        }

        orig(self, amount);
    }

    private void OnHeroMaxHealth(On.HeroController.orig_MaxHealth orig, HeroController self) {
        orig(self);

        if (_isShared && !_isDying && !_pendingDeath && PlayerData.instance is { } data &&
            (_justRestedUntil > Time.unscaledTime || data.atBench && _wasAtBench)) {
            ApplyTarget(self, data, false);
        }
    }

    private IEnumerator OnHeroRespawn(On.HeroController.orig_Respawn orig, HeroController self) {
        var respawn = orig(self);
        while (respawn.MoveNext()) {
            yield return respawn.Current;
        }

        _isDying = false;
        _isTransitioning = false;
        _needsSceneSync = true;
        _pendingDamageFlash = false;
    }

    private void OnBeginSceneTransition(
        On.GameManager.orig_BeginSceneTransition orig,
        global::GameManager self,
        global::GameManager.SceneLoadInfo info
    ) {
        if (_isShared && CanSyncNow(out var hero, out var data)) {
            SendChange(hero, data);
        }

        _isTransitioning = true;
        _needsSceneSync = true;

        orig(self, info);
    }

    private void OnFinishedEnteringScene(On.GameManager.orig_FinishedEnteringScene orig, global::GameManager self) {
        orig(self);

        _isTransitioning = false;
        _needsSceneSync = true;
    }

    /// <summary>
    /// Update only the mask FSMs on the HUD and Fury of the Fallen, without broadcasting HERO DAMAGED globally
    /// (which would cancel Focus and lose soul, or trigger charm/dialogue side effects).
    /// </summary>
    private void UpdateHud(bool decreased, PlayerData data) {
        var eventName = decreased ? "HERO DAMAGED" : "HERO HEALED";
        var health = data.health;
        var skipHiveblood = decreased && data.equippedCharm_29;

        var cameras = GameCameras.instance;
        if (cameras && cameras.hudCanvas) {
            foreach (var fsm in cameras.hudCanvas.GetComponentsInChildren<PlayMakerFSM>(true)) {
                if (!fsm || fsm.FsmName != "health_display") {
                    continue;
                }

                if (decreased) {
                    var number = fsm.FsmVariables.FindFsmInt("Health Number");
                    if (number != null && number.Value > health &&
                        (skipHiveblood || _poolMax > 0 && number.Value > _poolMax)) {
                        if (fsm.ActiveStateName != "Empty") {
                            fsm.SetState("Empty");
                        }

                        continue;
                    }
                }

                fsm.SendEvent(eventName);
            }
        }

        var hero = HeroController.SilentInstance;
        var charmEffects = hero ? hero.gameObject.FindGameObjectInChildren("Charm Effects") : null;
        var fury = charmEffects ? FSMUtility.LocateFSM(charmEffects, "Fury") : null;
        if (fury) {
            fury.SendEvent(eventName);
        }
    }

    /// <summary>
    /// Fix any HUD mask that missed an event while playing a break or refill animation.
    /// </summary>
    private void RecheckHudMasks(PlayerData data) {
        var cameras = GameCameras.instance;
        if (!cameras || !cameras.hudCanvas) {
            return;
        }

        var health = data.health;
        var skipHiveblood = data.equippedCharm_29;
        foreach (var fsm in cameras.hudCanvas.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (!fsm || fsm.FsmName != "health_display") {
                continue;
            }

            var number = fsm.FsmVariables.FindFsmInt("Health Number");
            if (number == null) {
                continue;
            }

            if (health < number.Value && fsm.ActiveStateName == "Idle") {
                if (skipHiveblood || _poolMax > 0 && number.Value > _poolMax) {
                    fsm.SetState("Empty");
                } else {
                    fsm.SendEvent("HERO DAMAGED");
                }
            } else if (health >= number.Value && fsm.ActiveStateName == "Empty") {
                fsm.SendEvent("HERO HEALED");
            }
        }
    }

    /// <summary>
    /// Show a short flash and sound when another player drains the shared pool, without knockback, invincibility or
    /// losing soul.
    /// </summary>
    private static void PlayDamageFeedback(HeroController hero) {
        if (SecondCopy.IsOn || !hero) {
            return;
        }

        try {
            var spriteFlash = hero.GetComponent<SpriteFlash>();
            if (spriteFlash) {
                if (FlashMethod != null) {
                    FlashMethod.Invoke(spriteFlash, [new Color(1f, 0.35f, 0.35f), 0.7f, 0.02f, 0.04f, 0.14f]);
                } else if (FlashQuickMethod != null) {
                    FlashQuickMethod.Invoke(spriteFlash, null);
                }
            }
        } catch (Exception e) {
            Logger.Warn($"Could not flash hero for shared health damage: {e.Message}");
        }

        try {
            var heroAudio = hero.GetComponent<HeroAudioController>();
            var clip = heroAudio && heroAudio.takeHit ? heroAudio.takeHit.clip : null;
            if (clip) {
                var audioObject = AudioUtil.GetAudioSourceObject(hero.gameObject);
                var audioSource = audioObject.GetComponent<AudioSource>();
                audioSource.clip = clip;
                audioSource.volume = 0.45f;
                audioSource.Play();
                Object.Destroy(audioObject, clip.length + 0.5f);
            }
        } catch (Exception e) {
            Logger.Warn($"Could not play sound for shared health damage: {e.Message}");
        }
    }
}
