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
#if GAME_12620
using GameLanguage = TeamCherry.Localization.Language;
#else
using GameLanguage = Language.Language;
#endif
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Randomizer;

/// <summary>
/// The places of a randomized world that are not an object with a stored state: where the abilities, spells and nail arts are,
/// what the shops and the Seer have, grubs and bosses.
/// <br/>
/// What gives an ability also checks in many ways whether the player has it: it is gone then, or a door is open. In a randomized
/// world that has to be about the place and not about the ability. So there, the name of the ability is replaced by the name of
/// the place, for which <see cref="PlayerData"/> says whether it was taken, and which is taken by setting it.
/// </summary>
internal static class RandomGivers {
    /// <summary>
    /// How often to look for opened grub bottles and defeated bosses, and how long after that a player gets what was there, in
    /// seconds. In that time, a player who already got it from another player learns that.
    /// </summary>
    private const float CheckTime = 1f;
    private const float GiveTime = 3f;

    /// <summary>
    /// How long to wait after entering the game or a room, in seconds.
    /// </summary>
    private const float SettleTime = 6f;

    /// <summary>
    /// What an item in a shop costs at most. A key item can be in every shop, also when the player just started.
    /// </summary>
    private const int MaxPrice = 400;

    /// <summary>
    /// The start of the names for the names, descriptions and prices of items in shops.
    /// </summary>
    private const string TextPrefix = "EASYHKMP_RANDOM_";
    private const string DescriptionPrefix = TextPrefix + "DESC_";
    private const string PricePrefix = TextPrefix + "PRICE_";

    private const string MessageEndEvent = "GET ITEM MSG END";
    private const string GrubPlace = RandomizerLogic.MadeUpPrefix + "Grub Bottle";
    private const string GrubBottle = "Grub Bottle";
    private const string CollectorRoom = "Ruins2_11";

    /// <summary>
    /// The rooms in which an ability means that the place was taken. For a spell, the value that it has after that.
    /// </summary>
    private static readonly (string Name, string Place, int Level, string[] Scenes)[] Givers = [
        ("hasDoubleJump", "hasDoubleJump|Abyss_21", 0, ["Abyss_18", "Abyss_19", "Abyss_20", "Abyss_21"]),
        ("hasSuperDash", "hasSuperDash|Mines_31", 0, ["Mines_31"]),
        ("hasShadowDash", "hasShadowDash|Abyss_10", 0, ["Abyss_10"]),
        ("hasDreamNail", "hasDreamNail|Dream_Nailcollection", 0, [
            "Dream_Nailcollection", "RestingGrounds_04", "RestingGrounds_02", "Crossroads_46b"
        ]),
        ("hasCyclone", "hasCyclone|Room_nailmaster", 0, ["Room_nailmaster"]),
        ("hasDashSlash", "hasDashSlash|Room_nailmaster_02", 0, ["Room_nailmaster_02"]),
        ("hasUpwardSlash", "hasUpwardSlash|Room_nailmaster_03", 0, ["Room_nailmaster_03"]),
        ("fireballLevel", "fireballLevel 1|Crossroads_ShamanTemple", 1, ["Crossroads_ShamanTemple"]),
        ("fireballLevel", "fireballLevel 2|Ruins1_31b", 2, ["Ruins1_31b"]),
        ("quakeLevel", "quakeLevel 1|Ruins1_24", 1, ["Ruins1_24"]),
        ("quakeLevel", "quakeLevel 2|Mines_35", 2, ["Mines_35"]),
        ("screamLevel", "screamLevel 1|Room_Fungus_Shaman", 1, ["Room_Fungus_Shaman"]),
        ("screamLevel", "screamLevel 2|Abyss_12", 2, ["Abyss_12"])
    ];

    /// <summary>
    /// Rooms of <see cref="Givers"/> where only the change of the landscape is about the place. Dream warriors look for the Dream
    /// Nail itself.
    /// </summary>
    private static readonly string[] ShiftScenes = ["RestingGrounds_02", "Crossroads_46b"];

