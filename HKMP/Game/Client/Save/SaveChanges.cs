// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Linq;
using Hkmp.Util;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Class that handles incoming save changes that have an immediate effect in the current scene for the local player.
/// E.g. breakable walls that also break in another scene, tollgates that are being paid, stag station being bought.
/// </summary>
internal class SaveChanges {
    /// <summary>
    /// The name of the FSM of the large door at the end of King's Pass.
    /// </summary>
    public const string MainGateFsm = "Great Door";

    /// <summary>
    /// The path of that door's object in King's Pass, for finding it with GameObject.Find.
    /// </summary>
    public const string MainGatePath = "Hallownest_Main_Gate/Door";

    /// <summary>
    /// The state of the door's FSM in which the door is gone, and the state in which it breaks.
    /// </summary>
    public const string MainGateOpenState = "Activate";
    private const string MainGateBreakState = "Break";

    /// <summary>
    /// The name of the FSM of Cornifer, its state that decides what he says, and its variable with the name of the
    /// PlayerData entry of the map he sells.
    /// </summary>
    public const string CorniferFsm = "Conversation Control";
    private const string CorniferChoiceState = "Convo Choice";
    private const string CorniferMapVariable = "Got Map Bool";

    /// <summary>
    /// How far a player can be from that door to go through it when it breaks.
    /// </summary>
    private const float MainGateDistance = 8f;

    /// <summary>
    /// Whether the local player is close enough to the large door of King's Pass to go through it when it breaks.
    /// </summary>
    public static bool IsAtMainGate(GameObject door) {
        var hero = HeroController.SilentInstance;
        return hero && Mathf.Abs(hero.transform.position.x - door.transform.position.x) < MainGateDistance;
    }

    /// <summary>
    /// The event that opens the large door of King's Pass without bringing the local player to the next room.
    /// </summary>
    private const string MainGateOpenEvent = "HKMP MAIN GATE OPEN";

    /// <summary>
    /// Change the FSM of the large door of King's Pass for when another player breaks it. Each game counts the hits of
    /// all players, so it can also break in the game of a player who is not next to it. Its break state makes the screen
    /// black at once and stops the wind, for going to the next room. A player who is not next to it only sees it open,
    /// with its sound. Does nothing if the FSM was already changed.
    /// </summary>
    /// <param name="fsm">The FSM of the door.</param>
    /// <param name="isConnected">Whether the local player plays with others now.</param>
    public static void PatchMainGate(PlayMakerFSM fsm, System.Func<bool> isConnected) {
        var breakState = fsm.GetState(MainGateBreakState);
        if (breakState == null || breakState.Transitions.Any(t => t.EventName == MainGateOpenEvent)) {
            return;
        }

        var openEvent = FsmEvent.GetFsmEvent(MainGateOpenEvent);
        breakState.Transitions = breakState.Transitions.Append(new FsmTransition {
            FsmEvent = openEvent,
            ToState = MainGateOpenState,
            ToFsmState = fsm.GetState(MainGateOpenState)
        }).ToArray();

        var breakAudio = fsm.GetFirstAction<AudioPlay>(MainGateBreakState);
        var breakSound = breakAudio?.oneShotClip.Value as AudioClip;
        fsm.InsertMethod(MainGateBreakState, 0, () => {
            if (!isConnected() || IsAtMainGate(fsm.gameObject)) {
                return;
            }

            fsm.FsmVariables.GetFsmBool("Activated").Value = true;
            var audioSource = fsm.GetComponent<AudioSource>();
            if (audioSource && breakSound) {
                // As loud as the break state plays it
                audioSource.PlayOneShot(breakSound, breakAudio.volume is { IsNone: false } volume ? volume.Value : 1f);
            }

            fsm.Fsm.Event(openEvent);
        });
    }

