// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Randomizer;

/// <summary>
/// The places and items of the randomizer, and what a player needs to get to each place. Uses nothing of the game, so it can
/// be tested without it.
/// </summary>
internal static class RandomizerLogic {
    /// <summary>
    /// The version of the places and rules. Worlds that were started with another one keep what they have.
    /// </summary>
    public const int Version = 2;

    /// <summary>
    /// What opens the way to places. All of these are items that are mixed up, except for the King's Brand. What a player always
    /// has or can buy, such as maps, is not in here.
    /// </summary>
    [Flags]
    public enum Need {
        None = 0,

        Cloak = 1,
        Claw = 1 << 1,
        Tear = 1 << 2,
        Crest = 1 << 3,
        TramPass = 1 << 4,
        /// <summary>
        /// All three simple keys, so also a player who uses two of them for Jiji and the Pleasure House first can open the
        /// Royal Waterways.
        /// </summary>
        Keys = 1 << 5,

        Dive = 1 << 6,
        CrystalHeart = 1 << 7,
        Wings = 1 << 8,
        ShadeCloak = 1 << 9,

        Lantern = 1 << 10,
        DreamNail = 1 << 11,
        Fireball = 1 << 12,
        Scream = 1 << 13,
        ElegantKey = 1 << 14,
        LoveKey = 1 << 15,
        /// <summary>The door in the Abyss. It is behind Hornet in Kingdom's Edge and stays there.</summary>
        KingsBrand = 1 << 16,
        /// <summary>The key of the shopkeeper, with which Sly sells more.</summary>
        SlyKey = 1 << 17,

        /// <summary>Enough for nearly every area, but not for every place in it.</summary>
        Moves = Cloak | Claw,
        /// <summary>Everything that helps to move, except for swimming in acid and going through shade gates.</summary>
        AllMoves = Moves | Dive | CrystalHeart | Wings | Lantern,
        /// <summary>For places where it is not certain what they need.</summary>
        Everything = AllMoves | Tear | ShadeCloak
    }

    /// <summary>
    /// What stays where it is and opens the way to somewhere, by what is needed to get it.
    /// </summary>
    private static readonly (Need Gives, Need Needs)[] FixedAbilities = [
        (Need.KingsBrand, Need.AllMoves)
    ];

    /// <summary>
    /// What a player needs to finish the game: the three Dreamers. Monomon is behind acid.
    /// </summary>
    public const Need Ending = Need.AllMoves | Need.Tear | Need.DreamNail;

    /// <summary>
    /// The items that open the way to somewhere, by their name in PlayerData.
    /// </summary>
    private static readonly Dictionary<string, Need> KeyItems = new() {
        ["hasDash"] = Need.Cloak,
        ["hasWalljump"] = Need.Claw,
        ["hasAcidArmour"] = Need.Tear,
        ["hasCityKey"] = Need.Crest,
        ["hasTramPass"] = Need.TramPass,
        ["hasDoubleJump"] = Need.Wings,
        ["hasSuperDash"] = Need.CrystalHeart,
        ["hasShadowDash"] = Need.ShadeCloak,
        ["hasDreamNail"] = Need.DreamNail,
        ["hasLantern"] = Need.Lantern,
        ["hasWhiteKey"] = Need.ElegantKey,
        ["hasLoveKey"] = Need.LoveKey,
        ["hasSlykey"] = Need.SlyKey,
        [Fireball] = Need.Fireball,
        [Quake] = Need.Dive,
        [Scream] = Need.Scream,
        [SimpleKey] = Need.Keys
    };

    private const string SimpleKey = "simpleKeys";
    private const int KeyCount = 3;

    /// <summary>
    /// The spells, each twice: whichever is found first gives the first level.
    /// </summary>
    private const string Fireball = "fireballLevel";
    private const string Quake = "quakeLevel";
    private const string Scream = "screamLevel";

    /// <summary>
    /// A grub that goes home when it is found, and amounts of Geo and Essence, with the amount behind the colon.
    /// </summary>
    public const string Grub = "grubsCollected";
    public const string GeoPrefix = "geo:";
    public const string EssencePrefix = "essence:";