    /// <summary>
    /// The states in which the Seer gives something that the randomizer knows, by the name of the place.
    /// </summary>
    private static readonly Dictionary<string, string> SeerStates = new() {
        ["Get Relic2"] = "Seer Seal",
        ["Get Ore"] = "Seer Ore",
        ["Get Charm"] = "Seer Charm",
        ["Get Vessel Frag"] = "Seer Vessel",
        ["Get Relic4"] = "Seer Egg",
        ["Get Mask Frag"] = "Seer Mask"
    };
    /// <summary>
    /// Makes a gate disappear when the player has Desolate Dive.
    /// </summary>
    private const string GateFsm = "Destroy if Quake";

    private const string SeerObject = "Dream Moth";
    private const string SeerScene = "RestingGrounds_07";
    private const string SeerFsm = "Conversation Control";
    private const string SeerDoneState = "Talk Finish";

    /// <summary>
    /// The places in shops by what is sold there in the normal game. Some shops have a second stock with the same things.
    /// </summary>
    private static readonly Dictionary<string, string> ShopPlaces = RandomizerLogic.Places
        .Select(place => place.Name)
        .Where(name => name.StartsWith(RandomizerLogic.MadeUpPrefix) &&
                       RandomizerLogic.ShopScenes.Contains(ToKey(name).SceneName))
        .ToDictionary(name => ToKey(name).Id.Substring(RandomizerLogic.MadeUpPrefix.Length));

    /// <summary>
    /// The changed items of shops by the item that the game has, and how many were made.
    /// </summary>
    private static readonly Dictionary<GameObject, GameObject> ShopItems = new();

    /// <summary>
    /// The places that wait to be given, with when it was seen that they are free.
    /// </summary>
    private static readonly Dictionary<string, float> Waiting = new();

    private static float _nextCheck;
    private static float _settleTime;

    private static RandomizerData Data => RandomPickups.Data;

    /// <summary>
    /// Register the hooks, which stay for as long as the game runs.
    /// </summary>
    public static void Initialize() {
        On.PlayerData.GetBool += (orig, self, name) => IsPlace(name) ? IsTaken(name) : orig(self, name);
        On.PlayerData.SetBool += (orig, self, name, value) => {
            if (!IsPlace(name)) {
                orig(self, name, value);
            } else if (value) {
                TakePlace(name);
            }
        };
        On.PlayerData.GetInt += (orig, self, name) => IsPlace(name) ? GetLevel(name) : orig(self, name);
        On.PlayerData.SetInt += (orig, self, name, value) => {
            if (!IsPlace(name)) {
                orig(self, name, value);
            } else {
                TakePlace(name);
            }
        };

        On.ShopMenuStock.SpawnStock += (orig, self) => {
            ChangeShop(self);
            orig(self);
        };
        On.ShopMenuStock.StockLeft += (orig, self) => {
            ChangeShop(self);
            return orig(self);
        };
        On.ShopMenuStock.BuildItemList += (orig, self) => {
            ChangeShop(self);
            orig(self);
        };
        Modding.ModHooks.LanguageGetHook += GetText;

        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, _) => Settle();
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Wait a while before giving what is at grubs and bosses, until it is known what the player has.
    /// </summary>
    public static void Settle() {
        _settleTime = Time.time + SettleTime;
        Waiting.Clear();
    }

    private static bool IsPlace(string name) =>
        name != null && name.StartsWith(RandomizerLogic.MadeUpPrefix, StringComparison.Ordinal);

    private static PersistentItemKey ToKey(string place) {
        var separator = place.LastIndexOf('|');
        return new PersistentItemKey { Id = place.Substring(0, separator), SceneName = place.Substring(separator + 1) };
    }

    /// <summary>
    /// Whether the local player took a place, or another player did and shared it.
    /// </summary>
    public static bool IsTaken(string place) {
        var key = ToKey(place);
        return SceneData.instance.FindMyState(new PersistentBoolData { id = key.Id, sceneName = key.SceneName }) is
            { activated: true };
    }

    /// <summary>
    /// Get how many places with an item were taken.
    /// </summary>
    public static int CountTaken(string item) =>
        Data?.Placements.Count(placement => placement.Value == item && IsTaken(placement.Key)) ?? 0;