    /// <summary>
    /// Change the FSM of Cornifer for players who got the map of his area from another player. If they never talked to him
    /// before, he introduces himself and asks for the money without checking whether they have the map. He now sees that
    /// they have it, like for a player who bought it. Does nothing if the FSM is not that of Cornifer or already changed.
    /// </summary>
    /// <param name="fsm">The FSM of Cornifer.</param>
    /// <param name="isConnected">Whether the local player plays with others now.</param>
    public static void PatchCornifer(PlayMakerFSM fsm, System.Func<bool> isConnected) {
        var choiceState = fsm.GetState(CorniferChoiceState);
        if (choiceState == null || choiceState.Actions.FirstOrDefault() is Hkmp.Util.InvokeMethod ||
            fsm.FsmVariables.FindFsmString(CorniferMapVariable) is not { } mapVariable) {
            return;
        }

        fsm.InsertMethod(CorniferChoiceState, 0, () => {
            var pd = PlayerData.instance;
            if (!isConnected() || pd.GetBoolInternal("metCornifer") ||
                mapVariable.Value is not { Length: > 0 } mapName || !pd.GetBoolInternal(mapName)) {
                return;
            }

            Logger.Info($"Already got {mapName} from another player, Cornifer does not sell it");
            pd.SetBool("metCornifer", true);
            fsm.SendEvent("BOUGHT");
        });
    }

