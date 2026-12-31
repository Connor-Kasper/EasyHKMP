// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Save;
using Hkmp.Ui;
using Hkmp.Util;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using InvokeMethod = Hkmp.Util.InvokeMethod;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Randomizer;

/// <summary>
/// Puts the items of a randomized world into the objects that the game has for them. An object keeps its look, the way it is
/// picked up and how the game stores that it was taken. Only the part that gives the item is replaced. This also works while
/// nobody is connected, for a host who plays on in their world alone.
/// </summary>
internal static class RandomPickups {
    private const string MenuScene = "Menu_Title";

    /// <summary>
    /// The FSM of items on the ground: the state that starts to give the item, and the one that comes after giving it, with
    /// the sound and the knight getting up.
    /// </summary>
    private const string ShinyFsm = "Shiny Control";
    private const string ShinyGiveState = "Charm?";
    private const string ShinyDoneState = "Flash";

    /// <summary>
    /// The FSMs of mask shards and vessel fragments: the state in which the knight takes it, and the one that gives it with
    /// a picture of how many there are, after which the player can move again.
    /// </summary>
    private static readonly string[] ShardFsms = ["Heart Container Control", "Vessel Fragment Control"];
    private const string ShardTakeState = "Get";
    private const string ShardGiveState = "UI";

    /// <summary>
    /// Isma's Tear is the only one of its kind: an object without a stored state, which looks whether the player has the
    /// ability. The tear itself is another object that does the same.
    /// </summary>
    private const string TearObject = "Shiny Item Acid";
    private const string TearPicture = "Acid Tear";
    private const string TearFsm = "Control";
    private const string TearGiveState = "UI Msg";
    private const string TearDoneState = "Finish";
    private const string TearCheckFsm = "FSM";
    private const string TearCheckState = "Check";
    private static readonly PersistentItemKey TearKey = new() { Id = TearObject, SceneName = "Waterways_13" };

    /// <summary>
    /// Places that are hard to leave without the ability that they have in the normal game.
    /// </summary>
    private static readonly Dictionary<string, string> ExitAbilities = new() {
        [RandomizerData.GetPlace("Shiny Item Stand", "Fungus2_14")] = "hasWalljump",
        [RandomizerData.GetPlace("Shiny Item", "Fungus1_04")] = "hasDash",
        [RandomizerData.GetPlace(RandomizerLogic.MadeUpPrefix + "hasSuperDash", "Mines_31")] = "hasSuperDash",
        [RandomizerData.GetPlace(RandomizerLogic.MadeUpPrefix + "hasDoubleJump", "Abyss_21")] = "hasDoubleJump",
        [RandomizerData.GetPlace(RandomizerLogic.MadeUpPrefix + "quakeLevel 1", "Ruins1_24")] = "quakeLevel"
    };

    /// <summary>
    /// Which item lies where in the world that is being played, or null if it is not randomized.
    /// </summary>
    public static RandomizerData Data { get; private set; }

    /// <summary>
    /// Gives an item to the local player and shares it, while they play in the world of a host. Otherwise null.
    /// </summary>
    public static Func<PersistentItemKey, string, bool> TakeInSharedWorld { get; set; }

