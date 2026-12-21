// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Save;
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
    /// Things that a player has several of and that can be used up. These are added up and never overwritten.
    /// </summary>
    public static readonly HashSet<string> Counters = [
        HeartPieces, VesselFragments, "charmSlots", "simpleKeys", "rancidEggs", "ore", "trinket1", "trinket2", "trinket3",
        "trinket4", Essence
    ];

    /// <summary>
    /// Things that a player has or does not have. The fragments of charm 36 have their own names.
    /// </summary>
    public static readonly HashSet<string> OneTime = [
        ..Enumerable.Range(1, 40).Where(id => id != 36).Select(id => "gotCharm_" + id),
        "gotQueenFragment", "gotKingFragment",
        "hasDash", "hasWalljump", "hasSuperDash", "hasShadowDash", "hasAcidArmour", "hasDoubleJump",
        "hasDreamNail", "hasDreamGate", "dreamNailUpgraded", "hasCyclone", "hasDashSlash", "hasUpwardSlash",
        "hasLantern", "hasTramPass", "hasCityKey", "hasSlykey", "hasWhiteKey", "hasLoveKey",
        "hasKingsBrand"
    ];

    /// <summary>
    /// Things that get better, by the first value that counts. For charm 36, only Void Heart.
    /// </summary>
    public static readonly Dictionary<string, int> Levels = new() {
        ["fireballLevel"] = 1,
        ["quakeLevel"] = 1,
        ["screamLevel"] = 1,
        [RoyalCharmState] = 4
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
            "gotQueenFragment", "gotKingFragment", RoyalCharmState
        ],
        [nameof(ServerSettings.ShareMasks)] = [HeartPieces, VesselFragments],
        [nameof(ServerSettings.ShareNotches)] = ["charmSlots"],
        [nameof(ServerSettings.ShareKeys)] = [
            "simpleKeys", "hasLantern", "hasTramPass", "hasCityKey", "hasSlykey", "hasWhiteKey", "hasLoveKey", "hasKingsBrand"
        ],
        [nameof(ServerSettings.ShareRelics)] = ["trinket1", "trinket2", "trinket3", "trinket4"],
        [nameof(ServerSettings.ShareOre)] = ["ore"],
        [nameof(ServerSettings.ShareEggs)] = ["rancidEggs"]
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
         id.StartsWith("Dream Plant")) && !OwnItems.Any(id.Contains);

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
