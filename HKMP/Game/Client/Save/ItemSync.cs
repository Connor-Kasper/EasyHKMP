// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui;
using Hkmp.Util;
using HutongGames.PlayMaker;
using Modding;
using UnityEngine;
#if GAME_12620
using GameLanguage = TeamCherry.Localization.Language;
#else
using GameLanguage = Language.Language;
#endif
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;
using PlayMakerFsm = HutongGames.PlayMaker.Fsm;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// The client side of the rule Shared Items: tells the server what the local player takes out of objects, and gives the local
/// player what others got. See SharedItems for the server side, which decides what counts.
/// </summary>
internal class ItemSync {
    /// <summary>
    /// How long in seconds to wait for the local player to finish picking something up, before giving them the same from
    /// another player anyway.
    /// </summary>
    private const float MaxWait = 15f;

    /// <summary>
    /// How long in seconds to wait for more of the same before showing it, such as the Essence of several orbs.
    /// </summary>
    private const float MessageTime = 1f;

    /// <summary>
    /// How long in seconds the game takes at most between the Essence of a boss and storing that it was taken.
    /// </summary>
    private const float BossEssenceTime = 10f;

    /// <summary>
    /// The states of the FSMs of items in which the local player already takes the item, but did not get it yet.
    /// </summary>
    private static readonly HashSet<string> TakingStates = [
        "Hero Down", "Charm?", "Big Item?", "Big Get Flash", "Item Choice", "Trinket?", "Trink Flash", "Trinket Type", "Type",
        "Get"
    ];

    /// <summary>
    /// The states in which nobody takes an item, so it can be removed.
    /// </summary>
    private static readonly HashSet<string> FreeStates = [
        "Pause", "Init", "PD Bool?", "Fling?", "Fling L", "Fling R", "Slug Fling", "Queen Drop", "Bounce Wait", "In Air",
        "Land", "Idle", "Appear Check", "Appear Cloud", "Trail", "Appear", "Appear Pause", "Pickup Disabled?"
    ];

    /// <summary>
    /// The states in which the game removes an item that was taken before.
    /// </summary>
    private static readonly string[] RemoveStates = ["Destroy", "Activated"];

    private static readonly Dictionary<string, string> NameKeys = new() {
        ["hasDash"] = "INV_NAME_DASH",
        ["hasWalljump"] = "INV_NAME_WALLJUMP",
        ["hasSuperDash"] = "INV_NAME_SUPERDASH",
        ["hasShadowDash"] = "INV_NAME_SHADOWDASH",
        ["hasAcidArmour"] = "INV_NAME_ACIDARMOUR",
        ["hasDoubleJump"] = "INV_NAME_DOUBLEJUMP",
        ["hasDreamNail"] = "INV_NAME_DREAMNAIL_A",
        ["hasDreamGate"] = "INV_NAME_DREAMGATE",
        ["dreamNailUpgraded"] = "INV_NAME_DREAMNAIL_B",
        ["hasCyclone"] = "INV_NAME_ART_CYCLONE",
        ["hasDashSlash"] = "INV_NAME_ART_DASH",
        ["hasUpwardSlash"] = "INV_NAME_ART_UPPER",
        ["hasLantern"] = "INV_NAME_LANTERN",
        ["hasTramPass"] = "INV_NAME_TRAM_PASS",
        ["hasCityKey"] = "INV_NAME_CITYKEY",
        ["hasSlykey"] = "INV_NAME_STOREKEY",
        ["hasWhiteKey"] = "INV_NAME_WHITEKEY",
        ["hasLoveKey"] = "INV_NAME_LOVEKEY",
        ["hasKingsBrand"] = "INV_NAME_KINGSBRAND",
        ["gotQueenFragment"] = "CHARM_NAME_36_A",
        ["gotKingFragment"] = "CHARM_NAME_36_A",
        [SharedItemTable.RoyalCharmState] = "CHARM_NAME_36_C",
        ["fireballLevel"] = "INV_NAME_SPELL_FIREBALL",
        ["quakeLevel"] = "INV_NAME_SPELL_QUAKE",
        ["screamLevel"] = "INV_NAME_SPELL_SCREAM",
        [SharedItemTable.HeartPieces] = "INV_NAME_HEARTPIECE_1",
        [SharedItemTable.VesselFragments] = "INV_NAME_SOULORBS_1",
        ["charmSlots"] = "INV_NAME_NOTCH",
        ["simpleKeys"] = "INV_NAME_SIMPLEKEY",
        ["rancidEggs"] = "INV_NAME_RANCIDEGG",
        ["ore"] = "INV_NAME_ORE",
        ["trinket1"] = "INV_NAME_TRINKET1",
        ["trinket2"] = "INV_NAME_TRINKET2",
        ["trinket3"] = "INV_NAME_TRINKET3",
        ["trinket4"] = "INV_NAME_TRINKET4",
        [SharedItemTable.Essence] = "INV_NAME_DREAMCORE"
    };

