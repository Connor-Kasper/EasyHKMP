// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Settings;

namespace Hkmp.Game;

/// <summary>
/// What the rules Shared Items and Shared Essence cover, for both the server and the clients. All names are those of PlayerData.
/// </summary>
internal static class SharedItemTable {
    public const string HeartPieces = "heartPieces";
    public const string VesselFragments = "vesselFragments";
    public const string Essence = "dreamOrbs";
    public const string RoyalCharmState = "royalCharmState";

    /// <summary>
    /// The most Essence that a boss gives.
    /// </summary>
    public const int MaxBossEssence = 400;

    /// <summary>
    /// Things that a player has several of and that can be used up. These are added up and never overwritten. What a player
    /// spends is taken away from the others, see <see cref="Spendable"/>.
    /// </summary>
    public static readonly HashSet<string> Counters = [
        HeartPieces, VesselFragments, "charmSlots", "simpleKeys", "rancidEggs", "ore", "trinket1", "trinket2", "trinket3",
        "trinket4", Essence
    ];

    /// <summary>
    /// Counted things that the game also takes away: relics sold to Lemm, Rancid Eggs for Jiji and Jinn, and Simple Keys used
    /// on doors. While such a kind is shared, what one player spends is gone for everyone. The others never go below zero.
    /// Pale Ore is not in here, because it is only spent on the nail: what an upgrade costs comes with the upgrade, see
    /// <see cref="GetNailOre"/>. Masks, vessels, notches and Essence only go up.
    /// </summary>
    public static readonly HashSet<string> Spendable = [
        "simpleKeys", "rancidEggs", "trinket1", "trinket2", "trinket3", "trinket4"
    ];

    /// <summary>
    /// The most of one counted thing that a player can spend at once.
    /// </summary>
    public const int MaxSpent = 99;

    public const string Journal = "hasJournal";
    public const string NailUpgrades = "nailSmithUpgrades";
    public const string Ore = "ore";

    /// <summary>
    /// Get how much Pale Ore the Nailsmith takes for an upgrade of the nail. The game has exactly enough for one of each.
    /// </summary>
    public static int GetNailOre(int upgrade) => upgrade - 1;

    /// <summary>
    /// The number of grubs in the game.
    /// </summary>
    public const int MaxGrubs = 46;

    /// <summary>
    /// The maps of the areas, by the name that the game has for the area.
    /// </summary>
    public static readonly Dictionary<string, string> AreaMaps = new() {
        ["mapDirtmouth"] = "MAP_NAME_DIRTMOUTH",
        ["mapCrossroads"] = "MAP_NAME_CROSSROADS",
        ["mapGreenpath"] = "MAP_NAME_GREENPATH",
        ["mapFogCanyon"] = "MAP_NAME_FOG_CANYON",
        ["mapRoyalGardens"] = "MAP_NAME_ROYAL_GARDENS",
        ["mapFungalWastes"] = "MAP_NAME_FUNGAL_WASTES",
        ["mapCity"] = "MAP_NAME_CITY",
        ["mapWaterways"] = "MAP_NAME_WATERWAYS",
        ["mapMines"] = "MAP_NAME_MINES",
        ["mapDeepnest"] = "MAP_NAME_DEEPNEST",
        ["mapCliffs"] = "MAP_NAME_CLIFFS",
        ["mapOutskirts"] = "MAP_NAME_OUTSKIRTS",
        ["mapRestingGrounds"] = "MAP_NAME_RESTING_GROUNDS",
        ["mapAbyss"] = "MAP_NAME_ABYSS"
    };

    /// <summary>
    /// The pins and markers that Iselda sells. The pin of the Collector's Map is not shared, like that map.
    /// </summary>
    public static readonly string[] PinsAndMarkers = [
        "hasPinBench", "hasPinCocoon", "hasPinDreamPlant", "hasPinShop", "hasPinSpa", "hasPinStag", "hasPinTram",
        "hasPinGhost", "hasMarker_r", "hasMarker_b", "hasMarker_y", "hasMarker_w"
    ];

    /// <summary>
    /// What the game also sets when a player gets their first map, pin or marker. Shared, but without a message of its own.
    /// </summary>
    public static readonly HashSet<string> Silent = ["hasMap", "hasPin", "hasMarker"];

    /// <summary>
    /// Everything of the rule for maps.
    /// </summary>
    private static readonly string[] Maps = [
        "hasMap", "hasQuill", ..AreaMaps.Keys, "hasPin", "hasMarker", ..PinsAndMarkers
    ];