    /// <summary>
    /// Get the level that the spell of a place has for what is in that room: the one that it gives, or the one before.
    /// </summary>
    private static int GetLevel(string place) {
        var giver = Givers.FirstOrDefault(giver => RandomizerLogic.MadeUpPrefix + giver.Place == place);
        return IsTaken(place) ? giver.Level : giver.Level - 1;
    }

    private static void TakePlace(string place) {
        var key = ToKey(place);
        if (Data != null && Data.TryGet(key.Id, key.SceneName, out var item) && !IsTaken(place)) {
            RandomPickups.Take(null, key, item);
        }
    }

    /// <summary>
    /// Open the gates of the Soul Sanctum if what Soul Master leaves behind was taken. In the normal game, the player leaves
    /// through the floor with Desolate Dive and the gates are only gone when they come back.
    /// </summary>
    public static void OpenGates() {
        if (Data == null || !IsTaken(RandomizerData.GetPlace(RandomizerLogic.MadeUpPrefix + "quakeLevel 1", "Ruins1_24"))) {
            return;
        }

        foreach (var fsm in UnityEngine.Object.FindObjectsOfType<PlayMakerFSM>()) {
            if (fsm.FsmName == GateFsm && fsm.ActiveStateName == "Check") {
                fsm.SetState("Check");
            }
        }
    }

    /// <summary>
    /// Change an FSM if it belongs to one of the places. Does nothing if it was already changed.
    /// </summary>
    public static void Patch(PlayMakerFSM fsm) {
        var sceneName = fsm.gameObject.scene.name ?? "";

        switch (fsm.FsmName) {
            case "Blocker Control":
                // These close their shell when the player comes near and can only be defeated with a spell from far away.
                // They block the way to Greenpath, where a player can have none
                foreach (var action in fsm.FsmStates.SelectMany(state => state.Actions).OfType<SetInvincible>()) {
                    action.Invincible = false;
                }

                if (fsm.GetComponent<HealthManager>() is { } healthManager) {
                    healthManager.IsInvincible = false;
                }

                return;
            case "Bottle Control":
                PatchBottle(fsm, sceneName);
                return;
            case SeerFsm when sceneName == SeerScene && fsm.gameObject.name == SeerObject:
                PatchSeer(fsm);
                return;
        }

        foreach (var (name, place, _, scenes) in Givers) {
            if (Array.Exists(scenes, scene => IsScene(sceneName, scene)) &&
                Data.Placements.ContainsKey(RandomizerLogic.MadeUpPrefix + place)) {
                PatchGiver(fsm, sceneName, name, RandomizerLogic.MadeUpPrefix + place);
            }
        }
    }

    /// <summary>
    /// Whether this is a room or one of its parts, such as Ruins1_24 and Ruins1_24_boss.
    /// </summary>
    private static bool IsScene(string sceneName, string room) =>
        sceneName == room || sceneName.StartsWith(room + "_boss", StringComparison.Ordinal);

    /// <summary>
    /// Replace the name of an ability in an FSM by the name of its place, and skip the picture that shows the ability.
    /// </summary>
    private static void PatchGiver(PlayMakerFSM fsm, string sceneName, string name, string place) {
        if (Array.Exists(ShiftScenes, scene => IsScene(sceneName, scene)) && !fsm.FsmName.Contains("Shift") &&
            !(fsm.transform.parent && fsm.transform.parent.name.Contains("Shift"))) {
            return;
        }

        var isChanged = false;
        foreach (var state in fsm.FsmStates) {
            // Whether an enemy or gate gives Essence
            if (state.Name == "Essence Chance") {
                continue;
            }

            foreach (var action in state.Actions) {
                switch (action) {
                    case PlayerDataBoolTest test when test.boolName.Value == name:
                        test.boolName = place;
                        isChanged = true;
                        break;
                    case GetPlayerDataBool get when get.boolName.Value == name:
                        get.boolName = place;
                        isChanged = true;
                        break;
                    case SetPlayerDataBool set when set.boolName.Value == name:
                        set.boolName = place;
                        isChanged = true;
                        break;
                    case SetPlayerDataBool { boolName.Value: "hasSpell" or "hasNailArt" } first:
                        // These come with the first spell or nail art that the player really gets
                        first.Enabled = false;
                        break;
                    case GetPlayerDataInt get when get.intName.Value == name:
                        get.intName = place;
                        isChanged = true;
                        break;
                    case SetPlayerDataInt set when set.intName.Value == name:
                        set.intName = place;
                        isChanged = true;
                        break;
                    case CreateUIMsgGetItem { Enabled: true } message:
                        SkipMessage(state, message);
                        isChanged = true;
                        break;
                }
            }
        }

        if (isChanged) {
            Logger.Info($"{fsm.gameObject.name}, {fsm.FsmName}: {name} is about {place} here");
        }
    }