    /// <summary>
    /// Something that the server gives to the local player.
    /// </summary>
    private class Grant {
        public int Id { get; set; }
        public string Finder { get; set; }

        /// <summary>
        /// The index of the object or value that it came from, or -1.
        /// </summary>
        public int Source { get; set; }
        public List<KeyValuePair<string, int>> Items { get; } = [];
        public float Time { get; set; }
    }

    /// <summary>
    /// What the local player got from one other player and was not shown yet.
    /// </summary>
    private class Message {
        /// <summary>
        /// The picture, name and number of each item.
        /// </summary>
        public List<(Sprite Icon, string Name, int Count)> Items { get; } = [];
        public float Time { get; set; }
    }

    private readonly Action<RoomEvent> _send;
    private readonly Action _sendChanges;
    private readonly Action<ushort, PersistentItemKey> _sendTaken;
    private readonly Action<PersistentItemKey> _setTaken;

    private readonly List<Grant> _grants = [];

    /// <summary>
    /// The grants that were handled, because a message can arrive twice.
    /// </summary>
    private readonly HashSet<int> _handled = [];

    /// <summary>
    /// The indices of objects and values that the local player took by themself since connecting.
    /// </summary>
    private readonly HashSet<int> _found = [];

    /// <summary>
    /// The indices of objects and values of which the local player got the contents from another player, so they do not get
    /// them again.
    /// </summary>
    private readonly HashSet<int> _given = [];

    private readonly Dictionary<string, Message> _messages = new();

    /// <summary>
    /// The orb of Essence that the local player touches right now.
    /// </summary>
    private DreamPlantOrb _orb;

    /// <summary>
    /// The last Essence that did not come from an object, and the last mark that the Essence of a boss was taken.
    /// </summary>
    private PlayMakerFsm _essenceFsm;
    private int _essence;
    private float _essenceTime;
    private PlayMakerFsm _markFsm;
    private string _mark;
    private float _markTime;

    /// <summary>
    /// Essence that the local player got a second time.
    /// </summary>
    private int _extraEssence;

    /// <summary>
    /// Whether the rule Shared Items is on.
    /// </summary>
    public Func<bool> AreItemsOn { get; set; } = () => false;

    /// <summary>
    /// Whether the rule Shared Essence is on.
    /// </summary>
    public Func<bool> IsEssenceOn { get; set; } = () => false;

    /// <summary>
    /// Whether something that is counted is shared.
    /// </summary>
    private bool IsCounterOn(string counter) =>
        counter == SharedItemTable.Essence ? IsEssenceOn.Invoke() : AreItemsOn.Invoke();

    /// <param name="send">Sends an event to the server.</param>
    /// <param name="sendChanges">Sends the changes of PlayerData right now.</param>
    /// <param name="sendTaken">Stores and sends that the local player took an object.</param>
    /// <param name="setTaken">Stores that another player took an object.</param>
    public ItemSync(
        Action<RoomEvent> send,
        Action sendChanges,
        Action<ushort, PersistentItemKey> sendTaken,
        Action<PersistentItemKey> setTaken
    ) {
        _send = send;
        _sendChanges = sendChanges;
        _sendTaken = sendTaken;
        _setTaken = setTaken;
    }