    /// <summary>
    /// How the ID of a place starts that is not an object of its own in the game, such as a character or a boss. The game
    /// stores that it was taken under this name.
    /// </summary>
    public const string MadeUpPrefix = "Random ";

    private const string MaskShard = "heartPieces";
    private const string VesselFragment = "vesselFragments";
    private const string Ore = "ore";

    /// <summary>
    /// A place with an item.
    /// </summary>
    /// <param name="id">The ID of the object.</param>
    /// <param name="sceneName">The room under which the game stores the object.</param>
    /// <param name="item">What is there in the normal game, by its name in PlayerData.</param>
    /// <param name="needs">What a player needs to get there and away again.</param>
    /// <param name="grubs">How many grubs have to be home for it.</param>
    public class Place(string id, string sceneName, string item, Need needs, int grubs = 0) {
        public string Name { get; } = RandomizerData.GetPlace(id, sceneName);
        public string Item { get; } = item;
        public Need Needs { get; } = needs;
        public int Grubs { get; } = grubs;
    }

    /// <summary>
    /// Every place, with what the objects in the game really hold. Not in here, so they stay as they are: objects of which
    /// the game has a second copy for coming back later (Shape of Unn, Defender's Crest), rewards of the Colosseum, the notch
    /// in the egg in Fog Canyon, the key of the Pale Lurker, and the vessel fragment in Deepnest that is shared by everyone.
    /// The order must not change, because the result of a seed depends on it.
    /// </summary>
    public static readonly Place[] Places = [
        // King's Pass, Dirtmouth, Howling Cliffs
        new("Shiny Item (1)", "Tutorial_01", "gotCharm_6", Need.Moves),
        new("Heart Piece", "Room_Bretta", MaskShard, Need.Moves),
        new("Shiny Item Stand", "Cliffs_05", "gotCharm_27", Need.Moves),

        // Forgotten Crossroads
        new("Shiny Item", "Crossroads_10", "hasCityKey", Need.None),
        new("Shiny Item", "Crossroads_ShamanTemple", "gotCharm_20", Need.None),
        new("Heart Piece", "Crossroads_13", MaskShard, Need.Claw),
        new("Heart Piece", "Crossroads_09", MaskShard, Need.Claw),
        new("Shiny Item", "Crossroads_22", "gotCharm_22", Need.Moves | Need.CrystalHeart),
        new("Vessel Fragment", "Crossroads_37", VesselFragment, Need.AllMoves),

        // Greenpath
        new("Shiny Item", "Fungus1_04", "hasDash", Need.None),
        new("Shiny Item", "Fungus1_14", "gotCharm_12", Need.Cloak),
        new("Heart Piece", "Fungus1_36", MaskShard, Need.Moves),
        new("Vessel Fragment", "Fungus1_13", VesselFragment, Need.AllMoves),
        new("Shiny Item", "Fungus1_28", "gotCharm_5", Need.Moves),
        new("Shiny Item", "Fungus1_11", "trinket1", Need.Everything),
        new("Shiny Item", "Fungus1_22", "trinket1", Need.Everything),

        // Fungal Wastes
        new("Heart Piece", "Fungus2_01", MaskShard, Need.Moves),
        new("Shiny Item Stand", "Fungus2_14", "hasWalljump", Need.Cloak),
        new("Shiny Item Stand", "Fungus2_23", "gotCharm_31", Need.Moves),
        new("Shiny Item Stand", "Fungus2_20", "gotCharm_17", Need.AllMoves),
        new("Shiny Item", "Fungus2_05", "charmSlots", Need.Moves),
        new("Shiny Item Charm", "Fungus2_31", "gotCharm_13", Need.Moves),
        new("Shiny Item", "Fungus2_31", "trinket2", Need.Moves),
        new("Heart Piece", "Fungus2_25", MaskShard, Need.AllMoves),
        new("Shiny Item", "Fungus2_04", "trinket1", Need.Everything),
        new("Shiny Item", "Fungus2_03", "trinket2", Need.Everything),

        // City of Tears
        new("Shiny Item", "Ruins1_17", SimpleKey, Need.Moves | Need.Crest),
        new("Shiny Item Stand", "Ruins1_30", "gotCharm_33", Need.Moves | Need.Dive),
        new("Vessel Fragment", "Ruins2_09", VesselFragment, Need.AllMoves),
        new("Shiny Item", "Ruins1_28", "trinket1", Need.Everything),
        new("Shiny Item", "Ruins1_03", "trinket2", Need.Everything),
        new("Shiny Item", "Ruins2_08", "trinket2", Need.Everything),

        // Crystal Peak and Resting Grounds
        new("Shiny Item Stand", "Mines_11", "hasSlykey", Need.Moves),
        new("Heart Piece", "Mines_32", MaskShard, Need.AllMoves),
        new("Shiny Item Stand", "Mines_34", Ore, Need.AllMoves),
        new("Shiny Item Stand", "Mines_36", "gotCharm_34", Need.AllMoves),
        new("Shiny Item Stand", "RestingGrounds_17", "gotCharm_38", Need.AllMoves),
        new("Shiny Item Stand", "RestingGrounds_10", "gotCharm_21", Need.AllMoves),

        // Royal Waterways
        new("Heart Piece", "Waterways_04b", MaskShard, Need.AllMoves | Need.Keys | Need.Tear),
        new("Shiny Item", "Waterways_12", "gotCharm_11", Need.AllMoves | Need.Keys),
        new("Shiny Item Acid", "Waterways_13", "hasAcidArmour", Need.AllMoves | Need.Keys),

        // Ancient Basin and the Abyss
        new("Shiny Item Stand", "Abyss_17", Ore, Need.AllMoves),
        new("Shiny Item Stand", "Abyss_20", SimpleKey, Need.AllMoves),
        new("Shiny Item", "Abyss_10", "trinket4", Need.AllMoves | Need.ShadeCloak),

        // Deepnest
        new("Shiny Item", "Deepnest_26", "hasTramPass", Need.AllMoves),
        new("Shiny Item Stand", "Deepnest_32", Ore, Need.AllMoves),
        new("Shiny Item Stand", "Deepnest_44", "gotCharm_16", Need.AllMoves | Need.ShadeCloak),
        new("Shiny Item (1)", "Deepnest_45_v02", "gotCharm_39", Need.AllMoves),

        // Kingdom's Edge and the Hive
        new("Shiny Item", "Deepnest_East_14b", "gotCharm_32", Need.AllMoves),
        new("Heart Piece", "Hive_04", MaskShard, Need.AllMoves | Need.TramPass),
        new("Shiny Item Stand", "Hive_05", "gotCharm_29", Need.AllMoves | Need.TramPass),

        // Queen's Gardens
        new("Shiny Item Stand", "Fungus3_39", "hasLoveKey", Need.Everything),

        // Abilities, spells and nail arts
        Of("hasDoubleJump", "Abyss_21", "hasDoubleJump", Need.Moves | Need.Dive | Need.CrystalHeart | Need.Lantern),
        Of("hasSuperDash", "Mines_31", "hasSuperDash", Need.Moves | Need.Lantern),
        Of("hasShadowDash", "Abyss_10", "hasShadowDash", Need.AllMoves | Need.KingsBrand),
        Of("hasDreamNail", "Dream_Nailcollection", "hasDreamNail", Need.Moves | Need.CrystalHeart | Need.Lantern),
        Of("fireballLevel 1", "Crossroads_ShamanTemple", Fireball, Need.None),
        Of("fireballLevel 2", "Ruins1_31b", Fireball, Need.AllMoves | Need.Crest | Need.ElegantKey),
        Of("quakeLevel 1", "Ruins1_24", Quake, Need.Moves | Need.Crest),
        Of("quakeLevel 2", "Mines_35", Quake, Need.AllMoves),
        Of("screamLevel 1", "Room_Fungus_Shaman", Scream, Need.Everything),
        Of("screamLevel 2", "Abyss_12", Scream, Need.AllMoves | Need.KingsBrand | Need.Scream),
        Of("hasCyclone", "Room_nailmaster", "hasCyclone", Need.Everything),
        Of("hasDashSlash", "Room_nailmaster_02", "hasDashSlash", Need.Everything),
        Of("hasUpwardSlash", "Room_nailmaster_03", "hasUpwardSlash", Need.AllMoves),

        // Shops: Sly, Sly with his key, Salubra, Leg Eater, Iselda
        Of("slyShellFrag1", "Room_shop", MaskShard, Need.None),
        Of("slyShellFrag2", "Room_shop", MaskShard, Need.None),
        Of("slyVesselFrag1", "Room_shop", VesselFragment, Need.None),
        Of("slySimpleKey", "Room_shop", SimpleKey, Need.None),
        Of("gotCharm_1", "Room_shop", "gotCharm_1", Need.None),
        Of("gotCharm_4", "Room_shop", "gotCharm_4", Need.None),
        Of("hasLantern", "Room_shop", "hasLantern", Need.None),
        Of("slyRancidEgg", "Room_shop", "rancidEggs", Need.None),
        Of("slyShellFrag3", "Room_shop", MaskShard, Need.SlyKey),
        Of("slyShellFrag4", "Room_shop", MaskShard, Need.SlyKey),
        Of("slyVesselFrag2", "Room_shop", VesselFragment, Need.SlyKey),
        Of("hasWhiteKey", "Room_shop", "hasWhiteKey", Need.SlyKey),
        Of("gotCharm_15", "Room_shop", "gotCharm_15", Need.SlyKey),
        Of("gotCharm_37", "Room_shop", "gotCharm_37", Need.SlyKey),
        Of("gotCharm_8", "Room_Charm_Shop", "gotCharm_8", Need.None),
        Of("gotCharm_18", "Room_Charm_Shop", "gotCharm_18", Need.None),
        Of("gotCharm_14", "Room_Charm_Shop", "gotCharm_14", Need.None),
        Of("gotCharm_19", "Room_Charm_Shop", "gotCharm_19", Need.None),
        Of("gotCharm_7", "Room_Charm_Shop", "gotCharm_7", Need.None),
        Of("gotCharm_23", "Fungus2_26", "gotCharm_23", Need.Moves),
        Of("gotCharm_24", "Fungus2_26", "gotCharm_24", Need.Moves),
        Of("gotCharm_25", "Fungus2_26", "gotCharm_25", Need.Moves),
        Of("gotCharm_2", "Room_mapper", "gotCharm_2", Need.None),

        // Grubs
        Of("Grub Bottle", "Crossroads_05", Grub, Need.None),
        Of("Grub Bottle", "Crossroads_03", Grub, Need.Claw),
        Of("Grub Bottle", "Crossroads_31", Grub, Need.Moves),
        Of("Grub Bottle", "Crossroads_35", Grub, Need.Moves),
        Of("Grub Bottle", "Crossroads_48", Grub, Need.Moves),
        Of("Grub Bottle", "Fungus1_06", Grub, Need.Moves),
        Of("Grub Bottle", "Fungus1_07", Grub, Need.Moves),
        Of("Grub Bottle", "Fungus2_18", Grub, Need.Moves),
        Of("Grub Bottle", "Mines_04", Grub, Need.Moves | Need.Lantern),
        Of("Grub Bottle", "Fungus1_13", Grub, Need.AllMoves),
        Of("Grub Bottle", "Fungus1_21", Grub, Need.AllMoves),
        Of("Grub Bottle", "Fungus1_28", Grub, Need.AllMoves),
        Of("Grub Bottle", "Fungus2_20", Grub, Need.AllMoves),
        Of("Grub Bottle", "RestingGrounds_10", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_03", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_16", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_19", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_24", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_31", Grub, Need.AllMoves),
        Of("Grub Bottle", "Mines_35", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_03", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_31", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_36", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_39", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_Spider_Town", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_East_11", Grub, Need.AllMoves),
        Of("Grub Bottle", "Deepnest_East_14", Grub, Need.AllMoves),
        Of("Grub Bottle", "Abyss_17", Grub, Need.AllMoves),
        Of("Grub Bottle", "Abyss_19", Grub, Need.AllMoves),
        Of("Grub Bottle (1)", "Ruins1_05", Grub, Need.AllMoves | Need.Crest),
        Of("Grub Bottle", "Ruins1_32", Grub, Need.AllMoves | Need.Crest),
        Of("Grub Bottle", "Ruins_House_01", Grub, Need.AllMoves | Need.Crest),
        Of("Grub Bottle", "Ruins2_03", Grub, Need.AllMoves | Need.Crest),
        Of("Grub Bottle", "Ruins2_11", Grub, Need.AllMoves | Need.LoveKey),
        Of("Grub Bottle 2", "Ruins2_11", Grub, Need.AllMoves | Need.LoveKey),
        Of("Grub Bottle 3", "Ruins2_11", Grub, Need.AllMoves | Need.LoveKey),
        Of("Grub Bottle", "Hive_03", Grub, Need.AllMoves | Need.TramPass),
        Of("Grub Bottle", "Hive_04", Grub, Need.AllMoves | Need.TramPass),
        Of("Grub Bottle", "Waterways_04", Grub, Need.AllMoves | Need.Keys),
        Of("Grub Bottle", "Waterways_13", Grub, Need.Everything | Need.Keys),
        Of("Grub Bottle", "Waterways_14", Grub, Need.Everything | Need.Keys),
        Of("Grub Bottle", "Ruins2_07", Grub, Need.Everything),
        Of("Grub Bottle", "Fungus3_10", Grub, Need.Everything),
        Of("Grub Bottle", "Fungus3_22", Grub, Need.Everything),
        Of("Grub Bottle", "Fungus3_47", Grub, Need.Everything),
        Of("Grub Bottle", "Fungus3_48", Grub, Need.Everything),

        // The Grubfather: how many grubs have to be home for it
        new("Heart Piece", "Crossroads_38", MaskShard, Need.Everything, 5),
        new("Shiny Item Grubsong", "Crossroads_38", "gotCharm_3", Need.Everything, 10),
        new("Shiny Item Rancid Egg", "Crossroads_38", "rancidEggs", Need.Everything, 16),
        new("Shiny Item Relic2", "Crossroads_38", "trinket2", Need.Everything, 23),
        new("Shiny Item Ore", "Crossroads_38", Ore, Need.Everything, 31),
        new("Shiny Item Relic3", "Crossroads_38", "trinket3", Need.Everything, 38),

        // The Seer and the Grey Mourner
        Of("Seer Seal", "RestingGrounds_07", "trinket2", Need.Everything | Need.DreamNail),
        Of("Seer Ore", "RestingGrounds_07", Ore, Need.Everything | Need.DreamNail),
        Of("Seer Charm", "RestingGrounds_07", "gotCharm_30", Need.Everything | Need.DreamNail),
        Of("Seer Vessel", "RestingGrounds_07", VesselFragment, Need.Everything | Need.DreamNail | Need.Keys),
        Of("Seer Egg", "RestingGrounds_07", "trinket4", Need.Everything | Need.DreamNail | Need.Keys),
        Of("Seer Mask", "RestingGrounds_07", MaskShard, Need.Everything | Need.DreamNail | Need.Keys),
        new("Heart Piece", "Room_Mansion", MaskShard, Need.Everything),

        // Bosses, by what the game stores when they are defeated
        Of("killedBigFly", "Crossroads_04", GeoPrefix + "100", Need.None),
        Of("falseKnightDefeated", "Crossroads_10", GeoPrefix + "150", Need.None),
        Of("killedMawlek", "Crossroads_09", GeoPrefix + "150", Need.Moves),
        Of("hornet1Defeated", "Fungus1_04", GeoPrefix + "200", Need.None),
        Of("megaMossChargerDefeated", "Fungus1_29", GeoPrefix + "150", Need.Moves),
        Of("defeatedMantisLords", "Fungus2_15", GeoPrefix + "300", Need.Moves),
        Of("mageLordDefeated", "Ruins1_24", GeoPrefix + "300", Need.Moves | Need.Crest),
        Of("defeatedMegaBeamMiner", "Mines_18", GeoPrefix + "200", Need.Moves | Need.Lantern),
        Of("killedInfectedKnight", "Abyss_19", GeoPrefix + "300", Need.AllMoves),
        Of("defeatedDungDefender", "Waterways_05", GeoPrefix + "300", Need.AllMoves | Need.Keys),
        Of("flukeMotherDefeated", "Waterways_12", GeoPrefix + "300", Need.AllMoves | Need.Keys),
        Of("killedBlackKnight", "Ruins2_03", GeoPrefix + "400", Need.AllMoves | Need.Crest),
        Of("collectorDefeated", "Ruins2_11", GeoPrefix + "300", Need.AllMoves | Need.LoveKey),
        Of("killedMimicSpider", "Deepnest_32", GeoPrefix + "400", Need.AllMoves),
        Of("killedTraitorLord", "Fungus3_23", GeoPrefix + "500", Need.Everything),
        Of("hornetOutskirtsDefeated", "Deepnest_East_Hornet", GeoPrefix + "500", Need.AllMoves),
        Of("killedHiveKnight", "Hive_05", GeoPrefix + "500", Need.AllMoves | Need.TramPass),
        Of("defeatedMegaJelly", "Fungus3_archive_02", GeoPrefix + "400", Need.AllMoves | Need.Tear),
    ];

    /// <summary>
    /// A place that is not an object of its own in the game.
    /// </summary>
    private static Place Of(string name, string sceneName, string item, Need needs) =>
        new(MadeUpPrefix + name, sceneName, item, needs);

    /// <summary>
    /// The rooms of shops. The name of a place in them is what is sold there in the normal game.
    /// </summary>
    public static readonly HashSet<string> ShopScenes = ["Room_shop", "Room_Charm_Shop", "Fungus2_26", "Room_mapper"];

    /// <summary>
    /// What the game stores for the bosses that are places.
    /// </summary>
    public static readonly HashSet<string> Bosses = [
        "killedBigFly", "falseKnightDefeated", "killedMawlek", "hornet1Defeated",
        "megaMossChargerDefeated", "defeatedMantisLords", "mageLordDefeated", "defeatedMegaBeamMiner",
        "killedInfectedKnight", "defeatedDungDefender", "flukeMotherDefeated", "killedBlackKnight",
        "collectorDefeated", "killedMimicSpider", "killedTraitorLord", "hornetOutskirtsDefeated",
        "killedHiveKnight", "defeatedMegaJelly"
    ];

    private static readonly HashSet<string> Items = new(Places.Select(place => place.Item));

    /// <summary>
    /// Whether the randomizer can put this into an object.
    /// </summary>
    public static bool IsItem(string name) => name != null && Items.Contains(name);

    /// <summary>
    /// Whether an item opens the way to somewhere.
    /// </summary>
    public static bool IsKeyItem(string name) => KeyItems.ContainsKey(name);

    /// <summary>
    /// What a player has while the randomizer finds out where they can go.
    /// </summary>
    public class State {
        private Need _has;
        private int _keys;
        private int _grubs;

        public State(IEnumerable<string> items) {
            foreach (var item in items) {
                Add(item);
            }
        }

        public bool Has(Need needs) => (_has & needs) == needs;

        public bool CanReach(Place place) => Has(place.Needs) && _grubs >= place.Grubs;

        public void Add(string item) {
            if (item == Grub) {
                _grubs++;
            }

            if (KeyItems.TryGetValue(item, out var need) && (item != SimpleKey || ++_keys >= KeyCount)) {
                _has |= need;
            }
        }

        /// <summary>
        /// Get the abilities that stay where they are, as far as the player can get to them now.
        /// </summary>
        /// <returns>Whether the player has something new.</returns>
        public bool Update() {
            var before = _has;
            foreach (var (gives, needs) in FixedAbilities) {
                if (Has(needs)) {
                    _has |= gives;
                }
            }

            return _has != before;
        }
    }
}
