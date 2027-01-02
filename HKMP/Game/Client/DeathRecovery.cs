// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using Hkmp.Util;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client;

/// <summary>
/// Makes sure that a death ends. The game brings the player back to a bench and only then makes them alive again, and if
/// something else takes them to another room or back out of the spikes in the meantime, it never does. They can walk around
/// then, but nothing can hurt them, and after a spell or spikes they can't move anymore, because the game does not give control
/// back to a dead player.
/// </summary>
internal class DeathRecovery {
    /// <summary>
    /// The seconds that the game needs at most from the death until it loads the room with the bench.
    /// </summary>
    private const float MaxDeathTime = 9f;

    /// <summary>
    /// The seconds after a death in a dream until the player is brought to their bench. The game shows more there.
    /// </summary>
    private const float MaxDreamDeathTime = 20f;

    /// <summary>
    /// The seconds that the player has to be able to move before something is repaired.
    /// </summary>
    private const float FreeTime = 1.5f;

    /// <summary>
    /// The layer of the player, which changes while they are dead.
    /// </summary>
    private const int PlayerLayer = (int) PhysLayers.PLAYER;

    /// <summary>
    /// The time in the game since the last death, or null if the player is alive again.
    /// </summary>
    private float? _deathTime;

    private float _freeTime;

    /// <summary>
    /// Register the hooks.
    /// </summary>
    public void RegisterHooks() {
        _deathTime = null;
        _freeTime = 0f;
        On.HeroController.Die += OnDie;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        On.HeroController.Die -= OnDie;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }

    private IEnumerator OnDie(On.HeroController.orig_Die orig, HeroController self) {
        _deathTime = 0f;
        _freeTime = 0f;

        return orig(self);
    }

    private void OnUpdate() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.UnsafeInstance;
        var data = PlayerData.instance;
        if (!hero || !gameManager || data == null || SceneUtil.IsNonGameplayScene(gameManager.sceneName)) {
            _deathTime = null;
            return;
        }

        // In Steel Soul mode, the file is over
        if (data.permadeathMode == 2) {
            return;
        }

        if (_deathTime == null && !hero.cState.dead) {
            return;
        }

        if (gameManager.gameState != GameState.PLAYING || gameManager.IsInSceneTransition || hero.cState.transitioning) {
            _freeTime = 0f;
            return;
        }

        // The time stands still while two players at one computer have paused the game
        _deathTime = (_deathTime ?? 0f) + Time.deltaTime;

        var isFree = hero.acceptingInput && !hero.controlReqlinquished && hero.hero_state != ActorStates.no_input &&
                     !hero.cState.hazardDeath && !hero.cState.hazardRespawning && hero.GetComponent<MeshRenderer>().enabled;
        _freeTime = isFree ? _freeTime + Time.deltaTime : 0f;

        // A player who moves while the game still brings them to the bench is alive again when they are there
        if (_freeTime > FreeTime && (!hero.cState.dead || _deathTime > MaxDeathTime)) {
            _deathTime = null;
            Revive(hero, data);
            return;
        }

        var isDead = hero.cState.dead || data.health <= 0;
        var isDream = gameManager.GetCurrentMapZone() is "DREAM_WORLD" or "GODS_GLORY";
        if (!isDead || isFree || _deathTime < (isDream ? MaxDreamDeathTime : MaxDeathTime)) {
            return;
        }

        Logger.Warn($"Still dead in {gameManager.sceneName}, going to the bench again");
        _deathTime = 0f;
        BenchReturn.Go();
    }

    /// <summary>
    /// Undo everything that makes the player different while they are dead.
    /// </summary>
    private static void Revive(HeroController hero, PlayerData data) {
        var repaired = new List<string>();

        if (hero.cState.dead) {
            hero.cState.dead = false;
            repaired.Add("dead");
        }

        if (data.isInvincible) {
            data.isInvincible = false;
            repaired.Add("invincible");
        }

        if (ReflectionHelper.GetField<HeroController, DamageMode>(hero, "damageMode") == DamageMode.NO_DAMAGE) {
            hero.SetDamageMode(DamageMode.FULL_DAMAGE);
            repaired.Add("no damage");
        }

        var body = hero.GetComponent<Rigidbody2D>();
        if (body.isKinematic) {
            body.isKinematic = false;
            hero.AffectedByGravity(true);
            repaired.Add("no gravity");
        }

        if (hero.gameObject.layer != PlayerLayer) {
            hero.gameObject.layer = PlayerLayer;
            repaired.Add("layer");
        }

        if (data.disablePause) {
            data.disablePause = false;
            repaired.Add("no pause");
        }

        if (data.health <= 0) {
            hero.MaxHealth();
            repaired.Add("no health");
        }

        if (repaired.Count > 0) {
            Logger.Warn($"The player was still dead while they could move, repaired: {string.Join(", ", repaired)}");
        }
    }
}