    /// <summary>
    /// Apply a change in player data from a save update for the given name immediately. This checks whether
    /// the local player is in a scene where the changes in player data have an effect on the environment.
    /// For example, a breakable wall that also opens up in another scene or a stag station being bought.
    /// </summary>
    /// <param name="name">The name of the PlayerData entry.</param>
    public void ApplyPlayerDataSaveChange(string name) {
        Logger.Debug($"ApplyPlayerData for name: {name}");

        // If we receive an ability from a save update, we need to also set the boolean that says whether we can use it, such
        // as 'canDash', to ensure that the input for dashing is accepted
        if (DerivedData.AllowedNames.TryGetValue(name, out var allowedName)) {
            PlayerData.instance.SetBool(allowedName, PlayerData.instance.GetBoolInternal(name));
            return;
        }

        // The cost of Void Heart is not part of the save data
        if (name == "royalCharmState" && PlayerData.instance.royalCharmState == 4) {
            PlayerData.instance.charmCost_36 = 0;
            return;
        }
        
        // The cage and the locks of the pantheon doors only look at the player data when the room is loaded
        if (name == "bossDoorCageUnlocked") {
            foreach (var cage in Object.FindObjectsOfType<BossDoorCage>()) {
                if (cage.playerData == name && PlayerData.instance.GetBoolInternal(name)) {
                    OpenPantheonCage(cage);
                }
            }

            return;
        }

        if (name.StartsWith("bossDoorStateTier")) {
            foreach (var door in Object.FindObjectsOfType<BossSequenceDoor>()) {
                if (door.playerDataString == name) {
                    UpdatePantheonDoor(door);
                }
            }

            return;
        }

        var currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        
        if (name == "crossroadsMawlekWall" && currentScene == "Crossroads_33") {
            GameObject breakWall = null;
            PlayMakerFSM breakWallFsm = null;
            PlayMakerFSM fullWallFsm = null;

            var found = 0;
            
            var fsms = Object.FindObjectsOfType<PlayMakerFSM>(true);
            foreach (var fsm in fsms) {
                if (fsm.Fsm.Name.Equals("playerdata_activation")) {
                    if (fsm.name.Equals("break_wall_left")) {
                        breakWall = fsm.gameObject;
                        breakWallFsm = fsm;

                        found++;
                        if (found == 2) {
                            break;
                        }
                    } else if (fsm.name.Equals("full_wall_left")) {
                        fullWallFsm = fsm;

                        found++;
                        if (found == 2) {
                            break;
                        }
                    }
                }
            }

            if (found < 2) {
                Logger.Error("Could not find breakable wall objects for 'crossroadsMawlekWall' player data change");
                return;
            }

            // Activate the breakWall object and set variable and state in the FSM
            breakWall!.SetActive(true);
            breakWallFsm.FsmVariables.GetFsmBool("Activate").Value = true;
            breakWallFsm.SetState("Check Activation");
            
            // Disable the full wall
            fullWallFsm!.SetState("Check Activation");
            return;
        }

        if (name == "dungDefenderWallBroken" && currentScene == "Abyss_01") {
            GameObject wall = null;
            GameObject wallBroken = null;

            var found = 0;

            var fsms = Object.FindObjectsOfType<PlayMakerFSM>(true);
            foreach (var fsm in fsms) {
                if (fsm.name.Equals("dung_defender_wall")) {
                    wall = fsm.gameObject;

                    found++;
                    if (found == 2) {
                        break;
                    }
                } else if (fsm.name.Equals("dung_defender_wall_broken")) {
                    wallBroken = fsm.gameObject;

                    found++;
                    if (found == 2) {
                        break;
                    }
                }
            }
            
            if (found < 2) {
                Logger.Error("Could not find breakable wall objects for 'dungDefenderWallBroken' player data change");
                return;
            }

            wall!.SetActive(false);
            wallBroken!.SetActive(true);
            return;
        }

        if (
            name == "openedCrossroads" && currentScene == "Crossroads_47" || 
            name == "openedGreenpath" && currentScene == "Fungus1_16_alt" ||
            name == "openedFungalWastes" && currentScene == "Fungus2_02" ||
            name == "openedRuins1" && currentScene == "Ruins1_29" ||
            name == "openedRuins2" && currentScene == "Ruins2_08" ||
            name == "openedDeepnest" && currentScene == "Deepnest_09" ||
            name == "openedRoyalGardens" && currentScene == "Fungus3_40" ||
            name == "openedHiddenStation" && currentScene == "Abyss_22"
        ) {
            var go = GameObject.Find("Station Bell");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Stag Bell");
            if (fsm == null) {
                return;
            }

            // Add additional actions from different states to ensure the player gets control back if they are already
            // in the FSM flow
            if (IsInTollMachineDialogue(fsm.Fsm.ActiveStateName)) {
                var action1 = fsm.GetFirstAction<CallMethodProper>("Yes");
                fsm.InsertAction("Box Disappear Anim", action1, 0);
                var action2 = fsm.GetFirstAction<Tk2dPlayAnimationWithEvents>("Yes");
                action2.animationCompleteEvent = null;
                fsm.InsertAction("Box Disappear Anim", action2, 0);
                var action3 = fsm.GetFirstAction<SendEventByName>("Yes");
                fsm.InsertAction("Box Disappear Anim", action3, 0);
                var action4 = fsm.GetFirstAction<CallMethodProper>("Pause Before Box Drop");
                fsm.InsertAction("Box Disappear Anim", action4, 0);
                var action5 = fsm.GetFirstAction<SetPlayerDataBool>("Pause Before Box Drop");
                fsm.InsertAction("Box Disappear Anim", action5, 0);
                var action6 = fsm.GetAction<CallMethodProper>("Pause Before Box Drop", 2);
                fsm.InsertAction("Box Disappear Anim", action6, 0);

                HideDialogueBox();
            }

            fsm.SetState("Box Disappear Anim");
            return;
        }

        if (
            name == "tollBenchCity" && currentScene == "Ruins1_31" ||
            name == "tollBenchAbyss" && currentScene == "Abyss_18" ||
            name == "tollBenchQueensGardens" && currentScene == "Fungus3_50"
        ) {
            var go = GameObject.Find("Toll Machine Bench");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Toll Machine Bench");
            if (fsm == null) {
                return;
            }

            // Add additional actions from different states to ensure the player gets control back if they are already
            // in the FSM flow
            if (IsInTollMachineDialogue(fsm.Fsm.ActiveStateName)) {
                var action1 = fsm.GetFirstAction<Tk2dPlayAnimationWithEvents>("Yes");
                action1.animationCompleteEvent = null;
                fsm.InsertAction("Box Down", action1, 0);
                var action2 = fsm.GetFirstAction<SendEventByName>("Yes");
                fsm.InsertAction("Box Down", action2, 0);
                var action3 = fsm.GetFirstAction<CallMethodProper>("Pause Before Box Drop");
                fsm.InsertAction("Box Down", action3, 0);
                var action4 = fsm.GetFirstAction<SetPlayerDataBool>("Pause Before Box Drop");
                fsm.InsertAction("Box Down", action4, 0);
                var action5 = fsm.GetAction<CallMethodProper>("Pause Before Box Drop", 3);
                fsm.InsertAction("Box Down", action5, 0);

                HideDialogueBox();
            }

            fsm.SetState("Box Down");
            return;
        }

        if (name == "openedRestingGrounds02" && currentScene == "RestingGrounds_02") {
            var go = GameObject.Find("Bottom Gate Collider");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("FSM");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Destroy");
            return;
        }

        if (name == "waterwaysGate" && currentScene == "Fungus2_23") {
            var go = GameObject.Find("Waterways Gate");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Gate Control");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Destroy");
            return;
        }

