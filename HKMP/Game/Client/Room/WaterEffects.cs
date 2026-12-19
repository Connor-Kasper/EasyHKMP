// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Animation;
using Hkmp.Util;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The splashes of players that jump into water, climb out of it or hit it with their nail. The game always makes these at
/// the local player, so for other players the same actions are done with their object instead.
/// </summary>
internal static class WaterEffects {
    /// <summary>
    /// The name of the FSM that makes the splashes when water is hit.
    /// </summary>
    private const string NailFsmName = "Nail Splashes";

    /// <summary>
    /// The name of the FSM of water that players swim in.
    /// </summary>
    private const string SurfaceFsmName = "Surface Water Region";

    /// <summary>
    /// The name of the FSM variable that contains the player.
    /// </summary>
    private const string HeroVariable = "Hero";

    /// <summary>
    /// How long and how often water drips from a player that leaves the water, which are the values from the game.
    /// </summary>
    private const float DripDuration = 0.4f;
    private const float DripInterval = 0.025f;

    /// <summary>
    /// For each FSM, the states that make effects at the player.
    /// </summary>
    private static readonly Dictionary<string, string[]> States = new() {
        ["Spa Region"] = ["Enter", "Splash In Big", "Leave"],
        ["Waterwalk Region"] = ["Enter", "Leave"],
        [SurfaceFsmName] = ["Splash In Norm", "Splash In Big", "Splash Out effects"],
        [NailFsmName] = ["Slash Left", "Slash Right", "Slash Up"]
    };

    public static void RegisterHooks() {
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerEnter2D += OnTriggerEnter;
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerStay2D += OnTriggerStay;
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerExit2D += OnTriggerExit;
    }

    public static void DeregisterHooks() {
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerEnter2D -= OnTriggerEnter;
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerStay2D -= OnTriggerStay;
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.DoTriggerExit2D -= OnTriggerExit;
    }

    /// <summary>
    /// Whether the FSM makes effects that other players should see.
    /// </summary>
    public static bool IsWater(PlayMakerFSM fsm) => States.ContainsKey(fsm.FsmName);

    /// <summary>
    /// Get the states of the given FSM that make effects at the player.
    /// </summary>
    public static IEnumerable<string> GetStates(PlayMakerFSM fsm) => States[fsm.FsmName];

    /// <summary>
    /// Do not let the nail of another player make a splash at our player. That player tells us about the splash instead.
    /// </summary>
    public static void IgnoreRemoteNails(PlayMakerFSM fsm) {
        if (fsm.FsmName != NailFsmName) {
            return;
        }

        // After the first action, which makes the water itself move
        fsm.InsertMethod("Check Direction", 1, () => {
            var damager = fsm.FsmVariables.GetFsmGameObject("Damager").Value;
            if (damager && damager.GetComponentInParent<RemoteNail>()) {
                fsm.SendEvent("FINISHED");
            }
        });
    }

    /// <summary>
    /// Show the effects of a state at another player.
    /// </summary>
    public static void Play(PlayMakerFSM fsm, string stateName, GameObject player) {
        if (!IsWater(fsm) || !GetStates(fsm).Contains(stateName)) {
            return;
        }

        var state = fsm.GetState(stateName);
        if (state == null) {
            return;
        }

        // The object that the last spawn action made, which the actions after it change
        FsmGameObject splash = null;

        foreach (var action in state.Actions.Where(action => action.Enabled)) {
            switch (action) {
                case SpawnObjectFromGlobalPool spawn:
                    var dripper = spawn.gameObject.Value ? spawn.gameObject.Value.GetComponent<Dripper>() : null;
                    if (dripper) {
                        // The game attaches this one to the local player
                        MonoBehaviourUtil.Instance.StartCoroutine(Drip(dripper.spatterPrefab, player));
                    } else if (RunAt(state, spawn, spawn.spawnPoint, player)) {
                        splash = spawn.storeObject;
                    }

                    break;
                case FlingObjectsFromGlobalPool fling:
                    RunAt(state, fling, fling.spawnPoint, player);
                    break;
                case AudioPlayerOneShotSingle audio:
                    RunAt(state, audio, audio.spawnPoint, player);
                    break;
                case AudioPlayerOneShot audio:
                    RunAt(state, audio, audio.spawnPoint, player);
                    break;
                // These two get the height of the water
                case GetPosition { everyFrame: false } get when get.gameObject.OwnerOption == OwnerDefaultOption.UseOwner:
                    Run(state, get);
                    break;
                case FloatAdd { everyFrame: false } add:
                    Run(state, add);
                    break;
                case SetPosition set when IsObject(set.gameObject, splash):
                    Run(state, set);
                    break;
                case SetScale set when IsObject(set.gameObject, splash):
                    Run(state, set);
                    break;
                case Tk2dSpriteSetColor set when IsObject(set.gameObject, splash):
                    Run(state, set);
                    break;
            }
        }
    }

