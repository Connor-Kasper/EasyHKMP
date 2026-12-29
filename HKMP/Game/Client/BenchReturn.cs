// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using GlobalEnums;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client;

/// <summary>
/// Brings the local player back to their last bench if they are stuck. It is what the game does after a death, but without
/// losing geo or leaving a shade.
/// </summary>
internal static class BenchReturn {
    /// <summary>
    /// How long the game can take to leave the pause menu, in seconds.
    /// </summary>
    private const float MaxPauseTime = 5f;

    /// <summary>
    /// How long going to the bench can take before it can be tried again, in seconds.
    /// </summary>
    private const float MaxTime = 20f;

    /// <summary>
    /// When the player last went to their bench, or null if they are there already.
    /// </summary>
    private static float? _startTime;

    /// <summary>
    /// Leave the pause menu if it is open and go to the last bench.
    /// </summary>
    /// <returns>Null if it worked, and otherwise what to tell the player.</returns>
    public static string Start() {
        var gm = global::GameManager.instance;
        if (!gm || !HeroController.instance || SceneUtil.IsNonGameplayScene(gm.sceneName)) {
            return "This only works in the game.";
        }

        if (_startTime != null && Time.unscaledTime - _startTime < MaxTime) {
            return "You are already on your way to your bench.";
        }

        if (gm.IsInSceneTransition) {
            return "The next room is still loading.";
        }

        _startTime = Time.unscaledTime;
        MonoBehaviourUtil.Instance.StartCoroutine(LeavePauseMenu());
        return null;
    }

    private static IEnumerator LeavePauseMenu() {
        var gm = global::GameManager.instance;
        if (gm.IsGamePaused()) {
            UIManager.instance.TogglePauseGame();

            var end = Time.unscaledTime + MaxPauseTime;
            while (gm && gm.gameState == GameState.PAUSED && Time.unscaledTime < end) {
                yield return null;
            }

            // The time only runs again a moment later
            yield return new WaitForSecondsRealtime(0.3f);
        }

        var hc = HeroController.instance;
        if (!gm || !hc || hc.cState.dead || gm.RespawningHero) {
            // The game brings the player back already
            _startTime = null;
            yield break;
        }

        if (BossSceneController.Instance) {
            // The fights of Godhome have their own way out, which also takes off the bindings. Nothing is lost there
            Logger.Info($"Stuck in the fight in {gm.sceneName}, leaving it");
            // The method is private, so it is started by its name
            hc.StartCoroutine("Die");
            _startTime = null;
            yield break;
        }

        Go();

        // The hero can have lost control in the place where they were stuck. At a bench it comes back when they get up
        while (gm && gm.RespawningHero && Time.unscaledTime - _startTime < MaxTime) {
            yield return null;
        }

        yield return new WaitForSecondsRealtime(3f);

        if (hc && hc.controlReqlinquished && !PlayerData.instance.atBench && gm.gameState == GameState.PLAYING &&
            !hc.cState.transitioning) {
            Logger.Info("Giving control back after going to the bench");
            hc.RegainControl();
            hc.StartAnimationControl();
        }

        _startTime = null;
    }

    /// <summary>
    /// Go to the last bench right away.
    /// </summary>
    public static void Go() {
        var gm = global::GameManager.instance;
        var hc = HeroController.instance;
        Logger.Info($"Going from {gm.sceneName}, {hc.transform.position} to the bench in {PlayerData.instance.respawnScene}");

        // Something that moves can carry the hero, and would take them away with it when the scene goes
        if (hc.transform.parent) {
            hc.transform.SetParent(null);
            Object.DontDestroyOnLoad(hc.gameObject);
        }

        gm.ReadyForRespawn(false);
    }
}