    /// <summary>
    /// Register the hooks, which stay for as long as the game runs.
    /// </summary>
    public static void Initialize() {
        On.PlayMakerFSM.OnEnable += (orig, self) => {
            orig(self);
            Patch(self);
        };
        RandomGivers.Initialize();
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, scene) => {
            if (scene.name == MenuScene) {
                Data = null;
            }
        };
    }

    /// <summary>
    /// Set which item lies where when a world is loaded or joined.
    /// </summary>
    /// <param name="data">The items, or null if the world is not randomized.</param>
    public static void Set(RandomizerData data) {
        Data = data is { IsValid: true } ? data : null;
        if (Data == null) {
            return;
        }

        RandomGivers.Settle();
        Logger.Info($"Randomized world with seed {Data.Seed}, {Data.Placements.Count} places");

        // The host is already in the first room when the server tells what is in it
        foreach (var fsm in Object.FindObjectsOfType<PlayMakerFSM>(true)) {
            Patch(fsm);
        }
    }

    /// <summary>
    /// Change the FSM of an object if it is one of the places. Does nothing if it was already changed.
    /// </summary>
    private static void Patch(PlayMakerFSM fsm) {
        if (Data == null) {
            return;
        }

        try {
            RandomGivers.Patch(fsm);
        } catch (Exception e) {
            Logger.Error($"Could not change {fsm.gameObject.name} for a random item:\n{e}");
        }

        var isShiny = fsm.FsmName == ShinyFsm;
        var isTear = fsm.gameObject.name is TearObject or TearPicture;
        if (!isShiny && !isTear && !ShardFsms.Contains(fsm.FsmName)) {
            return;
        }

        try {
            if (isTear) {
                PatchTear(fsm);
                return;
            }

            var item = fsm.GetComponent<PersistentBoolItem>();
            if (!item) {
                return;
            }

            var key = PersistentItemKey.Of(item);
            if (!Data.TryGet(key.Id, key.SceneName, out var name)) {
                return;
            }

            if (isShiny ? PatchShiny(fsm, key, name) : PatchShard(fsm, key, name)) {
                Logger.Info($"Put {name} into {key}");
            }
        } catch (Exception e) {
            Logger.Error($"Could not put a random item into {fsm.gameObject.name}:\n{e}");
        }
    }

    /// <summary>
    /// Change an item on the ground.
    /// </summary>
    /// <returns>Whether it was changed now.</returns>
    private static bool PatchShiny(PlayMakerFSM fsm, PersistentItemKey key, string name) {
        var giveState = fsm.GetState(ShinyGiveState);
        var doneState = fsm.GetState(ShinyDoneState);
        if (giveState == null || doneState == null) {
            Logger.Error($"The object {key} is different than expected, it stays as it is");
            return false;
        }

        if (giveState.Actions.Any(action => action is InvokeMethod)) {
            return false;
        }

        // The object removes itself when the player already has this. It would do that with the item that is not in it anymore
        if (fsm.FsmVariables.FindFsmString("PD Bool Name") is { } boolName) {
            boolName.Value = "";
        }

        if (fsm.FsmVariables.FindFsmBool("Charm") is { } isCharm) {
            isCharm.Value = false;
        }

        ReplaceState(giveState, () => Take(fsm, key, name), doneState);
        return true;
    }

    /// <summary>
    /// Change a mask shard or a vessel fragment. Those that hold what they always do are changed too, so that all places work
    /// in the same way.
    /// </summary>
    /// <returns>Whether it was changed now.</returns>
    private static bool PatchShard(PlayMakerFSM fsm, PersistentItemKey key, string name) {
        var takeState = fsm.GetState(ShardTakeState);
        var giveState = fsm.GetState(ShardGiveState);
        if (takeState == null || giveState == null) {
            Logger.Error($"The object {key} is different than expected, it stays as it is");
            return false;
        }

        if (giveState.Actions.Any(action => action is InvokeMethod)) {
            return false;
        }

        // This would show a mask shard or vessel fragment in the inventory of a player who has none
        foreach (var action in takeState.Actions) {
            if (action is SetPlayerDataBool { boolName.Value: "heartPieceCollected" or "vesselFragmentCollected" }) {
                action.Enabled = false;
            }
        }

        ReplaceState(giveState, () => {
            try {
                Take(fsm, key, name);
            } finally {
                // The picture that is not shown would do this
                PlayerData.instance.SetBool("isInvincible", false);
                var hero = HeroController.instance;
                hero.GetComponent<Rigidbody2D>().gravityScale = hero.DEFAULT_GRAVITY;
                hero.RegainControl();
                hero.StartAnimationControl();
            }
        }, null);
        return true;
    }

    /// <summary>
    /// Change Isma's Tear, so it is there until it was taken, no matter whether the player can swim in acid.
    /// </summary>
    private static void PatchTear(PlayMakerFSM fsm) {
        if (!Data.TryGet(TearKey.Id, TearKey.SceneName, out var name)) {
            return;
        }

        var checkState = fsm.FsmName == TearCheckFsm ? fsm.GetState(TearCheckState) : null;
        if (checkState != null) {
            ReplaceState(checkState, () => {
                if (SceneData.instance.FindMyState(new PersistentBoolData {
                    id = TearKey.Id,
                    sceneName = TearKey.SceneName
                }) is { activated: true }) {
                    fsm.gameObject.SetActive(false);
                }
            }, null);
            return;
        }

        var giveState = fsm.FsmName == TearFsm ? fsm.GetState(TearGiveState) : null;
        var doneState = fsm.GetState(TearDoneState);
        if (giveState == null || doneState == null || giveState.Actions.Any(action => action is InvokeMethod)) {
            return;
        }

        ReplaceState(giveState, () => Take(fsm, TearKey, name), doneState);
        Logger.Info($"Put {name} into {TearKey}");
    }

    /// <summary>
    /// Replace everything that a state does.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="method">What it does instead.</param>
    /// <param name="nextState">The state after it, or null to stay in this one.</param>
    public static void ReplaceState(FsmState state, Action method, FsmState nextState) {
        state.Transitions = nextState == null ? [] : [
            new FsmTransition { FsmEvent = FsmEvent.Finished, ToState = nextState.Name, ToFsmState = nextState }
        ];
        state.Actions = [new InvokeMethod(method)];
        state.Actions[0].Init(state);
    }

    /// <summary>
    /// The local player takes a randomized object.
    /// </summary>
    /// <param name="fsm">The object, or null if the place is not an object of its own.</param>
    /// <param name="key">The place.</param>
    /// <param name="name">The item that is there.</param>
    public static void Take(PlayMakerFSM fsm, PersistentItemKey key, string name) {
        try {
            // When the player leaves or saves, the game stores what this says. The object itself only sets it a while later, so
            // someone who quits in between would find the item again
            if (fsm && fsm.FsmVariables.FindFsmBool("Activated") is { } isActivated) {
                isActivated.Value = true;
            }

            if (TakeInSharedWorld != null) {
                if (!TakeInSharedWorld.Invoke(key, name)) {
                    return;
                }
            } else {
                // The same moment for both, so the item can not be there again after the player got it
                SceneData.instance.SaveMyState(new PersistentBoolData {
                    id = key.Id,
                    sceneName = key.SceneName,
                    activated = true
                });
                ItemSync.GiveItem(name);
            }
        } catch (Exception e) {
            Logger.Error($"Could not give {name} from {key}:\n{e}");
            return;
        }

        Logger.Info($"Took {name} from {key}");
        RandomGivers.OpenGates();
        var value = ItemSync.GetCurrentValue(name);
        UiManager.ItemPopups?.Add(ItemIcons.Get(name, value), ItemSync.GetName(name, value), "Picked up");

        if (ExitAbilities.TryGetValue(RandomizerData.GetPlace(key.Id, key.SceneName), out var ability) &&
            !(ability.EndsWith("Level")
                ? PlayerData.instance.GetIntInternal(ability) > 0
                : PlayerData.instance.GetBoolInternal(ability))) {
            UiManager.InternalChatBox?.AddMessage(
                "Can't get out of here? \"I'm Stuck\" in the pause menu brings you back to your bench."
            );
        }
    }
}