    /// <summary>
    /// Go on without the big picture that shows an ability and how to use it. The game waits for the end of it.
    /// </summary>
    private static void SkipMessage(FsmState state, CreateUIMsgGetItem message) {
        var isAfter = false;
        foreach (var action in state.Actions) {
            isAfter |= action == message;
            if (isAfter && action is CreateUIMsgGetItem or SetFsmString) {
                action.Enabled = false;
            }
        }

        foreach (var transition in state.Transitions) {
            if (transition.EventName == MessageEndEvent) {
                transition.FsmEvent = FsmEvent.Finished;
            }
        }
    }

    /// <summary>
    /// Change what the Seer gives. Dream Gate, the better Dream Nail and the way to the Spirits' Glade stay.
    /// </summary>
    private static void PatchSeer(PlayMakerFSM fsm) {
        var doneState = fsm.GetState(SeerDoneState);
        foreach (var (stateName, id) in SeerStates.Select(pair => (pair.Key, pair.Value))) {
            var place = RandomizerData.GetPlace(RandomizerLogic.MadeUpPrefix + id, SeerScene);
            var state = fsm.GetState(stateName);
            if (doneState == null || state == null || !Data.Placements.ContainsKey(place) ||
                state.Actions.Any(action => action is InvokeMethod)) {
                continue;
            }

            RandomPickups.ReplaceState(state, () => TakePlace(place), doneState);
        }
    }

    /// <summary>
    /// Change a grub bottle. The grub in it goes home, but what counts is what the randomizer put there.
    /// </summary>
    private static void PatchBottle(PlayMakerFSM fsm, string sceneName) {
        var item = fsm.GetComponent<PersistentBoolItem>();
        if (!item || !Data.Placements.ContainsKey(RandomizerData.GetPlace(GrubPlace, sceneName))) {
            return;
        }

        foreach (var state in fsm.FsmStates) {
            var index = Array.FindIndex(state.Actions, action => action is IncrementPlayerDataInt {
                intName.Value: RandomizerLogic.Grub,
                Enabled: true
            });
            if (index < 0) {
                continue;
            }

            state.Actions[index].Enabled = false;
            fsm.InsertMethod(state.Name, index + 1, () => {
                // In 1.5.78, the three bottles of the Collector have the same name
                var id = RandomizerLogic.MadeUpPrefix + PersistentItemKey.Of(item).Id;
                var place = Data?.Placements.Keys.FirstOrDefault(name =>
                    ToKey(name) is var key && key.SceneName == sceneName && !IsTaken(name) &&
                    (key.Id == id || sceneName == CollectorRoom && IsOldGame() && key.Id.StartsWith(GrubPlace))
                );
                if (place != null) {
                    TakePlace(place);
                }
            });
        }
    }

    private static bool IsOldGame() => Version.Game == "1.5.78";

    /// <summary>
    /// Give what is at bottles that another player opened and at bosses. The world stores these once for everybody, so this is
    /// how every player gets it, also those who were somewhere else.
    /// </summary>
    private static void OnUpdate() {
        if (Data == null || Time.time < _nextCheck) {
            return;
        }

        _nextCheck = Time.time + CheckTime;
        if (Time.time < _settleTime || !ItemSync.CanGive()) {
            return;
        }

        foreach (var place in Data.Placements.Keys) {
            if (!IsPlace(place) || !IsWorldPlace(place, out var isOpen)) {
                continue;
            }

            if (!isOpen || IsTaken(place)) {
                Waiting.Remove(place);
            } else if (!Waiting.TryGetValue(place, out var time)) {
                Waiting[place] = Time.time;
            } else if (Time.time > time + GiveTime) {
                Waiting.Remove(place);
                TakePlace(place);

                // One after another, so the player can read what they got
                return;
            }
        }
    }