        if (name == "deepnestWall") {
            GameObject go = null;
            if (currentScene == "Deepnest_01") {
                go = GameObject.Find("Breakable Wall");
            } else if (currentScene == "Fungus2_20") {
                go = GameObject.Find("Breakable Wall Waterways");
            }

            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("breakable_wall_v2");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Pause Frame");
            return;
        }

        if (name == "oneWayArchive" && currentScene == "Fungus3_02") {
            var go = GameObject.Find("One Way Wall Exit");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("FSM");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Destroy");
            return;
        }

        if (name == "openedGardensStagStation" && currentScene == "Fungus3_13") {
            var go = GameObject.Find("royal_garden_slide_door");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("FSM");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Destroy");
            return;
        }

        if (name == "openedCityGate" && currentScene == "Fungus2_21") {
            var go = GameObject.Find("City Gate Control");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Conversation Control");
            if (fsm == null) {
                return;
            }
            
            string[] inDialogueStateNames = [
                "Hero Anim", "Key?", "Box Up YN", "Send Text", "Box Up", "No Key"
            ];
            if (inDialogueStateNames.Contains(fsm.Fsm.ActiveStateName)) {
                var action1 = fsm.GetFirstAction<SendEventByName>("Yes");
                fsm.InsertAction("Activate", action1, 0);
                
                HideDialogueBox();
            }
            
            fsm.RemoveFirstAction<SetPlayerDataBool>("Activate");
            fsm.RemoveFirstAction<SetPlayerDataBool>("Activate");

            fsm.SetState("Activate");
            return;
        }

        if (name == "openedWaterwaysManhole" && currentScene == "Ruins1_05b") {
            var go = GameObject.Find("Waterways Machine");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Conversation Control");
            if (fsm == null) {
                return;
            }

            string[] inDialogueStateNames = [
                "Hero Anim", "Key?", "Box Up YN", "Send Text", "Box Up", "No Key"
            ];
            if (inDialogueStateNames.Contains(fsm.Fsm.ActiveStateName)) {
                var action1 = fsm.GetFirstAction<SendEventByName>("Yes");
                fsm.InsertAction("Activate", action1, 0);
                
                HideDialogueBox();
            }

            fsm.RemoveFirstAction<SetPlayerDataInt>("Activate");
            fsm.RemoveFirstAction<SetPlayerDataBool>("Activate");
            fsm.RemoveFirstAction<SetPlayerDataBool>("Activate");
            
            fsm.SetState("Activate");
            return;
        }

        if (name == "xunFlowerGiven" && currentScene == "Fungus3_49") {
            var go = GameObject.Find("Inspect Region");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Conversation Control");
            if (fsm == null) {
                return;
            }

            // Remove a bunch of actions that only apply to the placing player
            fsm.RemoveFirstAction<SetPlayerDataBool>("Flowers");
            fsm.RemoveFirstAction<Tk2dPlayAnimationWithEvents>("Ghost Appear");
            fsm.RemoveFirstAction<FaceObject>("Ghost Appear");
            fsm.RemoveFirstAction<Tk2dPlayAnimation>("Look Up");
            fsm.RemoveFirstAction<Tk2dPlayAnimation>("Get Up");

            fsm.SetState("Glow");
            return;
        }
        
