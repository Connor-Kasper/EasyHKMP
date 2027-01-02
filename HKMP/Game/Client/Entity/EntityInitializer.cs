// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Room;
using Hkmp.Game.Client.Entity.Action;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity; 

/// <summary>
/// Class that manages initializing client-side entities to ensure they have correct references within FSM actions
/// to game objects (such as child objects).
/// </summary>
internal static class EntityInitializer {
    /// <summary>
    /// Array of state names that indicates that it is a initializing state.
    /// </summary>
    private static readonly string[] InitStateNames = {
        "init",
        "initiate",
        "initialise",
        "initialize",
        "dormant",
        "pause",
        "init pause",
        "deparents",
        "opened" // For battle gates
    };

    /// <summary>
    /// Array of types that should be removed from client-side enemies so it doesn't interfere with remote behaviour.
    /// </summary>
    private static readonly Type[] ToRemoveTypes = {
        typeof(Walker),
        typeof(Rigidbody2D),
        typeof(BigCentipede),
        // Spins its object through the Rigidbody2D that is removed above, and threw an exception each time the copy
        // became active, such as every dung ball of Dung Defender for the other players
        typeof(SpinSelfSimple)
    };

    /// <summary>
    /// Array of types of actions that should be skipped during initialization. 
    /// </summary>
    private static readonly Type[] ToSkipTypes = {
        typeof(Tk2dPlayAnimation),
        typeof(ActivateAllChildren),
        typeof(SetCollider), // TODO: test whether this has effects on other entities during host transfer (this was added for battle gates)
        // Sounds come from the player that simulates the entity. Played here too, the battle cries of Xero, Gorb, Markoth
        // and Galien were heard twice, and the corpses of Broken Vessel and Lost Kin made their sound when entering the room
        typeof(AudioPlay),
        typeof(AudioPlaySimple),
        typeof(AudioPlayerOneShot),
        typeof(AudioPlayerOneShotSingle),
        typeof(AudioPlayRandom),
        typeof(AudioPlayInState)
    };

    /// <summary>
    /// Array of types of actions that are also skipped if we take the entity over from another player. The FSMs that these
    /// events are for already got them when the fight started. Grimm, for example, starts his whole fight over with his, and
    /// has his full health again.
    /// </summary>
    private static readonly Type[] ToSkipTypesTakeOver = {
        typeof(SendEventByName),
        typeof(SendEventByNameV2),
        typeof(SendHealthManagerDeathEvent)
    };

    /// <summary>
    /// Whether an action turns on the waves of a trial in the Colosseum, which happens once when the room loads. A player who
    /// takes over the arena never had them on, so nothing came out of the cages anymore and the trial never ended.
    /// </summary>
    private static bool IsPreparingWaves(FsmStateAction action) =>
        action is ActivateAllChildren && action.Fsm is { Name: "Battle Control" } fsm &&
        fsm.GameObject.name.StartsWith("Colosseum Manager");

