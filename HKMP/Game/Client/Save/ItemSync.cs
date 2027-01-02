// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Server.Save;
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
    /// How long in seconds an open shop or a conversation with Cornifer is watched at most after the local player got
    /// something from another player, see <see cref="RefreshTrades"/>.
    /// </summary>
    private const float TradeTime = 60f;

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
        ["fragileHealth_unbreakable"] = "CHARM_NAME_23_G",
        ["fragileGreed_unbreakable"] = "CHARM_NAME_24_G",
        ["fragileStrength_unbreakable"] = "CHARM_NAME_25_G",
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
        [SharedItemTable.Essence] = "INV_NAME_DREAMCORE",
        ["hasMap"] = "INV_NAME_MAP",
        ["hasQuill"] = "INV_NAME_QUILL",
        ["hasPinBench"] = "PIN_NAME_BENCH",
        ["hasPinCocoon"] = "PIN_NAME_COCOON",
        ["hasPinDreamPlant"] = "PIN_NAME_DREAMPLANT",
        ["hasPinShop"] = "PIN_NAME_SHOP",
        ["hasPinSpa"] = "PIN_NAME_SPA",
        ["hasPinStag"] = "PIN_NAME_STAG",
        ["hasPinTram"] = "PIN_NAME_TRAM",
        ["hasPinGhost"] = "PIN_NAME_GHOST",
        ["hasMarker_r"] = "MARKER_R_NAME",
        ["hasMarker_b"] = "MARKER_B_NAME",
        ["hasMarker_y"] = "MARKER_Y_NAME",
        ["hasMarker_w"] = "MARKER_W_NAME",
        [SharedItemTable.Journal] = "INV_NAME_JOURNAL",
        // The first nail is the one that the player starts with
        [SharedItemTable.NailUpgrades] = "INV_NAME_NAIL"
    };

    /// <summary>
    /// The damage of the nail before upgrades, and what each upgrade adds.
    /// </summary>
    private const int BaseNailDamage = 5;
    private const int NailDamagePerUpgrade = 4;

    /// <summary>
    /// The upgrades of the nail that the Nailsmith has. After the last one he leaves his hut.
    /// </summary>
    private const int MaxNailUpgrades = 4;

    /// <summary>
    /// The room of the Nailsmith and his object, with the states of his conversation in which nobody talks to him.
    /// </summary>
    private const string NailsmithRoom = "Room_nailsmith";
    private const string NailsmithName = "Nailsmith";
    private static readonly string[] NailsmithQuietStates = ["Init", "Idle"];

    /// <summary>
    /// The room of Divine and her object, with the states of her conversation in which nobody talks to her. Also the states in
    /// which she asks for a charm or for Geo, and the variable with the charm that it is about, from 1 on in the order of
    /// <see cref="DivineCharms"/>.
    /// </summary>
    private const string DivineRoom = "Grimm_Divine";
    private const string DivineName = "Divine NPC";
    private const string DivineCharmVariable = "Current Charm";
    private static readonly string[] DivineQuietStates = ["Init", "Idle", "Poo Charm", "Spawn Ready"];
    private static readonly string[] DivineQuestionStates = [QuestionState, "Send Text 2"];
    private static readonly string[] DivineCharms = [
        "fragileHealth_unbreakable", "fragileGreed_unbreakable", "fragileStrength_unbreakable"
    ];

    /// <summary>
    /// The FSMs of a shop: the shop itself, the list of what it sells and the question whether to buy it. Also the states in
    /// which the shop is closed.
    /// </summary>
    private const string ShopFsm = "shop_control";
    private const string ShopListFsm = "Item List Control";
    private const string ShopConfirmFsm = "Confirm Control";
    private static readonly string[] ShopQuietStates = ["Init", "Set Figurehead", "Idle"];

    /// <summary>
    /// The states of the question whether to buy, before it can be answered.
    /// </summary>
    private static readonly string[] ShopConfirmStartStates = ["Init", "Set Text"];

    /// <summary>
    /// The variable of the conversation of Cornifer with the map that he sells, and that of the Nailsmith with how many
    /// upgrades the player had when it started.
    /// </summary>
    private const string CorniferMapVariable = "Got Map Bool";
    private const string NailsmithUpgradesVariable = "Upgrades Completed";

    /// <summary>
    /// The FSM of conversations and of doors with a question, their state in which they ask something with Yes and No, and the
    /// box for such questions.
    /// </summary>
    private const string ConversationFsm = "Conversation Control";
    private const string QuestionState = "Send Text";
    private const string QuestionBoxName = "Text YN";

    /// <summary>
    /// The time in seconds between checks whether another player opened the door in the room.
    /// </summary>
    private const float DoorCheckTime = 0.1f;

    private const string QuestionBoxFsm = "Dialogue Page Control";

    /// <summary>
    /// The rooms where something asks whether to use up one of something that is counted: the object that asks, what it asks
    /// for, and what the game stores when it was used there. These are all that the game has, besides the Nailsmith and
    /// shops: the doors to Jiji, the Royal Waterways and the Pleasure House, the coffin of the Godseeker, Jiji and Jinn.
    /// </summary>
    private static readonly Dictionary<string, (string Name, string Counter, string Mark)> Askers = new() {
        ["Town"] = ("Jiji Door", "simpleKeys", "jijiDoorUnlocked"),
        ["Ruins1_05b"] = ("Waterways Machine", "simpleKeys", "openedWaterwaysManhole"),
        ["Ruins2_04"] = ("Bathhouse Door/Inspect", "simpleKeys", "bathHouseOpened"),
        ["GG_Waterways"] = ("Godseeker Waterways/Coffin", "simpleKeys", "godseekerUnlocked"),
        ["Room_Ouiji"] = ("Jiji NPC", "rancidEggs", null),
        ["Room_Jinn"] = ("Jinn NPC", "rancidEggs", null)
    };

    /// <summary>
    /// The states of <see cref="Askers"/> from where they look how many the player has until they take one. Some then set the
    /// number that they saw minus one, so it must not change in between.
    /// </summary>
    private static readonly HashSet<string> AskingStates = [
        "Key?", "Got Key?", "Box Up YN", QuestionState, "Yes",
        // Jiji
        "Convo Choice", "Meet 1", "Meet 2", "Greet", "Has Shade?", "Check Location", "Found shade", "Not Found",
        "Shade Offered?", "First Offer", "Offer", "Have Eggs?", "Box Down 2",
        // Jinn
        "Has Egg?", "Has Egg? R", "Accept", "Box Up 3", "Accept Msg", "Accept Msg 2", "Box Down 3"
    ];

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
        /// The picture, name and number of each item, and what it is in PlayerData.
        /// </summary>
        public List<(Sprite Icon, string Name, int Count, string Key)> Items { get; } = [];
        public float Time { get; set; }

        /// <summary>
        /// The player that got or spent it, or an empty string if others had it before the rule was on.
        /// </summary>
        public string Finder { get; set; }

        /// <summary>
        /// Whether the other player spent these, so the local player lost them too.
        /// </summary>
        public bool IsSpent { get; set; }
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
    /// Whether the local player got something from another player that an open shop or Cornifer may still sell to them, since
    /// when, and the lists of shops and conversations that were already handled since then.
    /// </summary>
    private bool _isTradeStale;
    private float _tradeTime;
    private readonly HashSet<PlayMakerFSM> _handledTrades = [];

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
    /// When to check again whether another player opened the door in the room.
    /// </summary>
    private float _nextDoorCheck;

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
                value = Mathf.Max(0, value);

                var added = value - PlayerData.instance.GetIntInternal(name);
                if (added > 0 && !OnAdd(name, added)) {
                    return value - added;
                }

                if (added < 0 && SharedItemTable.Spendable.Contains(name)) {
                    OnSpend(name, -added);
                }
            } else {
                if (name == SharedItemTable.NailUpgrades) {
                    value = OnUpgradeNail(value);
                }

                OnSetMark(name, value);
                CheckUnlock(name, value);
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
                CheckUnlock(name, 1);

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
    /// The game of the local player took away something that is counted, such as a relic sold to Lemm. The server takes it
    /// from the others too if that kind is shared.
    /// </summary>
    private void OnSpend(string name, int amount) {
        if (!AreItemsOn.Invoke() || !SharedItemTable.TryGetIndex(name, out var index)) {
            return;
        }

        Logger.Info($"Spent {amount} {name}, telling the server");
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.ItemSpent,
            Key = index,
            Values = [Mathf.Min(amount, SharedItemTable.MaxSpent)]
        });
    }

    /// <summary>
    /// The Nailsmith of the local player upgrades the nail. An upgrade from another player that came in between would make it
    /// one too many, after which his conversation can not go on, so there are never more than he has.
    /// </summary>
    /// <returns>The number of upgrades that the player has now.</returns>
    private static int OnUpgradeNail(int value) {
        value = Mathf.Min(value, MaxNailUpgrades);

        // He sets the damage of the upgrade that he made just before this
        var pd = PlayerData.instance;
        var damage = BaseNailDamage + NailDamagePerUpgrade * value;
        if (pd.nailDamage < damage) {
            pd.nailDamage = damage;
            PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");
        }

        return value;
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

    private static PersistentItemKey GetKey(PersistentBoolItem item) => PersistentItemKey.Of(item);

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

        // In the order in which it happened, which can be another one than that of the messages
        var next = _grants.FindIndex(other => other.Id > grant.Id);
        _grants.Insert(next < 0 ? _grants.Count : next, grant);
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

        // Players who got the last upgrade from another player before the Nailsmith left for them too
        var pd = PlayerData.instance;
        if (pd.nailSmithUpgrades >= MaxNailUpgrades && !pd.nailsmithCliff && CanGive() && !IsTalkingToNailsmith()) {
            SendNailsmithAway();
            _sendChanges.Invoke();
        }

        CheckOpenedDoor();

        if (_grants.Count > 0 && CanGive()) {
            var isTaking = Object.FindObjectsOfType<PersistentBoolItem>().Any(IsTaking);
            var isTrading = _grants.Any(IsForTrade) && (IsTalkingToNailsmith() || IsTalkingToDivine() || IsShopOpen());
            var askedCounter = _grants.Any(IsForQuestion) ? GetAskedCounter() : null;
            if (isTrading) {
                CheckNailsmithQuestion();
                CheckDivineQuestion();
            }

            // What changes the same counted thing is given in order, so something spent that has to wait is never taken
            // after a later pickup, which would take that pickup from a player who had none to lose
            var waiting = new HashSet<string>();
            var given = new List<Grant>();
            foreach (var grant in _grants) {
                var counters = grant.Items.Select(item => item.Key).Where(SharedItemTable.Counters.Contains).ToList();
                if (!counters.Any(waiting.Contains) && CanGive(grant, isTaking, isTrading, askedCounter)) {
                    given.Add(grant);
                } else {
                    waiting.UnionWith(counters);
                }
            }

            foreach (var grant in given) {
                _grants.Remove(grant);
                try {
                    Give(grant);
                } catch (Exception e) {
                    Logger.Error($"Could not give shared item {grant.Id}:\n{e}");
                }
            }

            if (given.Count > 0) {
                _isTradeStale = true;
                _tradeTime = Time.time;
                _handledTrades.Clear();

                // These belong together: what the player has now, and that they got it
                _sendChanges.Invoke();
                foreach (var grant in given) {
                    _send.Invoke(new RoomEvent { Type = RoomEventType.ItemReceived, Key = grant.Id });
                }
            }
        }

        if (_isTradeStale && (RefreshTrades() || Time.time > _tradeTime + TradeTime)) {
            _isTradeStale = false;
        }

        foreach (var pair in _messages.Where(pair => Time.time > pair.Value.Time + MessageTime).ToList()) {
            _messages.Remove(pair.Key);
            Show(pair.Value);
        }
    }

    /// <summary>
    /// Whether the local player is in the game and alive.
    /// </summary>
    public static bool CanGive() {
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
    /// <param name="isTrading">Whether they talk to the Nailsmith or Divine, or have a shop open.</param>
    /// <param name="askedCounter">What they are asked to use up, or null.</param>
    private static bool CanGive(Grant grant, bool isTaking, bool isTrading, string askedCounter) {
        // What the Nailsmith, Divine, a shop or a door counts on must not change while the player is busy there, however long that
        // takes. Something spent after that is still taken away, so nothing is spent twice
        if (isTrading && IsForTrade(grant) || askedCounter != null && grant.Items.Any(item => item.Key == askedCounter)) {
            return false;
        }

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

    /// <summary>
    /// Whether a grant changes what the Nailsmith, Divine or a shop counts on: an upgrade of the nail, a charm that became
    /// unbreakable, or something that another player spent.
    /// </summary>
    private static bool IsForTrade(Grant grant) => grant.Items.Any(item =>
        item.Key == SharedItemTable.NailUpgrades || SharedItemTable.Unbreakable.ContainsKey(item.Key) || item.Value < 0
    );

    /// <summary>
    /// Whether a grant changes how many the local player has of something that they can be asked to use up.
    /// </summary>
    private static bool IsForQuestion(Grant grant) =>
        grant.Items.Any(item => Askers.Values.Any(asker => asker.Counter == item.Key));

    /// <summary>
    /// Get what the local player is being asked to use up, such as a Simple Key for a door. Says no for them if what is
    /// waiting for them leaves none of it, or if another player just used one for the same thing.
    /// </summary>
    /// <returns>The name of what is counted, or null if nothing asks for it now.</returns>
    private string GetAskedCounter() {
        if (!Askers.TryGetValue(global::GameManager.instance.sceneName ?? "", out var asker)) {
            return null;
        }

        var (name, counter, mark) = asker;
        var holder = GameObject.Find(name);
        var fsm = holder ? FSMUtility.LocateFSM(holder, ConversationFsm) : null;
        if (!fsm || !AskingStates.Contains(fsm.ActiveStateName)) {
            return null;
        }

        if (fsm.ActiveStateName == QuestionState) {
            var pd = PlayerData.instance;
            var count = _grants
                .SelectMany(grant => grant.Items)
                .Where(item => item.Key == counter)
                .Aggregate(pd.GetIntInternal(counter), (current, item) => Mathf.Max(0, current + item.Value));
            if (count == 0 || mark != null && pd.GetBoolInternal(mark)) {
                AnswerQuestionNo($"Another player used {counter}, not using one here");
            }
        }

        return counter;
    }

    /// <summary>
    /// The doors of <see cref="Askers"/> that another player opened with a Simple Key only looked open after entering the room
    /// again, so the local player could use another key on them. Open them right away, and say no for the local player if they
    /// are being asked for a key just then. The door to the Royal Waterways is opened with the other changes of the world.
    /// </summary>
    private void CheckOpenedDoor() {
        if (Time.time < _nextDoorCheck || !CanGive()) {
            return;
        }

        _nextDoorCheck = Time.time + DoorCheckTime;

        var sceneName = global::GameManager.instance.sceneName ?? "";
        if (!Askers.TryGetValue(sceneName, out var asker) || asker.Mark == null ||
            !PlayerData.instance.GetBoolInternal(asker.Mark)) {
            return;
        }

        var holder = GameObject.Find(asker.Name);
        var fsm = holder ? FSMUtility.LocateFSM(holder, ConversationFsm) : null;
        if (!fsm) {
            return;
        }

        if (fsm.ActiveStateName == QuestionState) {
            AnswerQuestionNo($"Another player opened {asker.Name}, not using {asker.Counter} here");
            return;
        }

        // After pressing up, the hero first walks to the door without control, while the door still looks idle. It gives the
        // control back at the end of its question, so opening it now would leave the hero without control for good
        if (HeroController.SilentInstance.controlReqlinquished) {
            return;
        }

        // The game turns this collider off itself for a door that is open
        var collider = holder.GetComponent<Collider2D>();
        if (fsm.ActiveStateName != "Idle" || !collider || !collider.enabled) {
            return;
        }

        switch (sceneName) {
            case "Town":
                collider.enabled = false;
                fsm.SetState("Tween Antic");
                break;
            case "Ruins2_04":
                collider.enabled = false;
                var door = holder.transform.parent;
                door.Find("Closed")?.gameObject.SetActive(false);
                door.Find("Open")?.gameObject.SetActive(true);
                if (door.Find("door_Ruin_Elevator")?.GetComponent<Collider2D>() is { } entrance) {
                    entrance.enabled = true;
                }

                break;
            case "GG_Waterways":
                // Shows the Godseeker like when entering the room again
                fsm.SetState("Inactive");
                break;
        }
    }

    /// <summary>
    /// Say no for the local player when the Nailsmith asks whether to buy an upgrade that they get from another player as soon
    /// as they are done talking to him.
    /// </summary>
    private void CheckNailsmithQuestion() {
        var fsm = GetNailsmithFsm();
        if (!fsm || fsm.ActiveStateName != QuestionState ||
            fsm.FsmVariables.FindFsmInt(NailsmithUpgradesVariable) is not { } upgrades) {
            return;
        }

        if (_grants.Any(grant => grant.Items.Any(item =>
                item.Key == SharedItemTable.NailUpgrades && item.Value > upgrades.Value
            ))) {
            AnswerQuestionNo($"Getting nail upgrade {upgrades.Value + 1} from another player, not buying it");
        }
    }

    /// <summary>
    /// Say no for the local player when Divine asks for a charm, or for the Geo for it, that they get from another player as
    /// soon as they are done talking to her.
    /// </summary>
    private void CheckDivineQuestion() {
        var fsm = GetDivineFsm();
        if (!fsm || !DivineQuestionStates.Contains(fsm.ActiveStateName) ||
            fsm.FsmVariables.FindFsmInt(DivineCharmVariable) is not { Value: >= 1 and <= 3 } number) {
            return;
        }

        var name = DivineCharms[number.Value - 1];
        if (_grants.Any(grant => grant.Items.Any(item => item.Key == name))) {
            AnswerQuestionNo($"Getting {name} from another player, not buying it");
        }
    }

    /// <summary>
    /// Whether a shop is open, such as that of Iselda or Lemm.
    /// </summary>
    private static bool IsShopOpen() => Object.FindObjectsOfType<PlayMakerFSM>()
        .Any(fsm => fsm.FsmName == ShopFsm && !ShopQuietStates.Contains(fsm.ActiveStateName));

    /// <summary>
    /// A shop that is open shows what the local player could buy when it opened, and Cornifer asks whether to buy his map.
    /// Show the shop again without what they got from another player just now, and say no for them when they are asked to
    /// buy that, so nobody pays for what they already have. Tried again in the next frames while a shop or question is busy,
    /// at most for <see cref="TradeTime"/>.
    /// </summary>
    /// <returns>Whether that is done, or there was nothing to do.</returns>
    private bool RefreshTrades() {
        var pd = PlayerData.instance;
        var isDone = true;
        foreach (var fsm in Object.FindObjectsOfType<PlayMakerFSM>()) {
            if (fsm.FsmName == ShopFsm && !ShopQuietStates.Contains(fsm.ActiveStateName)) {
                isDone &= RefreshShop(fsm, pd);
            } else if (fsm.FsmName == ConversationFsm && fsm.ActiveStateName != "Idle" &&
                       !_handledTrades.Contains(fsm) &&
                       fsm.FsmVariables.FindFsmString(CorniferMapVariable)?.Value is { Length: > 0 } mapName &&
                       pd.GetBoolInternal(mapName)) {
                // He checked whether he can sell it when the conversation started, so wait for his question
                if (fsm.ActiveStateName == QuestionState &&
                    AnswerQuestionNo($"Already got {mapName} from another player, not buying it from Cornifer")) {
                    _handledTrades.Add(fsm);
                } else {
                    isDone = false;
                }
            }
        }

        return isDone;
    }

    /// <summary>
    /// Show an open shop again without what the local player has now.
    /// </summary>
    /// <returns>Whether that is done, or the shop does that itself.</returns>
    private bool RefreshShop(PlayMakerFSM shop, PlayerData pd) {
        var fsms = shop.GetComponentsInChildren<PlayMakerFSM>();
        var list = fsms.FirstOrDefault(fsm => fsm.FsmName == ShopListFsm);
        var confirm = fsms.FirstOrDefault(fsm => fsm.FsmName == ShopConfirmFsm);

        // The question whether to buy is not ready to be answered yet
        if (confirm && ShopConfirmStartStates.Contains(confirm.ActiveStateName)) {
            return false;
        }

        // The list starts at the item that the shop remembers from before the question, which can be past the end when the
        // list is shorter now. The shop gets stuck on that, so start at the top
        if ((!list || list.ActiveStateName == "Idle") && shop.FsmVariables.FindFsmInt("Current Item") is { } currentItem) {
            currentItem.Value = 0;
        }

        // After the question, the shop builds its list again by itself
        if (confirm && confirm.ActiveStateName == "Listen") {
            if (confirm.FsmVariables.FindFsmString("PD Bool Name")?.Value is { Length: > 0 } boolName &&
                pd.GetBool(boolName)) {
                Logger.Info($"Already got {boolName} from another player, not buying it");
                AnswerNo(confirm, confirm.gameObject);
            }

            return true;
        }

        // Without a list, the shop is still talking and builds the list later
        if (!list || _handledTrades.Contains(list)) {
            return true;
        }

        // Not while it moves to another item
        if (list.ActiveStateName != "Idle") {
            return false;
        }

        // Like after a purchase: it builds the list again
        list.SetState("Init");
        _handledTrades.Add(list);
        return true;
    }

    /// <summary>
    /// Say no for the local player in the box with a question, such as when Cornifer asks whether to buy a map that they got
    /// from another player while he talked.
    /// </summary>
    /// <param name="reason">Why, for the log.</param>
    /// <returns>Whether that is done, not while the question is still being written.</returns>
    private static bool AnswerQuestionNo(string reason) {
        var question = Object.FindObjectsOfType<PlayMakerFSM>().FirstOrDefault(fsm =>
            fsm.FsmName == QuestionBoxFsm && fsm.gameObject.name == QuestionBoxName
        );
        if (!question || question.ActiveStateName != "Ready for Input") {
            return false;
        }

        Logger.Info(reason);
        AnswerNo(question, question.FsmVariables.FindFsmGameObject("UI List")?.Value);
        return true;
    }

    /// <summary>
    /// Choose No in a question with Yes and No, like the player does.
    /// </summary>
    /// <param name="question">The FSM that waits for the choice.</param>
    /// <param name="choices">The object with the list of choices.</param>
    private static void AnswerNo(PlayMakerFSM question, GameObject choices) {
        var list = choices ? FSMUtility.LocateFSM(choices, "ui_list") : null;
        if (!list) {
            return;
        }

        list.FsmVariables.GetFsmInt("Current Item").Value = list.FsmVariables.GetFsmInt("Cancel Item").Value;
        question.SendEvent("UI SELECTION MADE");
    }

    private static IEnumerable<PersistentBoolItem> FindObjects(PersistentItemKey key) =>
        Object.FindObjectsOfType<PersistentBoolItem>(true)
            .Where(item => GetKey(item) == key);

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
        var hasCounter = grant.Items.Any(item => SharedItemTable.Counters.Contains(item.Key) && item.Value > 0);

        // Who bought the same upgrade of the nail in the meantime already paid for it
        var hasUpgrade = grant.Items.Any(item =>
            item.Key == SharedItemTable.NailUpgrades && PlayerData.instance.GetIntInternal(item.Key) >= item.Value
        );

        foreach (var item in grant.Items) {
            Logger.Info($"Got shared item {grant.Id} from {grant.Finder}: {item.Key} {item.Value}");

            if (SharedItemTable.Counters.Contains(item.Key) && item.Value < 0) {
                var spent = hasUpgrade ? 0 : Spend(item.Key, -item.Value);
                if (spent > 0) {
                    AddMessage(grant.Finder, item.Key, -spent);
                }
            } else if (SharedItemTable.Counters.Contains(item.Key) &&
                       CoopGuest.IsInStrength(item.Key, item.Value, grant.Time)) {
                Logger.Info($"Player 2 already has {item.Key} {item.Value} from player 1");
            } else if (SharedItemTable.Counters.Contains(item.Key)) {
                Add(item.Key, item.Value);
                AddMessage(grant.Finder, item.Key, item.Value);
            } else {
                if (SetValue(item.Key, item.Value) && !hasCounter && !SharedItemTable.Silent.Contains(item.Key)) {
                    AddMessage(grant.Finder, item.Key, item.Value);
                }

                RemoveObjectsWith(item.Key);
            }
        }
    }

    /// <summary>
    /// The local player takes an object of a randomized world. What is in it goes to the others like any other item.
    /// </summary>
    /// <param name="key">The object.</param>
    /// <param name="name">The item that is in it, by its name in PlayerData.</param>
    /// <returns>Whether the player got it now, and not from another player before.</returns>
    public bool TakeRandomized(PersistentItemKey key, string name) {
        if (!SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(key, out var index)) {
            GiveItem(name);
            return true;
        }

        if (_given.Contains(index)) {
            Logger.Info($"Already got this from another player: {key}");
            return false;
        }

        // These belong together: that the object is taken, and what the player has now
        _sendTaken.Invoke(index, key);
        if (SharedItemTable.Counters.Contains(name)) {
            SendFound(index, name, 1);
        }

        var isNew = GiveItem(name);
        _sendChanges.Invoke();
        return isNew;
    }

    /// <summary>
    /// Give the local player one item, with everything that the game does then.
    /// </summary>
    /// <returns>Whether the player did not have it yet.</returns>
    public static bool GiveItem(string name) {
        if (TryGetGeo(name, out var geo)) {
            HeroController.instance.AddGeo(geo);
            return true;
        }

        // Each place with the same spell gives another level. Counted and not added, because the one of another player can
        // come before it is known which place it is from
        if (name.EndsWith("Level")) {
            return SetValue(name, RandomGivers.CountTaken(name));
        }

        if (name == RandomizerLogic.Grub) {
            var pd = PlayerData.instance;
            pd.grubsCollected = Mathf.Max(pd.grubsCollected, RandomGivers.CountTaken(name));
            return true;
        }

        if (SharedItemTable.Counters.Contains(name)) {
            Add(name, 1);
            return true;
        }

        return SetValue(name, 1);
    }

    private static bool TryGetGeo(string name, out int geo) {
        geo = 0;
        return name.StartsWith(RandomizerLogic.GeoPrefix) &&
               int.TryParse(name.Substring(RandomizerLogic.GeoPrefix.Length), out geo);
    }

    /// <summary>
    /// Get the level that the local player has of an item with levels, 1 for others.
    /// </summary>
    public static int GetCurrentValue(string name) =>
        name.EndsWith("Level") ? Mathf.Clamp(PlayerData.instance.GetIntInternal(name), 1, 2) : 1;

    /// <summary>
    /// Get the level that the local player would have after getting an item with levels, 1 for others.
    /// </summary>
    public static int GetNextValue(string name) =>
        name.EndsWith("Level") ? Mathf.Clamp(PlayerData.instance.GetIntInternal(name) + 1, 1, 2) : 1;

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
                    // The new mask fills up the health, and the display only shows that when it is told
                    HeroController.instance.MaxHealth();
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
    /// Take away something that is counted, because another player spent it. Never below zero, for players who had less
    /// before the rule was on.
    /// </summary>
    /// <returns>How many the player lost.</returns>
    private static int Spend(string name, int amount) {
        var pd = PlayerData.instance;
        var current = pd.GetIntInternal(name);
        var spent = Mathf.Max(0, Mathf.Min(amount, current));
        pd.SetIntInternal(name, current - spent);
        return spent;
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

            if (name == SharedItemTable.NailUpgrades) {
                UpgradeNail(value);
                return true;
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

        if (SharedItemTable.Unbreakable.TryGetValue(name, out var unbreakable)) {
            MakeUnbreakable(unbreakable.Charm, unbreakable.Given);
        } else if (DerivedData.AllowedNames.TryGetValue(name, out var allowedName)) {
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

            // The game only looks for the lantern when a room starts, so a dark room would stay dark until the next one
            var vignetteFsm = HeroController.instance.vignetteFSM;
            if (HeroController.instance.wieldingLantern && vignetteFsm && vignetteFsm.ActiveStateName == "Idle") {
                vignetteFsm.SetState("Dark Lev Check");
            }
        } else if (name == "hasAcidArmour") {
            // Acid in the room becomes safe
            PlayMakerFSM.BroadcastEvent("GET ACID ARMOUR");
        } else if (SharedItemTable.AreaMaps.ContainsKey(name) || name.StartsWith("hasPin")) {
            UpdateMap(name);
        } else if (name.StartsWith("hasMarker")) {
            pd.hasMarker = true;
        }

        return SharedItemTable.OneTime.Contains(name);
    }

    /// <summary>
    /// Show a new map or pin on the map, like the shop of Iselda does when it sells one.
    /// </summary>
    private static void UpdateMap(string name) {
        var pd = PlayerData.instance;
        var isPin = name.StartsWith("hasPin");
        if (isPin) {
            pd.hasPin = true;
        } else {
            // Without this, the map does not open at all
            pd.hasMap = true;
            global::GameManager.instance.CheckAllMaps();
        }

        var gameMap = global::GameManager.instance.gameMap;
        if (gameMap && gameMap.GetComponent<GameMap>() is { } map) {
            map.SetupMap(isPin);
        }
    }

    /// <summary>
    /// Give the nail of an upgrade like the Nailsmith does, without the cost. The nail never gets worse.
    /// </summary>
    private static void UpgradeNail(int upgrades) {
        var pd = PlayerData.instance;
        upgrades = Mathf.Min(upgrades, MaxNailUpgrades);
        pd.nailSmithUpgrades = upgrades;
        pd.nailDamage = Mathf.Max(pd.nailDamage, BaseNailDamage + NailDamagePerUpgrade * upgrades);
        pd.honedNail = true;

        // The attacks of the knight read the damage again
        PlayMakerFSM.BroadcastEvent("UPDATE NAIL DAMAGE");

        if (upgrades == MaxNailUpgrades) {
            SendNailsmithAway();
        }
    }

    /// <summary>
    /// Get the FSM of the conversation with the Nailsmith in his hut, if the local player is there and he did not leave.
    /// </summary>
    private static PlayMakerFSM GetNailsmithFsm() {
        var gameManager = global::GameManager.instance;
        if (!gameManager || gameManager.sceneName != NailsmithRoom) {
            return null;
        }

        var nailsmith = GameObject.Find(NailsmithName);
        return nailsmith ? FSMUtility.LocateFSM(nailsmith, ConversationFsm) : null;
    }

    /// <summary>
    /// Whether the local player talks to the Nailsmith in his hut right now.
    /// </summary>
    private static bool IsTalkingToNailsmith() {
        var fsm = GetNailsmithFsm();
        return fsm && !NailsmithQuietStates.Contains(fsm.ActiveStateName);
    }

    /// <summary>
    /// After the last upgrade, the Nailsmith leaves his hut for the cliff, like he does after his own last upgrade. Without
    /// this, talking to him gets stuck, because he has nothing left to offer.
    /// </summary>
    private static void SendNailsmithAway() {
        PlayerData.instance.SetBoolInternal("nailsmithCliff", true);
        Logger.Info("The Nailsmith has made every upgrade, he leaves his hut");

        // If the player is in his hut, he checks again whether he is still there
        var fsm = GetNailsmithFsm();
        if (fsm && fsm.ActiveStateName == "Idle") {
            fsm.SetState("Idle");
        }
    }

    /// <summary>
    /// Get the FSM of the conversation with Divine in her tent, if the local player is there.
    /// </summary>
    private static PlayMakerFSM GetDivineFsm() {
        var gameManager = global::GameManager.instance;
        if (!gameManager || gameManager.sceneName != DivineRoom) {
            return null;
        }

        var divine = GameObject.Find(DivineName);
        return divine ? FSMUtility.LocateFSM(divine, ConversationFsm) : null;
    }

    /// <summary>
    /// Whether the local player talks to Divine right now. Not while the charm that she made lies in front of her.
    /// </summary>
    private static bool IsTalkingToDivine() {
        var fsm = GetDivineFsm();
        return fsm && !DivineQuietStates.Contains(fsm.ActiveStateName);
    }

    /// <summary>
    /// Give a charm that Divine made unbreakable. It is whole again if it was broken, and Divine does not ask for Geo any more
    /// if she has the one of the local player.
    /// </summary>
    private static void MakeUnbreakable(int id, string givenName) {
        var pd = PlayerData.instance;
        pd.SetBoolInternal("brokenCharm_" + id, false);
        pd.SetBoolInternal(givenName, false);
        AddCharm(id);

        // If a broken heart is worn, its masks come back at the next bench, like when Leg Eater repairs it. Giving them now
        // would heal the player
        PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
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

        var place = RandomizerData.GetPlace(key.Id, key.SceneName);
        var isNew = !RandomGivers.IsTaken(place);
        _setTaken.Invoke(key);

        RandomGivers.OpenGates();
        if (isNew && RandomPickups.Data?.Placements.TryGetValue(place, out var placed) == true) {
            // Everyone gets the Geo of a place. A spell that came before it was known from which place has its level now
            if (TryGetGeo(placed, out _)) {
                GiveItem(placed);
                UiManager.ItemPopups?.Add(ItemIcons.Get(placed, 1), GetName(placed, 1), "Found by a friend");
            } else if (placed.EndsWith("Level")) {
                GiveItem(placed);
            }
        }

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
        // What another player spent is shown apart from what they found
        var isSpent = value < 0;
        var messageKey = isSpent ? "-" + finder : finder;
        if (!_messages.TryGetValue(messageKey, out var message)) {
            _messages[messageKey] = message = new Message { Finder = finder, IsSpent = isSpent };
        }

        message.Time = Time.time;

        var text = GetName(name, value);
        var count = SharedItemTable.Counters.Contains(name) ? Mathf.Abs(value) : 1;
        var index = message.Items.FindIndex(item => item.Name == text);
        if (index >= 0) {
            count += message.Items[index].Count;
            message.Items.RemoveAt(index);
        }

        // Of something that gets better, only the best that the player got now
        if (SharedItemTable.Levels.ContainsKey(name)) {
            message.Items.RemoveAll(item => item.Key == name);
        }

        message.Items.Add((ItemIcons.Get(name, Mathf.Abs(value)), text, count, name));
    }

    /// <summary>
    /// Get the name that the game has for an item, in the language of the game.
    /// </summary>
    public static string GetName(string name, int value) {
        if (TryGetGeo(name, out var geo)) {
            return geo + " Geo";
        }

        if (name == RandomizerLogic.Grub) {
            return "Grub";
        }

        string key;
        if (name.StartsWith("gotCharm_")) {
            key = "CHARM_NAME_" + name.Substring("gotCharm_".Length);
            if (name == "gotCharm_40" && PlayerData.instance.grimmChildLevel == 5) {
                key += "_N";
            }
        } else if (SharedItemTable.AreaMaps.TryGetValue(name, out var areaKey)) {
            return GetMapName(areaKey);
        } else if (!NameKeys.TryGetValue(name, out key)) {
            return name;
        } else if (name == SharedItemTable.NailUpgrades) {
            key += value + 1;
        } else if (SharedItemTable.Levels.ContainsKey(name) && name != SharedItemTable.RoyalCharmState) {
            key += value;
        }

        return GameLanguage.Get(key, "UI");
    }

    /// <summary>
    /// Get the description that the game has for an item in the inventory, in the language of the game.
    /// </summary>
    public static string GetDescription(string name, int value) {
        if (TryGetGeo(name, out _)) {
            return "Costs Geo, gives Geo.";
        }

        if (name == RandomizerLogic.Grub) {
            return "A lost grub. It goes home to the Grubfather.";
        }

        var key = name.StartsWith("gotCharm_") ? "CHARM_DESC_" + name.Substring("gotCharm_".Length) :
            NameKeys.TryGetValue(name, out var nameKey) ? nameKey.Replace("_NAME_", "_DESC_") : "";
        if (name.EndsWith("Level")) {
            key += value;
        }

        return key == "" ? "" : GameLanguage.Get(key, "UI");
    }

    /// <summary>
    /// Whether the game is in English, the language of the texts of the mod.
    /// </summary>
    private static bool IsEnglish() => GameLanguage.CurrentLanguage().ToString() == "EN";

    /// <summary>
    /// Get the name of the map of an area, such as "Greenpath Map". The game has no such names, only the area and "Map", so
    /// in other languages it is the name of the area with the word of the game for a map.
    /// </summary>
    private static string GetMapName(string areaKey) {
        var area = GameLanguage.Get(areaKey, "UI");
        return IsEnglish() ? area + " Map" : $"{area} ({GameLanguage.Get("INV_NAME_MAP", "UI")})";
    }

    /// <summary>
    /// Get the name of a Stag Station, in other languages the one in the menu of the Stag.
    /// </summary>
    private static string GetStationName((string Name, string MenuKey) station) =>
        IsEnglish() ? station.Name : GameLanguage.Get(station.MenuKey, "StagMenu");

    /// <summary>
    /// Tell the others when the local player unlocks something in the world, such as a Stag Station, or upgrades the nail.
    /// Only what the game of the local player does itself gets here: values from the server, a loaded save and shared items
    /// are set without this.
    /// </summary>
    private void CheckUnlock(string name, int value) {
        var gameManager = global::GameManager.instance;
        if (!SharedItemTable.IsAnnounced(name) || !HeroController.SilentInstance || !gameManager ||
            gameManager.gameState == GameState.MAIN_MENU || !SharedItemTable.TryGetIndex(name, out var index)) {
            return;
        }

        var pd = PlayerData.instance;
        if (name == SharedItemTable.NailUpgrades ? value <= pd.GetIntInternal(name) : pd.GetBoolInternal(name)) {
            return;
        }

        Logger.Info($"Unlocked {name} {value}, telling the others");
        _send.Invoke(new RoomEvent { Type = RoomEventType.Unlock, Key = index, Values = [value] });
    }

    /// <summary>
    /// Show that another player unlocked something in the world, upgraded the nail or freed a grub.
    /// </summary>
    public void ApplyUnlock(RoomEvent roomEvent) {
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue((ushort) roomEvent.Key, out var name) ||
            roomEvent.Values.Length < 2) {
            return;
        }

        var value = (int) roomEvent.Values[0];
        var isShared = roomEvent.Values[1] > 0;
        var player = roomEvent.Text;
        string title, text;
        Sprite icon;
        if (SharedItemTable.StagStations.TryGetValue(name, out var station)) {
            title = GetStationName(station);
            text = isShared ? $"{player} opened it \u2014 you can travel there too" : $"Opened by {player}";
            icon = ItemIcons.Get(ItemIcons.StagStation, 0);
        } else if (SharedItemTable.AreaMaps.TryGetValue(name, out var areaKey)) {
            title = GetMapName(areaKey);
            text = $"{player} got this map. Maps are not shared";
            icon = ItemIcons.Get(name, 1);
        } else if (name == SharedItemTable.NailUpgrades) {
            title = GetName(name, value);
            text = isShared ? GetNailText(player) : $"{player} upgraded the nail. Upgrades are not shared";
            icon = ItemIcons.Get(name, value);
        } else if (name == ServerSaveData.GrubsVarName) {
            title = $"Grub freed ({value}/{SharedItemTable.MaxGrubs})";
            text = $"Freed by {player}";
            icon = ItemIcons.Get(ItemIcons.Grub, 0);
        } else {
            return;
        }

        UiManager.ItemPopups.Add(icon, title, text, player);
        Logger.Info($"{title}: {text}");
    }

    /// <summary>
    /// The text under an upgrade of the nail that the local player got from another player.
    /// </summary>
    private static string GetNailText(string player) => $"{player} upgraded the nail \u2014 yours is upgraded too";

    private static void Show(Message message) {
        var finder = message.Finder;
        var text = finder == "" ? "Others already had this" : $"Found by {finder}";
        if (message.IsSpent) {
            var isSold = message.Items.All(item => item.Key.StartsWith("trinket"));
            var isOne = message.Items.Count == 1 && message.Items[0].Count == 1;
            text = $"{finder} {(isSold ? "sold" : "used")} {(isOne ? "it" : "them")} \u2014 yours {(isOne ? "is" : "are")} gone too";
        }

        var essence = GetName(SharedItemTable.Essence, 0);

        // Somebody who was away for a long time can get a lot at once
        var shown = message.Items.Count > ItemPopups.MaxRows ? ItemPopups.MaxRows - 1 : message.Items.Count;
        foreach (var item in message.Items.Take(shown)) {
            var number = item.Name == essence ? $"{item.Count} " : item.Count > 1 ? $"{item.Count} x " : "";
            var itemText = item.Key == SharedItemTable.NailUpgrades && finder != "" ? GetNailText(finder) : text;
            UiManager.ItemPopups.Add(item.Icon, number + item.Name, itemText, finder);
        }

        if (message.Items.Count > shown) {
            UiManager.ItemPopups.Add(null, $"{message.Items.Count - shown} more items", text, finder);
        }

        Logger.Info($"{text}: {string.Join(", ", message.Items.Select(item => $"{item.Count} {item.Name}"))}");
    }
}