        if (name == "openedMageDoor_v2" && currentScene == "Ruins1_31") {
            var go = GameObject.Find("Mage Door");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Conversation Control");
            if (fsm == null) {
                return;
            }
            
            string[] inDialogueStateNames = [
                "Hero Anim", "Check Key", "Box Up YN", "Send Text", "Box Up", "No Key"
            ];
            if (inDialogueStateNames.Contains(fsm.Fsm.ActiveStateName)) {
                HideDialogueBox();
            } else {
                fsm.RemoveFirstAction<Tk2dPlayAnimationWithEvents>("Yes");
            }
            
            fsm.RemoveFirstAction<SetPlayerDataBool>("Yes");

            fsm.SetState("Yes");
            return;
        }

        if (name == "cityLift1" && currentScene == "Crossroads_49b") {
            var go = GameObject.Find("Toll Machine Lift");
            var fsm = go.LocateMyFSM("Toll Machine");

            // Hide the dialogue box if the local player is in the dialogue flow
            if (IsInTollMachineDialogue(fsm.Fsm.ActiveStateName)) {
                HideDialogueBox();
            }
            
            fsm.RemoveFirstAction<SetPlayerDataBool>("Send Message");

            fsm.SetState("Yes");
            return;
        }
        
        if (name == "nightmareLanternAppeared" && currentScene == "Cliffs_06") {
            var go = GameObject.Find("Sycophant Dream");
            var fsm = go.LocateMyFSM("Activate Lantern");
            
                        fsm.SetState("Impact");
        }
    }

    /// <summary>
    /// Open the cage in front of a pantheon door that another player opened. The cage can't do it by itself anymore, because it
    /// does nothing if the player data says that it is open already.
    /// </summary>
    /// <param name="cage">The cage.</param>
    private static void OpenPantheonCage(BossDoorCage cage) {
        var animator = cage.GetComponent<Animator>();

        // If the local player opened it at the same moment, it opens already
        animator.Update(0f);
        if (animator.GetCurrentAnimatorStateInfo(0).IsName("Unlock")) {
            return;
        }

        Logger.Info("Opening the pantheon cage that another player opened");

        // The events hold the local player in place and shake the screen, wherever they are in the room. The cage also has to
        // open when it can't be seen
        animator.fireEvents = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.Play("Unlock");
    }

    /// <summary>
    /// Update a pantheon door in the current scene with the state from the player data. It has its own copy of it.
    /// </summary>
    /// <param name="door">The door.</param>
    private static void UpdatePantheonDoor(BossSequenceDoor door) {
        var completion = PlayerData.instance.GetVariable<BossSequenceDoor.Completion>(door.playerDataString);
        var wasUnlocked = door.CurrentCompletion.unlocked;
        ReflectionHelper.SetField(door, "completion", completion);

        if (!completion.unlocked) {
            return;
        }

        ReflectionHelper.CallMethod(door, "SetDisplayState", completion);

        // If the door waits for the player to come close, it still breaks its lock then, like in the game of the other player
        if (!wasUnlocked && !ReflectionHelper.GetField<BossSequenceDoor, bool>(door, "doUnlockSequence")) {
            door.StartCoroutine(UnlockPantheonDoor(door));
        }
    }

    /// <summary>
    /// Show a pantheon door without its lock, once the local player doesn't look at the lock anymore. They would not get the
    /// control back if it was gone before.
    /// </summary>
    /// <param name="door">The door.</param>
    private static IEnumerator UnlockPantheonDoor(BossSequenceDoor door) {
        while (HeroController.SilentInstance && HeroController.SilentInstance.controlReqlinquished) {
            yield return null;
        }

        if (door.lockSet) {
            door.lockSet.SetActive(false);
        }

        if (door.unlockedSet) {
            door.unlockedSet.SetActive(true);
        }
    }

    /// <summary>
    /// Apply a change in persistent values from a save update for the given name immediately. This checks whether
    /// the local player is in a scene where the changes in player data have an effect on the environment.
    /// For example, a breakable wall that also opens up in another scene or a stag station being bought.
    /// </summary>
    /// <param name="itemKey">The persistent item key containing the ID and scene name of the changed object.</param>
    public void ApplyPersistentValueSaveChange(PersistentItemKey itemKey) {
        Logger.Debug($"ApplyPersistent for item data: {itemKey}");

        var currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        
        if (
            itemKey.Id.StartsWith("Toll Gate Machine") && ( 
            itemKey.SceneName == "Mines_33" && currentScene == "Mines_33" ||
            itemKey.SceneName == "Fungus1_31" && currentScene == "Fungus1_31"
        )) {
            var go = GameObject.Find("Toll Gate Machine");
            var fsm = go.LocateMyFSM("Toll Machine");

            // Add additional actions from different states to ensure the player gets control back if they are already
            // in the FSM flow
            if (IsInTollMachineDialogue(fsm.Fsm.ActiveStateName)) {
                var action1 = fsm.GetFirstAction<Tk2dPlayAnimationWithEvents>("Yes");
                action1.animationCompleteEvent = null;
                fsm.InsertAction("Box Disappear Anim", action1, 0);
                var action2 = fsm.GetFirstAction<SendEventByName>("Yes");
                fsm.InsertAction("Box Disappear Anim", action2, 0);
                var action3 = fsm.GetFirstAction<CallMethodProper>("Pause Before Box Drop");
                fsm.InsertAction("Box Disappear Anim", action3, 0);
                var action4 = fsm.GetFirstAction<SetPlayerDataBool>("Pause Before Box Drop");
                fsm.InsertAction("Box Disappear Anim", action4, 0);
                var action5 = fsm.GetAction<CallMethodProper>("Pause Before Box Drop", 2);
                fsm.InsertAction("Box Disappear Anim", action5, 0);

                HideDialogueBox();
            }

            fsm.RemoveFirstAction<SetBoolValue>("Open Gates");

            fsm.SetState("Box Disappear Anim");
            return;
        }

        // The lever in Ruins1_31b opens the gate in Ruins1_31, which the game saves under the key of the lever
        if (itemKey.Id == "Ruins Lever" && itemKey.SceneName == "Ruins1_31" && currentScene == "Ruins1_31") {
            var go = GameObject.Find("Ruins Gate");
            var fsm = go ? go.LocateMyFSM("Toll Gate") : null;
            if (fsm && fsm.ActiveStateName == "Idle") {
                fsm.SetState("Open");
            }

            return;
        }

        if (itemKey.Id == "Collapser Tute 01" && itemKey.SceneName == "Tutorial_01" && currentScene == "Tutorial_01") {
            var go = GameObject.Find("Collapser Tute 01");
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("collapse tute");
            fsm.RemoveFirstAction<SendMessage>("Force Hard Landing");
            fsm.SetState("Crumble");
            return;
        }

        if (itemKey.Id == "Door" && itemKey.SceneName == "Tutorial_01" && currentScene == "Tutorial_01") {
            // Each game counts the hits itself, so it can break a moment earlier for another player. It also sends players
            // that are next to it to the next room, which must not be interrupted
            var isOpen = SceneData.instance.FindMyState(new PersistentBoolData {
                id = itemKey.Id, sceneName = itemKey.SceneName
            })?.activated == true;
            var go = GameObject.Find(MainGatePath);
            var fsm = go ? go.LocateMyFSM(MainGateFsm) : null;
            if (isOpen && fsm && fsm.ActiveStateName is not (MainGateBreakState or "Extra Frame" or "Move")) {
                fsm.SetState(IsAtMainGate(go) ? MainGateBreakState : MainGateOpenState);
            }

            return;
        }

        if (itemKey.Id.StartsWith("Collapser Small") && itemKey.SceneName == currentScene) {
            var go = GameObject.Find(itemKey.Id);
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("collapse small");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Split");
            return;
        }

        if (itemKey.Id.StartsWith("Quake Floor") && itemKey.SceneName == currentScene) {
            var go = GameObject.Find(itemKey.Id);
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("quake_floor");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Audio");
        }

        if (itemKey.Id == "Bone Gate" && itemKey.SceneName == currentScene) {
            var go = GameObject.Find(itemKey.Id);
            if (go == null) {
                return;
            }

            var fsm = go.LocateMyFSM("Bone Gate");
            if (fsm == null) {
                return;
            }

            fsm.SetState("Open Audio");
        }
    }

    /// <summary>
    /// The FSMs of walls, floors, levers, grub bottles and chests that can be set off by <see cref="SetOff" />. The switch
    /// in Crossroads_03 that opens its two Toll Gates has an FSM of its own, "toll switch".
    /// </summary>
    private static readonly string[] BreakableFsms = [
        "breakable_wall_v2", "break_floor", "Switch Control", "toll switch", "Pillar", "Bottle Control", "Chest Control",
        "FSM"
    ];

    /// <summary>
    /// Breaks or opens an object like it does when the local player does it, so the wall is gone and the door is open right
    /// away.
    /// </summary>
    /// <param name="fsm">The FSM of the object.</param>
    /// <returns>Whether the object was set off.</returns>
    public static bool SetOff(PlayMakerFSM fsm) {
        if (!BreakableFsms.Contains(fsm.FsmName) || !fsm.gameObject.activeInHierarchy) {
            return false;
        }

        // The state in which the object remembers that it is broken is the one that breaks it
        var state = fsm.FsmStates.FirstOrDefault(s => s.Actions
            .OfType<SetBoolValue>()
            .Any(action => action.boolVariable.Name == "Activated" && action.boolValue.Value)
        );
        if (state == null) {
            return false;
        }

        // The other player already counted it and is the one close to it. Freezing the game for a moment is also only for
        // the player that hits it
        state.Actions = state.Actions
            .Where(action => action is not (BoolTest or IncrementPlayerDataInt or SendMessage))
            .ToArray();

        Logger.Info($"Setting off {fsm.gameObject.name} ({fsm.FsmName}, {state.Name})");
        fsm.SetState(state.Name);
        return true;
    }

    /// <summary>
    /// Whether the local player is currently in a toll machine dialogue prompt that has claimed control of the
    /// character.
    /// </summary>
    /// <param name="currentStateName">The name of the current state of the dialogue FSM.</param>
    /// <returns>true if the player is in dialogue, false otherwise.</returns>
    private bool IsInTollMachineDialogue(string currentStateName) {
        string[] outOfDialogueStateNames = [
            "Out Of Range", "In Range", "Can Inspect?", "Cancel Frame", "Pause", "Activated?", "Paid?", "Get Price", "Init", 
            "Regain Control"
        ];

        return !outOfDialogueStateNames.Contains(currentStateName);
    }

    /// <summary>
    /// Hide the currently active dialogue box by setting the state of the 'Dialogue Page Control' FSM of the 'Text YN'
    /// game object. Needs to be amended if this method should also hide dialogue boxes of other dialogue types.
    /// </summary>
    private void HideDialogueBox() {
        var gc = GameCameras.instance;
        if (gc == null) {
            Logger.Warn("Could not find GameCameras instance");
            return;
        }

        var hudCamera = gc.hudCamera;
        if (hudCamera == null) {
            Logger.Warn("Could not find hudCamera");
            return;
        }

        var dialogManager = hudCamera.gameObject.FindGameObjectInChildren("DialogueManager");
        if (dialogManager == null) {
            Logger.Warn("Could not find dialogueManager");
            return;
        }

        void HideDialogueObject(string objectName, string heroDmgState) {
            var obj = dialogManager.FindGameObjectInChildren(objectName);
            if (obj != null) {
                var dialogueBox = obj.GetComponent<DialogueBox>();
                if (dialogueBox == null) {
                    Logger.Warn($"Could not find {objectName} DialogueBox");
                    return;
                }

                var hidden = ReflectionHelper.GetField<DialogueBox, bool>(dialogueBox, "hidden");
                if (hidden) {
                    return;
                }
            
                var pageControlFsm = obj.LocateMyFSM("Dialogue Page Control");
                if (pageControlFsm == null) {
                    Logger.Warn($"Could not find {objectName} DialoguePageControl FSM");
                    return;
                }
                pageControlFsm.SetState(heroDmgState);
            }
        }
        
        HideDialogueObject("Text YN", "Hero Damaged");
        HideDialogueObject("Text", "Pause");
    }
}