    /// <summary>
    /// Initialize the FSM of a client entity by finding initialize states and executing the actions in those states.
    /// </summary>
    /// <param name="fsm">The FSM to initialize.</param>
    /// <param name="isTakingOver">Whether we take the entity over from the player who simulated it until now.</param>
    public static void InitializeFsm(PlayMakerFSM fsm, bool isTakingOver = false) {
        // Create a list of states to initialize later
        var statesToInit = new List<FsmState>();
        // Keep track of the indices where the individual initialization states begin in our final list
        var indices = new int[InitStateNames.Length];

        CheckPreProcessFsm(fsm);

        // Go over each state in the FSM
        foreach (var state in fsm.FsmStates) {
            var stateName = state.Name.ToLower();
            var index = Array.IndexOf(InitStateNames, stateName);
            // Check if it is a "init" state
            if (index == -1) {
                continue;
            }

            // Then insert it at the correct index according to our tracked indices
            statesToInit.Insert(indices[index], state);
            // Increase all indices that come after, since we inserted something before
            for (var i = index; i < indices.Length; i++) {
                indices[i]++;
            }
        }

        // Now we can loop over the states in the same order as our "InitStateNames" array
        foreach (var state in statesToInit) {
            Logger.Debug($"Found initialization state: {state.Name}, executing actions");

            // Go over each action and try to execute it by applying empty data to it
            foreach (var action in state.Actions) {
                if (!action.Enabled) {
                    continue;
                }

                if (ToSkipTypes.Contains(action.GetType()) && !(isTakingOver && IsPreparingWaves(action))) {
                    continue;
                }

                if (isTakingOver && ToSkipTypesTakeOver.Contains(action.GetType())) {
                    continue;
                }

                if (!EntityFsmActions.SupportedActionTypes.Contains(action.GetType())) {
                    continue;
                }

                if (action.Fsm == null) {
                    Logger.Error($"FSM in action for state '{state.Name}', action '{action.GetType()}' is null");
                    continue;
                }

                // An object that is an entity itself is spawned by the player that simulates the room, and reaches the
                // others with its own spawn. Made here as well, it was one too many that nobody controls, such as a
                // second shield of Markoth
                if (action is CreateObject createObject && createObject.gameObject.Value != null &&
                    EntityRegistry.TryGetEntry(createObject.gameObject.Value, out _)) {
                    continue;
                }

                // The arena of a trial turns its reward on here and off again in a state that the copy never enters
                if (action is ActivateGameObject activate &&
                    activate.Fsm.GetOwnerDefaultTarget(activate.gameObject) is { } target && target &&
                    TrialSync.IsReward(target.transform)) {
                    continue;
                }

                // Nothing that an object does when the room loads is meant for our player. The reward of a trial takes away
                // their control for the moment when it is picked up, so they could not open the inventory in the Colosseum
                if (action is SendMessage message && HeroController.SilentInstance is { } hero && hero &&
                    message.Fsm.GetOwnerDefaultTarget(message.gameObject) == hero.gameObject) {
                    continue;
                }

                Logger.Debug($"  Executing action {action.GetType()} for initialization");

                // An event that this sends is not one of the game, so the objects that are held back don't get it later
                var wasIgnoring = MissedEvents.IsIgnoring;
                MissedEvents.IsIgnoring = true;
                try {
                    EntityFsmActions.ApplyNetworkDataFromAction(null, action);
                } finally {
                    MissedEvents.IsIgnoring = wasIgnoring;
                }
            }
        }

        // An FSM often stores its own object in a variable, such as "Self", in a state that the copy never enters, for
        // example the hammer of Galien plays its sounds there. Storing the owner changes nothing else, so do it for all
        // states
        foreach (var state in fsm.FsmStates) {
            foreach (var action in state.Actions) {
                if (action is GetOwner { Enabled: true } getOwner && getOwner.storeGameObject is { IsNone: false }) {
                    getOwner.storeGameObject.Value = fsm.gameObject;
                }

                // The same for a child that was only found in the game of the previous player. Without it, what summons the
                // Mantis Petras would turn itself off without letting go of its mantis
                if (isTakingOver && action is FindChild { Enabled: true } findChild &&
                    findChild.storeResult is { IsNone: false } storeResult && storeResult.Value == null) {
                    var target = fsm.Fsm.GetOwnerDefaultTarget(findChild.gameObject);
                    var child = target ? target.transform.Find(findChild.childName.Value) : null;
                    if (child) {
                        storeResult.Value = child.gameObject;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Remove all types that should be removed from a client-side entity object.
    /// </summary>
    /// <param name="gameObject">The game object on which to remove the types.</param>
    public static void RemoveClientTypes(GameObject gameObject) {
        foreach (var type in ToRemoveTypes) {
            var component = gameObject.GetComponent(type);
            if (component != null) {
                UnityEngine.Object.Destroy(component);
            }
        }
    }

    /// <summary>
    /// Check whether the given FSM needs to be pre-processed by doing a loop over all states and actions to see if
    /// any references to the FSM are missing, which causes issues if we want to hook or initialize the FSM.
    /// </summary>
    /// <param name="fsm">The PlayMaker FSM to check and potentially pre-process.</param>
    public static void CheckPreProcessFsm(PlayMakerFSM fsm) {
        foreach (var state in fsm.FsmStates) {
            if (state.Fsm == null) {
                Logger.Debug($"Reference to FSM in state '{state.Name}' was null, pre-processing FSM...");
                fsm.Preprocess();
                break;
            }

            var wasPreProcessed = false;
            foreach (var action in state.Actions) {
                if (action.Fsm == null) {
                    Logger.Debug($"Reference to FSM in action '{action.GetType()}' in state '{state.Name}' was null, pre-processing FSM...");
                    fsm.Preprocess();
                    wasPreProcessed = true;
                    break;
                }
            }

            if (wasPreProcessed) {
                break;
            }
        }
    }
}