    /// <summary>
    /// The Stag Stations, with clear English names and the key of their name in the menu of the Stag. When one player opens
    /// one, it is open for everyone in the world of the host.
    /// </summary>
    public static readonly Dictionary<string, (string Name, string MenuKey)> StagStations = new() {
        ["openedTown"] = ("Dirtmouth Stag Station", "DIRTMOUTH"),
        ["openedCrossroads"] = ("Forgotten Crossroads Stag Station", "CROSSROADS"),
        ["openedGreenpath"] = ("Greenpath Stag Station", "GREENPATH"),
        ["openedFungalWastes"] = ("Queen's Station", "FUNGAL_WASTES"),
        ["openedRuins1"] = ("City Storerooms Stag Station", "CITY_OF_TEARS_1"),
        ["openedRuins2"] = ("King's Station", "KINGS_STATION"),
        ["openedRoyalGardens"] = ("Queen's Gardens Stag Station", "ROYAL_GARDENS"),
        ["openedRestingGrounds"] = ("Resting Grounds Stag Station", "RESTING_GROUNDS"),
        ["openedDeepnest"] = ("Distant Village Stag Station", "DEEPNEST"),
        ["openedHiddenStation"] = ("Hidden Station", "HIDDEN_STATION"),
        ["openedStagNest"] = ("Stag Nest", "STAG_NEST")
    };

    /// <summary>
    /// Whether the other players are told when the game of a player sets this: a Stag Station, the map of an area or an
    /// upgrade of the nail. Freed grubs are told by the server, which counts them.
    /// </summary>
    public static bool IsAnnounced(string name) =>
        StagStations.ContainsKey(name) || AreaMaps.ContainsKey(name) || name == NailUpgrades;

    /// <summary>
    /// The fragile charms that Divine makes unbreakable: what the game stores then, with the number of the charm and what it
    /// stores while she has the charm of the player.
    /// </summary>
    public static readonly Dictionary<string, (int Charm, string Given)> Unbreakable = new() {
        ["fragileHealth_unbreakable"] = (23, "gaveFragileHeart"),
        ["fragileGreed_unbreakable"] = (24, "gaveFragileGreed"),
        ["fragileStrength_unbreakable"] = (25, "gaveFragileStrength")
    };

    /// <summary>
    /// Things that a player has or does not have. The fragments of charm 36 have their own names.
    /// </summary>
    public static readonly HashSet<string> OneTime = [
        ..Enumerable.Range(1, 40).Where(id => id != 36).Select(id => "gotCharm_" + id),
        "gotQueenFragment", "gotKingFragment", ..Unbreakable.Keys,
        "hasDash", "hasWalljump", "hasSuperDash", "hasShadowDash", "hasAcidArmour", "hasDoubleJump",
        "hasDreamNail", "hasDreamGate", "dreamNailUpgraded", "hasCyclone", "hasDashSlash", "hasUpwardSlash",
        "hasLantern", "hasTramPass", "hasCityKey", "hasSlykey", "hasWhiteKey", "hasLoveKey",
        "hasKingsBrand", ..Maps, Journal
    ];

    /// <summary>
    /// Things that get better, by the first value that counts. For charm 36, only Void Heart.
    /// </summary>
    public static readonly Dictionary<string, int> Levels = new() {
        ["fireballLevel"] = 1,
        ["quakeLevel"] = 1,
        ["screamLevel"] = 1,
        [RoyalCharmState] = 4,
        [NailUpgrades] = 1
    };

    /// <summary>
    /// Marks that something that only exists once was bought or given, with what it was.
    /// </summary>
    public static readonly Dictionary<string, string> Marks = new() {
        ["slyShellFrag1"] = HeartPieces,
        ["slyShellFrag2"] = HeartPieces,
        ["slyShellFrag3"] = HeartPieces,
        ["slyShellFrag4"] = HeartPieces,
        ["slyVesselFrag1"] = VesselFragments,
        ["slyVesselFrag2"] = VesselFragments,
        ["slySimpleKey"] = "simpleKeys",
        ["slyRancidEgg"] = "rancidEggs",
        ["salubraNotch1"] = "charmSlots",
        ["salubraNotch2"] = "charmSlots",
        ["salubraNotch3"] = "charmSlots",
        ["salubraNotch4"] = "charmSlots",
        ["dreamReward1"] = "trinket2",
        ["dreamReward3"] = "ore",
        ["dreamReward5"] = VesselFragments,
        ["dreamReward6"] = "trinket4",
        ["dreamReward7"] = HeartPieces,
        ["vesselFragStagNest"] = VesselFragments,
        ["gotLurkerKey"] = "simpleKeys"
    };

    /// <summary>
    /// Marks that a player took the Essence of a boss, by the value that they get. The player that took it tells how much
    /// it was.
    /// </summary>
    public static readonly Dictionary<string, int> EssenceMarks = new() {
        ["falseKnightOrbsCollected"] = 1,
        ["mageLordOrbsCollected"] = 1,
        ["infectedKnightOrbsCollected"] = 1,
        ["whiteDefenderOrbsCollected"] = 1,
        ["greyPrinceOrbsCollected"] = 1,
        ["xeroDefeated"] = 2,
        ["aladarSlugDefeated"] = 2,
        ["elderHuDefeated"] = 2,
        ["mumCaterpillarDefeated"] = 2,
        ["noEyesDefeated"] = 2,
        ["markothDefeated"] = 2,
        ["galienDefeated"] = 2
    };

