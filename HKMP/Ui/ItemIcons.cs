// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game;
using Hkmp.Game.Randomizer;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// The pictures that the game has for items. They are those of its inventory, which is always loaded.
/// </summary>
internal static class ItemIcons {
    /// <summary>
    /// The names of the pictures, by the names of the items in PlayerData.
    /// </summary>
    private static readonly Dictionary<string, string> SpriteNames = new() {
        ["hasDash"] = "Inv_0015_dash-cloak",
        ["hasWalljump"] = "items__0003_mantis-claw",
        ["hasSuperDash"] = "items__0000_crystal-heart",
        ["hasShadowDash"] = "items__0004_shade_cloak",
        ["hasAcidArmour"] = "items__0001_acid-armour",
        ["hasDoubleJump"] = "items__0002_emperor-wings",
        ["hasDreamNail"] = "dream_nail_0003_1",
        ["hasDreamGate"] = "dream_gate_inv_icon",
        ["dreamNailUpgraded"] = "dream_nail_0000_4",
        ["hasCyclone"] = "Inv_0023_inv_whirlwind_skill",
        ["hasDashSlash"] = "Inv_0021_inv_dash_strike_skill",
        ["hasUpwardSlash"] = "Inv_0022_inv_uppercut_skill",
        ["hasLantern"] = "Lumafly_Lantern0000",
        ["hasTramPass"] = "inv_item__0001_tram_pass",
        ["hasCityKey"] = "inv_item_city_key",
        ["hasSlykey"] = "inv_item__0002_storeroom_key",
        ["hasWhiteKey"] = "Elegant_Key",
        ["hasLoveKey"] = "inv_Love_Key",
        ["hasKingsBrand"] = "inv_white_brand",
        ["gotQueenFragment"] = "charm_white_left",
        ["gotKingFragment"] = "charm_white_right",
        [SharedItemTable.RoyalCharmState] = "charm_black",
        ["fireballLevel"] = "Inv_0025_spell_fireball_01",
        ["quakeLevel"] = "Inv_0026_spell_quake_01",
        ["screamLevel"] = "Inv_0024_spell_scream_01",
        [SharedItemTable.HeartPieces] = "HP_UI_010007",
        [SharedItemTable.VesselFragments] = "Inventory_soul_vessel_level_01",
        ["charmSlots"] = "Charm_Notch",
        ["simpleKeys"] = "inv_item__00014_graveyard_key",
        ["rancidEggs"] = "inv_rancid_egg",
        ["ore"] = "inv_item__0009_ore",
        ["trinket1"] = "inv_item__0013_wanderers-journal",
        ["trinket2"] = "inv_item__0012_hallownest-seal",
        ["trinket3"] = "inv_item__0010_Kings_idol",
        ["trinket4"] = "inv_item__0011_arcane-egg",
        [SharedItemTable.Essence] = "Dream_Orb_smaller0000",
        ["hasMap"] = "inv_item__0006_area_map",
        ["hasQuill"] = "inv_item__0004_quill",
        [SharedItemTable.Journal] = "achievement_Hunter_Journal",
        [StagStation] = "Inv_0011_Stag_Map",
        [Grub] = "pin_grub_location",
        [Geo] = "HUD_coin_shop",
        // The nail after each upgrade
        ["nail1"] = "nail_upgrade_0002_sharpened_nail",
        ["nail2"] = "nail_upgrade_0001_channel-nail",
        ["nail3"] = "nail_upgrade_03_coil_nail",
        ["nail4"] = "nail_upgrade_0000_pure-nail"
    };

    /// <summary>
    /// The name for the picture of a Stag Station.
    /// </summary>
    public const string StagStation = "stagStation";

    /// <summary>
    /// The name for the picture of a grub.
    /// </summary>
    public const string Grub = "grub";

    /// <summary>
    /// The name for the picture of Geo.
    /// </summary>
    private const string Geo = "geo";

    private const string GlowName = "light_effect_v02";

    /// <summary>
    /// A soft light to put behind a picture, or null if the game does not have it.
    /// </summary>
    public static Sprite Glow => Find(GlowName);

    /// <summary>
    /// The pictures that were found before.
    /// </summary>
    private static readonly Dictionary<string, Sprite> Sprites = new();

    /// <summary>
    /// Get the picture of an item.
    /// </summary>
    /// <param name="name">The name of the item in PlayerData.</param>
    /// <param name="value">The value that it has now, for things with levels.</param>
    /// <returns>The picture, or null if the game does not have it.</returns>
    public static Sprite Get(string name, int value) {
        if (name == RandomizerLogic.Grub) {
            name = Grub;
        } else if (name.StartsWith(RandomizerLogic.GeoPrefix)) {
            name = Geo;
        }

        // The game shows the unbreakable one to players who have it
        if (SharedItemTable.Unbreakable.TryGetValue(name, out var unbreakable)) {
            name = "gotCharm_" + unbreakable.Charm;
        }

        if (name.StartsWith("gotCharm_") && int.TryParse(name.Substring("gotCharm_".Length), out var charm)) {
            return CharmIconList.Instance ? CharmIconList.Instance.GetSprite(charm) : null;
        }

        // The maps of areas, pins and markers have no picture in the inventory
        if (SharedItemTable.AreaMaps.ContainsKey(name) || SharedItemTable.PinsAndMarkers.Contains(name)) {
            name = "hasMap";
        }

        if (name == SharedItemTable.NailUpgrades) {
            name = "nail" + value;
        }

        if (!SpriteNames.TryGetValue(name, out var spriteName)) {
            return null;
        }

        if (name.EndsWith("Level") && value > 1) {
            spriteName += "_level2";
        }

        return Find(spriteName);
    }

    private static Sprite Find(string spriteName) {
        if (!Sprites.TryGetValue(spriteName, out var sprite) || !sprite) {
            // Looking at all pictures takes a moment, so remember all of them at once
            var names = new HashSet<string>(SpriteNames.Values) { GlowName };
            foreach (var found in UnityEngine.Resources.FindObjectsOfTypeAll<Sprite>()
                         .Where(found => found && names.Contains(found.name.Replace("_level2", "")))) {
                Sprites[found.name] = found;
            }

            Sprites.TryGetValue(spriteName, out sprite);
        }

        return sprite;
    }
}