    public void RegisterHooks() {
        _grants.Clear();
        _handled.Clear();
        _found.Clear();
        _given.Clear();
        _messages.Clear();
        UiManager.ItemPopups.Clear();
        _orb = null;
        _essenceFsm = null;
        _markFsm = null;

        ModHooks.SetPlayerIntHook += OnSetInt;
        ModHooks.SetPlayerBoolHook += OnSetBool;
        On.DreamPlantOrb.OnTriggerEnter2D += OnTouchOrb;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    public void DeregisterHooks() {
        ModHooks.SetPlayerIntHook -= OnSetInt;
        ModHooks.SetPlayerBoolHook -= OnSetBool;
        On.DreamPlantOrb.OnTriggerEnter2D -= OnTouchOrb;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }

    private void OnTouchOrb(On.DreamPlantOrb.orig_OnTriggerEnter2D orig, DreamPlantOrb self, Collider2D collision) {
        _orb = self;

        try {
            orig(self, collision);
        } finally {
            _orb = null;
        }
    }

    /// <summary>
    /// Callback method for when the game changes a whole number. What others give is not set in a way that gets here.
    /// </summary>
    private int OnSetInt(string name, int value) {
        try {
            if (SharedItemTable.Counters.Contains(name)) {
                var added = value - PlayerData.instance.GetIntInternal(name);
                if (added > 0 && !OnAdd(name, added)) {
                    return value - added;
                }
            } else {
                OnSetMark(name, value);
            }
        } catch (Exception e) {
            Logger.Error($"Could not check change of {name}:\n{e}");
        }

        return value;
    }

    private bool OnSetBool(string name, bool value) {
        if (value) {
            try {
                OnSetMark(name, 1);

                // Some objects only store that they were taken a while later
                if (AreItemsOn.Invoke() && SharedItemTable.OneTime.Contains(name) && GetItem(out var key, out var index)) {
                    _sendTaken.Invoke(index, key);
                }
            } catch (Exception e) {
                Logger.Error($"Could not check change of {name}:\n{e}");
            }
        }

        return value;
    }

    /// <summary>
    /// Get the object that the local player takes something out of right now.
    /// </summary>
    private bool GetItem(out PersistentItemKey key, out ushort index) {
        key = null;
        index = 0;

        var fsm = FsmExecutionStack.ExecutingFsm;
        var holder = _orb ? _orb.gameObject : fsm?.FsmComponent ? fsm.FsmComponent.gameObject : null;
        var item = holder ? holder.GetComponent<PersistentBoolItem>() : null;
        if (!item) {
            return false;
        }

        key = GetKey(item);
        if (SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(key, out index)) {
            return true;
        }

        Logger.Info($"Item is not known, not sharing it: {key}");
        return false;
    }

    /// <summary>
    /// The local player got something that is counted.
    /// </summary>
    /// <returns>Whether they can have it.</returns>
    private bool OnAdd(string name, int amount) {
        if (GetItem(out var key, out var index)) {
            if (_given.Contains(index)) {
                Logger.Info($"Already got this from another player: {key}");
                return false;
            }

            if (IsCounterOn(name) && SharedItemTable.IsItem(key.Id)) {
                _sendTaken.Invoke(index, key);
            }

            SendFound(index, name, amount);
        } else if (name == SharedItemTable.Essence && FsmExecutionStack.ExecutingFsm is { } fsm) {
            _essenceFsm = fsm;
            _essence = amount;
            _essenceTime = Time.time;
            CheckBossEssence();
        }

        return true;
    }

    /// <summary>
    /// The game marks that the local player got something that only exists once.
    /// </summary>
    private void OnSetMark(string name, int value) {
        if (SharedItemTable.Marks.ContainsKey(name)) {
            if (SharedItemTable.TryGetIndex(name, out var index)) {
                _found.Add(index);
            }
        } else if (SharedItemTable.EssenceMarks.TryGetValue(name, out var markValue) && markValue == value) {
            _markFsm = FsmExecutionStack.ExecutingFsm;
            _mark = name;
            _markTime = Time.time;
            CheckBossEssence();
        }
    }

    /// <summary>
    /// Share the Essence of a boss once it is known from which one it is.
    /// </summary>
    private void CheckBossEssence() {
        if (_markFsm == null || _markFsm != _essenceFsm || Mathf.Abs(_markTime - _essenceTime) > BossEssenceTime ||
            !SharedItemTable.TryGetIndex(_mark, out var index)) {
            return;
        }

        _markFsm = null;
        _essenceFsm = null;

        if (_given.Contains(index)) {
            // The game adds the Essence right after this in some cases, so take it away later
            _extraEssence += _essence;
            return;
        }

        SendFound(index, SharedItemTable.Essence, _essence);
    }

    private void SendFound(ushort source, string counter, int amount) {
        _found.Add(source);

        if (IsCounterOn(counter) && SharedItemTable.TryGetIndex(counter, out var counterIndex)) {
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.ItemFound,
                Key = source,
                Values = [counterIndex, amount]
            });
        }
    }

    private static PersistentItemKey GetKey(PersistentBoolItem item) => new() {
        Id = item.name,
        SceneName = global::GameManager.GetBaseSceneName(item.gameObject.scene.name)
    };

    /// <summary>
    /// Handle that the local player gets something.
    /// </summary>
    public void ApplyGrant(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (values.Length == 0 || !_handled.Add(roomEvent.Key)) {
            return;
        }

        var grant = new Grant {
            Id = roomEvent.Key,
            Finder = roomEvent.Text,
            Source = (int) values[0],
            Time = Time.time
        };

        for (var i = 1; i + 2 <= values.Length; i += 2) {
            if (SaveDataMapping.Instance.PlayerDataIndices.TryGetValue((ushort) values[i], out var name)) {
                grant.Items.Add(new KeyValuePair<string, int>(name, (int) values[i + 1]));
            }
        }

        _grants.Add(grant);
    }

    /// <summary>
    /// Handle that other players took objects.
    /// </summary>
    public void ApplyGone(RoomEvent roomEvent) {
        foreach (var value in roomEvent.Values) {
            if (SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue((ushort) value, out var key)) {
                RemoveItem(key);
            }
        }
    }

    private void OnUpdate() {
        if (_extraEssence > 0) {
            PlayerData.instance.dreamOrbs = Mathf.Max(0, PlayerData.instance.dreamOrbs - _extraEssence);
            _extraEssence = 0;
        }

        if (_grants.Count > 0 && CanGive()) {
            var isTaking = Object.FindObjectsOfType<PersistentBoolItem>().Any(IsTaking);
            var given = _grants.Where(grant => CanGive(grant, isTaking)).ToList();
            foreach (var grant in given) {
                _grants.Remove(grant);
                try {
                    Give(grant);
                } catch (Exception e) {
                    Logger.Error($"Could not give shared item {grant.Id}:\n{e}");
                }
            }

            if (given.Count > 0) {
                // These belong together: what the player has now, and that they got it
                _sendChanges.Invoke();
                foreach (var grant in given) {
                    _send.Invoke(new RoomEvent { Type = RoomEventType.ItemReceived, Key = grant.Id });
                }
            }
        }

        foreach (var pair in _messages.Where(pair => Time.time > pair.Value.Time + MessageTime).ToList()) {
            _messages.Remove(pair.Key);
            Show(pair.Key, pair.Value);
        }
    }

    /// <summary>
    /// Whether the local player is in the game and alive.
    /// </summary>
    private static bool CanGive() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.instance;
        return hero && gameManager && gameManager.gameState == GameState.PLAYING && !hero.cState.dead &&
               PlayerData.instance.GetIntInternal("health") > 0;
    }

    /// <summary>
    /// Whether the local player can get something now.
    /// </summary>
    /// <param name="grant">What they get.</param>
    /// <param name="isTaking">Whether they are taking something at this moment, which can be the same thing.</param>
    private static bool CanGive(Grant grant, bool isTaking) {
        if (Time.time > grant.Time + MaxWait) {
            return true;
        }

        // The game itself makes a mask of four shards and a vessel of three fragments a few seconds after the last one
        var pd = PlayerData.instance;
        if (grant.Items.Any(item => item.Key == SharedItemTable.HeartPieces) && pd.heartPieces >= 4 ||
            grant.Items.Any(item => item.Key == SharedItemTable.VesselFragments) && pd.vesselFragments >= 3) {
            return false;
        }

        return !isTaking;
    }

    private static IEnumerable<PersistentBoolItem> FindObjects(PersistentItemKey key) =>
        Object.FindObjectsOfType<PersistentBoolItem>(true)
            .Where(item => item.name == key.Id && GetKey(item).SceneName == key.SceneName);

    private static PlayMakerFSM GetItemFsm(PersistentBoolItem item) =>
        FSMUtility.FindFSMWithPersistentBool(item.GetComponents<PlayMakerFSM>());

    private static bool IsTaking(PersistentBoolItem item) {
        var fsm = SharedItemTable.IsItem(item.name) ? GetItemFsm(item) : null;
        return fsm && item.gameObject.activeInHierarchy && TakingStates.Contains(fsm.ActiveStateName);
    }

    /// <summary>
    /// Give the local player what another player got.
    /// </summary>
    private void Give(Grant grant) {
        var isFound = _found.Contains(grant.Source);

        if (grant.Source >= 0 &&
            SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue((ushort) grant.Source, out var key)) {
            RemoveItem(key);
        }

        if (isFound) {
            Logger.Info($"Already have shared item {grant.Id}");
            return;
        }

        if (grant.Source >= 0) {
            _given.Add(grant.Source);
        }

        // Everything that came with a counted thing, such as that it is gone from a shop, is not worth a message
        var hasCounter = grant.Items.Any(item => SharedItemTable.Counters.Contains(item.Key));

        foreach (var item in grant.Items) {
            Logger.Info($"Got shared item {grant.Id} from {grant.Finder}: {item.Key} {item.Value}");

            if (SharedItemTable.Counters.Contains(item.Key)) {
                Add(item.Key, item.Value);
                AddMessage(grant.Finder, item.Key, item.Value);
            } else {
                if (SetValue(item.Key, item.Value) && !hasCounter) {
                    AddMessage(grant.Finder, item.Key, item.Value);
                }

                RemoveObjectsWith(item.Key);
            }
        }
    }

    /// <summary>
    /// Add to something that is counted, with everything that the game does then.
    /// </summary>
    private static void Add(string name, int amount) {
        var pd = PlayerData.instance;
        pd.SetIntInternal(name, pd.GetIntInternal(name) + amount);

        switch (name) {
            case SharedItemTable.HeartPieces:
                pd.heartPieceCollected = true;
                if (pd.heartPieces >= 4) {
                    pd.heartPieces -= 4;
                    HeroController.instance.AddToMaxHealth(1);
                    PlayMakerFSM.BroadcastEvent("MAX HP UP");
                }

                break;
            case SharedItemTable.VesselFragments:
                pd.vesselFragmentCollected = true;
                if (pd.vesselFragments >= 3) {
                    pd.vesselFragments -= 3;
                    HeroController.instance.AddToMaxMPReserve(33);
                    PlayMakerFSM.BroadcastEvent("NEW SOUL ORB");
                }

                break;
            case "charmSlots":
                global::GameManager.instance.RefreshOvercharm();
                break;
            case SharedItemTable.Essence:
                EventRegister.SendEvent("DREAM ORB COLLECT");
                break;
            default:
                if (name.StartsWith("trinket")) {
                    pd.SetBoolInternal("foundT" + name.Substring(1), true);
                }

                break;
        }
    }

    /// <summary>
    /// Give something that is not counted, with everything that the game does then.
    /// </summary>
    /// <returns>Whether the player did not have it yet.</returns>
    private static bool SetValue(string name, int value) {
        var pd = PlayerData.instance;

        if (SharedItemTable.Levels.ContainsKey(name)) {
            // The game can already say that charm 36 would be Void Heart, because it is in the world, without the charm itself
            if (pd.GetIntInternal(name) >= value && (name != SharedItemTable.RoyalCharmState || pd.gotCharm_36)) {
                return false;
            }

            if (name == SharedItemTable.RoyalCharmState) {
                // Void Heart does not need notches
                if (pd.equippedCharm_36) {
                    pd.charmSlotsFilled -= pd.charmCost_36;
                }

                pd.charmCost_36 = 0;
                pd.royalCharmState = value;
                AddCharm(36);
                PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
                return true;
            }

            pd.SetIntInternal(name, value);
            pd.hasSpell = true;
            return true;
        }

        if (SharedItemTable.IsWarriorMark(name, out var takenValue)) {
            pd.SetIntInternal(name, takenValue);
            return false;
        }

        if (pd.GetBoolInternal(name)) {
            return false;
        }

        pd.SetBoolInternal(name, true);

        if (DerivedData.AllowedNames.TryGetValue(name, out var allowedName)) {
            pd.SetBoolInternal(allowedName, true);
        } else if (name.StartsWith("gotCharm_")) {
            AddCharm(int.Parse(name.Substring("gotCharm_".Length)));
        } else if (name is "gotQueenFragment" or "gotKingFragment") {
            if (pd.royalCharmState < 3) {
                pd.royalCharmState = pd.gotQueenFragment && pd.gotKingFragment ? 3 : pd.gotQueenFragment ? 1 : 2;
                if (pd.royalCharmState == 3) {
                    pd.charmCost_36 = 5;
                }
            }

            AddCharm(36);
            DerivedData.UpdateVoidHeart();
        } else if (name is "hasCyclone" or "hasDashSlash" or "hasUpwardSlash") {
            pd.hasNailArt = true;
            pd.hasAllNailArts = pd.hasCyclone && pd.hasDashSlash && pd.hasUpwardSlash;
        } else if (name == "hasLantern") {
            HeroController.instance.SetDarkness(global::GameManager.instance.sm ? global::GameManager.instance.sm.darknessLevel : 0);
        } else if (name == "hasAcidArmour") {
            // Acid in the room becomes safe
            PlayMakerFSM.BroadcastEvent("GET ACID ARMOUR");
        }

        return SharedItemTable.OneTime.Contains(name);
    }

    private static void AddCharm(int id) {
        var pd = PlayerData.instance;
        pd.SetBoolInternal("gotCharm_" + id, true);
        pd.SetBoolInternal("newCharm_" + id, true);
        pd.hasCharm = true;
        pd.CountCharms();
    }

    /// <summary>
    /// Store that another player took an object, and remove it if it is in this room. If the local player is taking it right
    /// now, they can finish that.
    /// </summary>
    private void RemoveItem(PersistentItemKey key) {
        // Other objects with Essence, such as ghosts, are shared without this rule
        if (!SharedItemTable.IsItem(key.Id)) {
            return;
        }

        _setTaken.Invoke(key);

        foreach (var item in FindObjects(key).ToList()) {
            var plant = item.GetComponent<DreamPlant>();
            var orb = item.GetComponent<DreamPlantOrb>();
            var fsm = GetItemFsm(item);

            if (plant) {
                CompletePlant(plant);
            } else if (orb) {
                RemoveOrb(orb);
            } else if (fsm) {
                RemoveObject(fsm);
            }
        }
    }

    /// <summary>
    /// Remove the objects in this room that hold something that the local player has now. Not all of them are stored as taken.
    /// </summary>
    private static void RemoveObjectsWith(string name) {
        foreach (var fsm in Object.FindObjectsOfType<PlayMakerFSM>(true).Where(fsm => fsm.FsmName == "Shiny Control").ToList()) {
            if (fsm.FsmVariables.FindFsmString("PD Bool Name")?.Value == name ||
                fsm.FsmVariables.FindFsmBool("Charm")?.Value == true &&
                "gotCharm_" + fsm.FsmVariables.FindFsmInt("Charm ID")?.Value == name) {
                RemoveObject(fsm);
            }
        }
    }

    private static void RemoveObject(PlayMakerFSM fsm) {
        var activated = fsm.FsmVariables.FindFsmBool("Activated");
        if (activated == null || activated.Value) {
            return;
        }

        // It removes itself when it appears
        if (!fsm.gameObject.activeInHierarchy || string.IsNullOrEmpty(fsm.ActiveStateName)) {
            activated.Value = true;
            return;
        }

        if (!FreeStates.Contains(fsm.ActiveStateName)) {
            return;
        }

        activated.Value = true;

        // The player can stand next to it, where the game shows that it can be picked up
        foreach (var childFsm in fsm.GetComponentsInChildren<PlayMakerFSM>().Where(child => child != fsm)) {
            childFsm.SendEvent("OUT OF RANGE");
        }

        var state = RemoveStates.FirstOrDefault(name => fsm.FsmStates.Any(fsmState => fsmState.Name == name));
        if (state == null) {
            fsm.gameObject.SetActive(false);
        } else {
            fsm.SetState(state);
        }
    }

    private static void RemoveOrb(DreamPlantOrb orb) {
        if (ReflectionHelper.GetField<DreamPlantOrb, bool>(orb, "pickedUp")) {
            return;
        }

        if (ReflectionHelper.GetField<DreamPlantOrb, bool>(orb, "isActive")) {
            // Also counts for the plant, which is done when no orbs are left
            ReflectionHelper.CallMethod(orb, "Disable");
        } else {
            ReflectionHelper.SetField(orb, "pickedUp", true);
        }
    }

    private static void CompletePlant(DreamPlant plant) {
        // If the player already woke it up, it completes by itself
        if (ReflectionHelper.GetField<DreamPlant, bool>(plant, "activated")) {
            return;
        }

        ReflectionHelper.SetField(plant, "activated", true);
        ReflectionHelper.SetField(plant, "completed", true);
        plant.GetComponent<tk2dSpriteAnimator>()?.Play("Completed");
    }

    private void AddMessage(string finder, string name, int value) {
        if (!_messages.TryGetValue(finder, out var message)) {
            _messages[finder] = message = new Message();
        }

        message.Time = Time.time;

        var text = GetName(name, value);
        var count = SharedItemTable.Counters.Contains(name) ? value : 1;
        var index = message.Items.FindIndex(item => item.Name == text);
        if (index >= 0) {
            count += message.Items[index].Count;
            message.Items.RemoveAt(index);
        }

        message.Items.Add((ItemIcons.Get(name, value), text, count));
    }

    /// <summary>
    /// Get the name that the game has for an item, in the language of the game.
    /// </summary>
    private static string GetName(string name, int value) {
        string key;
        if (name.StartsWith("gotCharm_")) {
            key = "CHARM_NAME_" + name.Substring("gotCharm_".Length);
            if (name == "gotCharm_40" && PlayerData.instance.grimmChildLevel == 5) {
                key += "_N";
            }
        } else if (!NameKeys.TryGetValue(name, out key)) {
            return name;
        } else if (SharedItemTable.Levels.ContainsKey(name) && name != SharedItemTable.RoyalCharmState) {
            key += value;
        }

        return GameLanguage.Get(key, "UI");
    }

    private static void Show(string finder, Message message) {
        var text = finder == "" ? "Others already had this" : $"Found by {finder}";

        var essence = GetName(SharedItemTable.Essence, 0);

        // Somebody who was away for a long time can get a lot at once
        var shown = message.Items.Count > ItemPopups.MaxRows ? ItemPopups.MaxRows - 1 : message.Items.Count;
        foreach (var item in message.Items.Take(shown)) {
            var number = item.Name == essence ? $"{item.Count} " : item.Count > 1 ? $"{item.Count} x " : "";
            UiManager.ItemPopups.Add(item.Icon, number + item.Name, text);
        }

        if (message.Items.Count > shown) {
            UiManager.ItemPopups.Add(null, $"{message.Items.Count - shown} more items", text);
        }

        Logger.Info($"{text}: {string.Join(", ", message.Items.Select(item => $"{item.Count} {item.Name}"))}");
    }
}