    /// <summary>
    /// The kinds of items that can be shared on their own, by the name of their rule in the server settings.
    /// </summary>
    public static readonly Dictionary<string, string[]> Kinds = new() {
        [nameof(ServerSettings.ShareMovement)] = [
            "hasDash", "hasWalljump", "hasSuperDash", "hasDoubleJump", "hasShadowDash", "hasAcidArmour"
        ],
        [nameof(ServerSettings.ShareSpells)] = ["fireballLevel", "quakeLevel", "screamLevel"],
        [nameof(ServerSettings.ShareNailArts)] = ["hasCyclone", "hasDashSlash", "hasUpwardSlash"],
        [nameof(ServerSettings.ShareDreamNail)] = ["hasDreamNail", "dreamNailUpgraded", "hasDreamGate"],
        [nameof(ServerSettings.ShareCharms)] = [
            ..Enumerable.Range(1, 40).Where(id => id != 36).Select(id => "gotCharm_" + id),
            "gotQueenFragment", "gotKingFragment", RoyalCharmState, ..Unbreakable.Keys
        ],
        [nameof(ServerSettings.ShareMasks)] = [HeartPieces, VesselFragments],
        [nameof(ServerSettings.ShareNotches)] = ["charmSlots"],
        [nameof(ServerSettings.ShareKeys)] = [
            "simpleKeys", "hasLantern", "hasTramPass", "hasCityKey", "hasSlykey", "hasWhiteKey", "hasLoveKey", "hasKingsBrand"
        ],
        [nameof(ServerSettings.ShareRelics)] = ["trinket1", "trinket2", "trinket3", "trinket4"],
        [nameof(ServerSettings.ShareOre)] = ["ore"],
        [nameof(ServerSettings.ShareEggs)] = ["rancidEggs"],
        [nameof(ServerSettings.ShareMaps)] = Maps,
        [nameof(ServerSettings.ShareJournal)] = [Journal],
        [nameof(ServerSettings.ShareNails)] = [NailUpgrades]
    };

    private static readonly Dictionary<string, string> KindByName = Kinds
        .SelectMany(pair => pair.Value.Select(name => (name, kind: pair.Key)))
        .ToDictionary(pair => pair.name, pair => pair.kind);

    /// <summary>
    /// Get the kind of something that is shared, or null. What was bought or given has the kind of what it was.
    /// </summary>
    public static string GetKind(string name) =>
        KindByName.TryGetValue(Marks.TryGetValue(name, out var counter) ? counter : name, out var kind) ? kind : null;

    /// <summary>
    /// Get the kind of what is given together, such as a mark that something was bought and what it was, or null.
    /// </summary>
    public static string GetKind(IEnumerable<string> names) => names.Select(GetKind).FirstOrDefault(kind => kind != null);

    /// <summary>
    /// What shows that a player had something, but gave it away.
    /// </summary>
    public static readonly Dictionary<string, string> GivenAway = new() {
        ["hasSlykey"] = "gaveSlykey",
        ["gotCharm_23"] = "gaveFragileHeart",
        ["gotCharm_24"] = "gaveFragileGreed",
        ["gotCharm_25"] = "gaveFragileStrength"
    };

    /// <summary>
    /// Parts of the names of objects with things that are not shared: the map of the Collector, the Hunter's Mark, the
    /// Godtuner and the challenge in Godhome.
    /// </summary>
    private static readonly string[] OwnItems = ["CollectorMap", "HunterMark", "Godfinder", "GG Storms"];

    /// <summary>
    /// Whether an object holds something that is shared, so it is gone for everyone when one player took it.
    /// </summary>
    public static bool IsItem(string id) =>
        (id.StartsWith("Shiny Item") || id.StartsWith("Heart Piece") || id.StartsWith("Vessel Fragment") ||
         id.StartsWith("Dream Plant") || id.StartsWith(RandomizerLogic.MadeUpPrefix)) && !OwnItems.Any(id.Contains);

    /// <summary>
    /// Whether an object belongs to the rule Shared Essence instead of Shared Items.
    /// </summary>
    public static bool IsEssenceObject(string id) => id.StartsWith("Dream Plant");

    /// <summary>
    /// Whether a value says that a player took the Essence of a dream warrior. The same value also says whether the warrior
    /// is defeated, which can be true for players that did not take the Essence yet.
    /// </summary>
    public static bool IsWarriorMark(string name, out int takenValue) =>
        EssenceMarks.TryGetValue(name, out takenValue) && takenValue > 1;

    /// <summary>
    /// Whether an object can give this much of something.
    /// </summary>
    public static bool CanHold(string id, string counter, int amount) {
        if (counter == Essence) {
            // Also ghosts, which leave when they are hit with the Dream Nail
            return id.StartsWith("Dream Plant Orb") ? amount == 1 : !IsItem(id) && amount is >= 1 and <= 10;
        }

        return amount == 1 && IsItem(id) && (
            id.StartsWith("Heart Piece") ? counter == HeartPieces :
            id.StartsWith("Vessel Fragment") ? counter == VesselFragments :
            id.StartsWith("Shiny Item") && counter is not (HeartPieces or VesselFragments)
        );
    }

    /// <summary>
    /// Get the index of a value of PlayerData.
    /// </summary>
    public static bool TryGetIndex(string name, out ushort index) =>
        SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(name, out index);
}