    /// <summary>
    /// Whether a place is a grub bottle or a boss.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="isOpen">Whether the bottle was opened or the boss defeated.</param>
    private static bool IsWorldPlace(string place, out bool isOpen) {
        var key = ToKey(place);
        var id = key.Id.Substring(RandomizerLogic.MadeUpPrefix.Length);
        if (id.StartsWith(GrubBottle)) {
            isOpen = SceneData.instance.FindMyState(new PersistentBoolData {
                id = key.SceneName == CollectorRoom && IsOldGame() ? GrubBottle : id,
                sceneName = key.SceneName
            }) is { activated: true };
            return true;
        }

        var isBoss = RandomizerLogic.Bosses.Contains(id);
        isOpen = isBoss && PlayerData.instance.GetBoolInternal(id);
        return isBoss;
    }

    /// <summary>
    /// Put the items of the randomizer into a shop. What a shop sells is stored in objects that all rooms use, so it gets copies.
    /// </summary>
    private static void ChangeShop(ShopMenuStock shop) {
        if (Data == null) {
            return;
        }

        try {
            for (var i = 0; i < shop.stock.Length; i++) {
                shop.stock[i] = GetShopItem(shop.stock[i], shop.transform);
            }
        } catch (Exception e) {
            Logger.Error($"Could not change the shop {shop.gameObject.name}:\n{e}");
        }
    }

    private static GameObject GetShopItem(GameObject original, Transform parent) {
        if (!original || original.GetComponent<ShopItemStats>() is not { } stats ||
            !ShopPlaces.TryGetValue(stats.playerDataBoolName ?? "", out var place) ||
            !Data.Placements.TryGetValue(place, out var item)) {
            return original;
        }

        if (ShopItems.TryGetValue(original, out var copy) && copy) {
            return copy;
        }

        copy = Object.Instantiate(original, parent);
        copy.SetActive(false);
        copy.name = original.name;
        ShopItems[original] = copy;

        stats = copy.GetComponent<ShopItemStats>();
        stats.playerDataBoolName = place;
        stats.requiredPlayerDataBool = ShopPlaces.TryGetValue(stats.requiredPlayerDataBool ?? "", out var required)
            ? required
            : "";
        stats.removalPlayerDataBool = "";
        stats.nameConvo = TextPrefix + item;
        stats.descConvo = DescriptionPrefix + item;
        stats.specialType = 0;
        stats.charmsRequired = 0;
        stats.notchCostBool = "";
        stats.priceConvo = PricePrefix + stats.priceConvo;

        var icon = ItemIcons.Get(item, ItemSync.GetNextValue(item));
        var picture = copy.transform.Find("Item Sprite");
        var renderer = picture ? picture.GetComponent<SpriteRenderer>() : null;
        if (icon && renderer) {
            // The pictures of the shop have different sizes, so make this one as big as the one that was there
            var size = renderer.sprite ? Mathf.Max(renderer.sprite.bounds.size.x, renderer.sprite.bounds.size.y) : 0;
            var newSize = Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
            renderer.sprite = icon;
            if (size > 0 && newSize > 0) {
                renderer.transform.localScale *= size / newSize;
            }
        }

        Logger.Info($"Put {item} into {place}");
        return copy;
    }

    /// <summary>
    /// Get the name, description or price of an item in a shop.
    /// </summary>
    private static string GetText(string key, string sheet, string text) {
        if (!key.StartsWith(TextPrefix, StringComparison.Ordinal)) {
            return text;
        }

        if (key.StartsWith(PricePrefix, StringComparison.Ordinal)) {
            return int.TryParse(GameLanguage.Get(key.Substring(PricePrefix.Length), sheet), out var price)
                ? Mathf.Min(price, MaxPrice).ToString()
                : MaxPrice.ToString();
        }

        var isDescription = key.StartsWith(DescriptionPrefix, StringComparison.Ordinal);
        var item = key.Substring((isDescription ? DescriptionPrefix : TextPrefix).Length);
        return isDescription
            ? ItemSync.GetDescription(item, ItemSync.GetNextValue(item))
            : ItemSync.GetName(item, ItemSync.GetNextValue(item));
    }
}