    /// <summary>
    /// Run an action of the local player as if the given player did it.
    /// </summary>
    /// <returns>Whether the action is about the player.</returns>
    private static bool RunAt(FsmState state, FsmStateAction action, FsmGameObject spawnPoint, GameObject player) {
        if (spawnPoint is not { Name: HeroVariable }) {
            return false;
        }

        // Some FSMs have their own variable for the player, but others share one with the whole game
        var hero = spawnPoint.Value;
        spawnPoint.Value = player;
        try {
            Run(state, action);
        } finally {
            spawnPoint.Value = hero;
        }

        return true;
    }

    private static void Run(FsmState state, FsmStateAction action) {
        action.Init(state);
        action.OnEnter();
    }

    private static bool IsObject(FsmOwnerDefault owner, FsmGameObject variable) =>
        variable != null && owner.OwnerOption == OwnerDefaultOption.SpecifyGameObject &&
        !string.IsNullOrEmpty(variable.Name) && owner.GameObject.Name == variable.Name;

    /// <summary>
    /// Let water drip from a player. The same as Dripper, which can only follow the local player.
    /// </summary>
    private static IEnumerator Drip(GameObject spatterPrefab, GameObject player) {
        var wait = new WaitForSeconds(DripInterval);
        for (var elapsed = 0f; elapsed <= DripDuration; elapsed += DripInterval) {
            yield return wait;

            if (!player || !player.activeInHierarchy || !spatterPrefab) {
                yield break;
            }

            FlingUtils.SpawnAndFling(new FlingUtils.Config {
                Prefab = spatterPrefab,
                AmountMin = 1,
                AmountMax = 1,
                SpeedMin = 0f,
                SpeedMax = 1f,
                AngleMin = 90f,
                AngleMax = 90f,
                OriginVariationX = 0.5f,
                OriginVariationY = 0.8f
            }, player.transform, new Vector3(0f, -0.5f, 0.01f));
        }
    }

    /// <summary>
    /// Whether water to swim in should ignore a collider. It puts the local player at the surface without checking who
    /// entered the water, so it may not react to the objects of other players.
    /// </summary>
    private static bool IsIgnored(Trigger2dEvent action, Collider2D collider) {
        if (action.Fsm.Name != SurfaceFsmName || !collider) {
            return false;
        }

        var hero = HeroController.SilentInstance;
        return hero && !collider.transform.IsChildOf(hero.transform);
    }

    private static void OnTriggerEnter(
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.orig_DoTriggerEnter2D orig,
        Trigger2dEvent self,
        Collider2D collider
    ) {
        if (!IsIgnored(self, collider)) {
            orig(self, collider);
        }
    }

    private static void OnTriggerStay(
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.orig_DoTriggerStay2D orig,
        Trigger2dEvent self,
        Collider2D collider
    ) {
        if (!IsIgnored(self, collider)) {
            orig(self, collider);
        }
    }

    private static void OnTriggerExit(
        On.HutongGames.PlayMaker.Actions.Trigger2dEvent.orig_DoTriggerExit2D orig,
        Trigger2dEvent self,
        Collider2D collider
    ) {
        if (!IsIgnored(self, collider)) {
            orig(self, collider);
        }
    }
}
