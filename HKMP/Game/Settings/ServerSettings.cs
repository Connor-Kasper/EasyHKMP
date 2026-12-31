// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Server;
using Hkmp.Menu;

// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable AutoPropertyCanBeMadeGetOnly.Global
// ReSharper disable StringLiteralTypo

namespace Hkmp.Game.Settings;

/// <inheritdoc cref="IServerSettings" />
public class ServerSettings : IServerSettings, IEquatable<ServerSettings> {
    /// <inheritdoc />
    [SettingAlias("pvp")]
    [ModMenuSetting("PvP", "Players can hurt each other")]
    public bool IsPvpEnabled { get; set; }

    /// <inheritdoc />
    [SettingAlias("bodydamage")]
    [ModMenuSetting("Body Damage", "With PvP on, touching another player hurts")]
    public bool IsBodyDamageEnabled { get; set; } = true;

    /// <inheritdoc />
    [SettingAlias("globalmapicons")]
    [ModMenuSetting("Everyone on the Map", "Always show all players on the map")]
    public bool AlwaysShowMapIcons { get; set; }

    /// <inheritdoc />
    [SettingAlias("compassicon", "compassicons", "waywardicon", "waywardicons")]
    [ModMenuSetting("Compass Wearers on the Map", "Show players who wear Wayward Compass on the map")]
    public bool OnlyBroadcastMapIconWithWaywardCompass { get; set; } = true;

    /// <inheritdoc />
    [SettingAlias("names")]
    [ModMenuSetting("Show Names", "Show player names above their heads")]
    public bool DisplayNames { get; set; } = true;

    /// <inheritdoc />
    [SettingAlias("teams")]
    [ModMenuSetting("Teams", "Players can join teams")]
    public bool TeamsEnabled { get; set; }

    /// <inheritdoc />
    [SettingAlias("skins")]
    [ModMenuSetting("Skins", "Players can use skins")]
    public bool AllowSkins { get; set; } = true;

    /// <summary>
    /// Whether players see how many masks the others have.
    /// </summary>
    [SettingAlias("health")]
    [ModMenuSetting("Show Health", "Players can see how many masks the others have")]
    public bool ShowHealth { get; set; } = true;

    /// <summary>
    /// Whether all players share one pool of masks.
    /// </summary>
    [SettingAlias("sharedhealth")]
    [ModMenuSetting("Shared Health", "Everyone shares one pool of masks. When it runs out, everyone dies.")]
    public bool IsHealthShared { get; set; }

    /// <summary>
    /// Whether the items that lie around are mixed up in worlds that are started from now on. A world keeps what it was
    /// started with, see <see cref="Hkmp.Game.Randomizer.RandomizerData"/>.
    /// </summary>
    [SettingAlias("randomizer")]
    [ModMenuSetting("Randomizer", "Mixes up abilities, spells, charms, shops and more. Only for new saves.")]
    public bool IsRandomized { get; set; }

    /// <summary>
    /// Whether players can show emotes.
    /// </summary>
    [SettingAlias("emotes")]
    [ModMenuSetting("Emotes", "Players can show emotes above their heads")]
    public bool AllowEmotes { get; set; } = true;

    /// <inheritdoc />
    [SettingAlias("parries")]
    [ModMenuSetting("Parries", "With PvP on, nails can parry each other")]
    public bool AllowParries { get; set; } = true;

    /// <summary>
    /// Whether bosses have more health for every player in the room after the first: 50% more, or 100% more with
    /// <see cref="HasDoubleBossHealth"/>. Only for bosses that are shared.
    /// </summary>
    [SettingAlias("bosshealth")]
    [ModMenuSetting("More Boss Health", "Bosses get more health for each extra player in the room. Needs Enemies: Shared")]
    public bool HasBossHealth { get; set; }

    /// <summary>
    /// Whether <see cref="HasBossHealth"/> gives bosses 100% more health for every extra player instead of 50%. It is not
    /// one setting with three values, so the choice of hosts from before this existed stays.
    /// </summary>
    [SettingAlias("doublebosshealth")]
    public bool HasDoubleBossHealth { get; set; }

    /// <summary>
    /// Get how much of its normal health a boss gets for every player after the first.
    /// </summary>
    public float GetBossHealthPerPlayer() => !HasBossHealth ? 0f : HasDoubleBossHealth ? 1f : 0.5f;

    /// <summary>
    /// Whether all players use the same Geo. Only possible in the world of the host.
    /// </summary>
    [SettingAlias("sharedgeo")]
    [ModMenuSetting("Shared Geo", "Everyone uses the same Geo. Needs Saves: Host's World")]
    public bool IsGeoShared { get; set; }

    /// <summary>
    /// Whether the shared Geo stays when someone dies, instead of going in their shade.
    /// </summary>
    [SettingAlias("keepgeo")]
    [ModMenuSetting("When Someone Dies", "What happens to the shared Geo when someone dies")]
    public bool KeepGeoOnDeath { get; set; }

    /// <summary>
    /// Whether everyone gets the items and abilities that one player finds. Only possible in the world of the host.
    /// </summary>
    [SettingAlias("shareditems")]
    [ModMenuSetting("Shared Items", "When one player finds an item, everyone gets it. Needs Saves: Host's World")]
    public bool AreItemsShared { get; set; }

    /// <summary>
    /// The kinds of shared items, which can each be turned off. They only count while <see cref="AreItemsShared"/> is on, so
    /// rules from before they existed share everything.
    /// </summary>
    [SettingAlias("sharemovement")]
    [ModMenuSetting("Movement Abilities", "Mothwing Cloak, Mantis Claw, Crystal Heart, Monarch Wings, Shade Cloak and Isma's Tear")]
    public bool ShareMovement { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharespells")]
    [ModMenuSetting("Spells", "Vengeful Spirit, Desolate Dive, Howling Wraiths and their upgrades")]
    public bool ShareSpells { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharenailarts")]
    [ModMenuSetting("Nail Arts", "Cyclone Slash, Dash Slash and Great Slash")]
    public bool ShareNailArts { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharedreamnail")]
    [ModMenuSetting("Dream Nail", "The Dream Nail, its upgrade and Dreamgate")]
    public bool ShareDreamNail { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharecharms")]
    [ModMenuSetting("Charms", "Every charm, also the halves of Kingsoul and Void Heart")]
    public bool ShareCharms { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharemasks")]
    [ModMenuSetting("Masks and Soul Vessels", "Mask shards and vessel fragments")]
    public bool ShareMasks { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharenotches")]
    [ModMenuSetting("Charm Notches", "Notches that are found or bought from Salubra")]
    public bool ShareNotches { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharekeys")]
    [ModMenuSetting("Keys and Key Items", "Simple keys, Lumafly Lantern, Tram Pass, City Crest, Elegant Key, Love Key, King's Brand and more")]
    public bool ShareKeys { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharerelics")]
    [ModMenuSetting("Relics", "Wanderer's Journals, Hallownest Seals, King's Idols and Arcane Eggs")]
    public bool ShareRelics { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("shareore")]
    [ModMenuSetting("Pale Ore", "For the upgrades of the nail")]
    public bool ShareOre { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("shareeggs")]
    [ModMenuSetting("Rancid Eggs", "For getting a shade back from Confessor Jiji")]
    public bool ShareEggs { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharemaps")]
    [ModMenuSetting("Maps", "The map, the quill, the maps of areas, and the pins and markers from Iselda")]
    public bool ShareMaps { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharejournal")]
    [ModMenuSetting("Hunter's Journal", "The journal itself. The enemies in it are always shared")]
    public bool ShareJournal { get; set; } = true;

    /// <inheritdoc cref="ShareMovement" />
    [SettingAlias("sharenails", "sharenail")]
    [ModMenuSetting("Nail Upgrades", "When one player upgrades the nail at the Nailsmith, everyone's nail gets better. The buyer pays")]
    public bool ShareNails { get; set; } = true;

    /// <summary>
    /// Whether players who join the world of the host for the first time start where the host is, instead of at the start
    /// of the game. Only the host can change this.
    /// </summary>
    [SettingAlias("startwithhost", "startnexttohost")]
    [ModMenuSetting("Start Next to the Host", "New players start next to the host instead of at the start of the game")]
    public bool StartNextToHost { get; set; }

    /// <summary>
    /// Get the kinds of shared items that are on, by the names of their rules. None if Shared Items is off.
    /// </summary>
    public HashSet<string> GetSharedItemKinds() => AreItemsShared
        ? [..SharedItemTable.Kinds.Keys.Where(kind => (bool) GetType().GetProperty(kind)!.GetValue(this))]
        : [];

    /// <summary>
    /// Whether everyone gets the Essence that one player collects. Only possible in the world of the host.
    /// </summary>
    [SettingAlias("sharedessence")]
    [ModMenuSetting("Shared Essence", "Everyone gets the Essence that one player collects. Needs Saves: Host's World")]
    public bool IsEssenceShared { get; set; }

    /// <inheritdoc />
    [SettingAlias("naildmg")]
    [ModMenuSetting("Nail Damage", "The number of masks of damage that a player's nail swing deals")]
    public byte NailDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("elegydmg")]
    [ModMenuSetting("Grubberfly's Elegy Damage", "The number of masks of damage that Grubberfly's Elegy deals")]
    public byte GrubberflyElegyDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("vsdmg", "fireballdamage", "fireballdmg")]
    [ModMenuSetting("Vengeful Spirit Damage", "The number of masks of damage that Vengeful Spirit deals")]
    public byte VengefulSpiritDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("shadesouldmg")]
    [ModMenuSetting("Shade Soul Damage", "The number of masks of damage that Shade Soul deals")]
    public byte ShadeSoulDamage { get; set; } = 2;

    /// <inheritdoc />
    [SettingAlias("desolatedivedmg", "ddivedmg")]
    [ModMenuSetting("Desolate Dive Damage", "The number of masks of damage that Desolate Dive deals")]
    public byte DesolateDiveDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("descendingdarkdmg", "ddarkdmg")]
    [ModMenuSetting("Descending Dark Damage", "The number of masks of damage that Descending Dark deals")]
    public byte DescendingDarkDamage { get; set; } = 2;

    /// <inheritdoc />
    [SettingAlias("howlingwraithsdamage", "howlingwraithsdmg", "wraithsdmg")]
    [ModMenuSetting("Howling Wraiths Damage", "The number of masks of damage that Howling Wraiths deals")]
    public byte HowlingWraithDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("abyssshriekdmg", "shriekdmg")]
    [ModMenuSetting("Abyss Shriek Damage", "The number of masks of damage that Abyss Shriek deals")]
    public byte AbyssShriekDamage { get; set; } = 2;

    /// <inheritdoc />
    [SettingAlias("greatslashdmg")]
    [ModMenuSetting("Great Slash Damage", "The number of masks of damage that Great Slash deals")]
    public byte GreatSlashDamage { get; set; } = 2;

    /// <inheritdoc />
    [SettingAlias("dashslashdmg")]
    [ModMenuSetting("Dash Slash Damage", "The number of masks of damage that Dash Slash deals")]
    public byte DashSlashDamage { get; set; } = 2;

    /// <inheritdoc />
    [SettingAlias("cycloneslashdmg", "cyclonedmg")]
    [ModMenuSetting("Cyclone Slash Damage", "The number of masks of damage that Cyclone Slash deals")]
    public byte CycloneSlashDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("sporeshroomdmg")]
    [ModMenuSetting("Spore Shroom Damage", "The number of masks of damage that a Spore Shroom cloud deals")]
    public byte SporeShroomDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("sporedungshroomdmg", "dungshroomdmg")]
    [ModMenuSetting("Spore-Dung Shroom Damage", "The number of masks of damage that a Spore Shroom cloud with Defender's Crest deals")]
    public byte SporeDungShroomDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("thornsofagonydamage", "thornsofagonydmg", "thornsdamage", "thornsdmg")]
    [ModMenuSetting("Thorns of Agony Damage", "The number of masks of damage that the Thorns of Agony lash deals")]
    public byte ThornOfAgonyDamage { get; set; } = 1;

    /// <inheritdoc />
    [SettingAlias("sharpshadowdmg")]
    [ModMenuSetting("Sharp Shadow Damage", "The number of masks of damage that a Sharp Shadow dash deals")]
    public byte SharpShadowDamage { get; set; } = 1;

    /// <summary>
    /// Set all properties in this <see cref="ServerSettings"/> instance to the values from the given
    /// <see cref="ServerSettings"/> instance.
    /// </summary>
    /// <param name="serverSettings">The instance to copy from.</param>
    public void SetAllProperties(ServerSettings serverSettings) {
        // Use reflection to copy over all properties into this object
        foreach (var prop in GetType().GetProperties()) {
            if (!prop.CanRead || !prop.CanWrite) {
                continue;
            }

            prop.SetValue(this, prop.GetValue(serverSettings, null), null);
        }
    }

    /// <summary>
    /// Get a copy of this instance of the server settings.
    /// </summary>
    /// <returns>A new instance of the server settings with the same values as this instance.</returns>
    public ServerSettings GetCopy() {
        var serverSettings = new ServerSettings();
        serverSettings.SetAllProperties(this);

        return serverSettings;
    }

    /// <inheritdoc />
    public bool Equals(ServerSettings other) {
        if (ReferenceEquals(null, other)) {
            return false;
        }
    
        if (ReferenceEquals(this, other)) {
            return true;
        }
    
        foreach (var prop in GetType().GetProperties()) {
            if (!prop.CanRead) {
                continue;
            }
    
            if (prop.GetValue(this) != prop.GetValue(other)) {
                return false;
            }
        }
    
        return true;
    }
    
    /// <inheritdoc />
    public override bool Equals(object obj) {
        if (ReferenceEquals(null, obj)) {
            return false;
        }
    
        if (ReferenceEquals(this, obj)) {
            return true;
        }
    
        if (obj.GetType() != GetType()) {
            return false;
        }
    
        return Equals((ServerSettings) obj);
    }
    
    /// <inheritdoc />
    public override int GetHashCode() {
        unchecked {
            var hashCode = 0;
            var first = true;
            foreach (var prop in GetType().GetProperties()) {
                if (!prop.CanRead) {
                    continue;
                }
                
                var propHashCode = prop.GetValue(this).GetHashCode();
    
                if (first) {
                    hashCode = propHashCode;
                    first = false;
                    continue;
                }
    
                hashCode = (hashCode * 397) ^ propHashCode;
            }
    
            return hashCode;
        }
    }
    
    /// <summary>
    /// Indicates whether one <see cref="ServerSettings"/> is equal to another <see cref="ServerSettings"/>.
    /// </summary>
    /// <param name="left">The first <see cref="ServerSettings"/> to compare.</param>
    /// <param name="right">The second <see cref="ServerSettings"/> to compare.</param>
    /// <returns>true if <paramref name="left"/> is equal to <paramref name="right"/>; false otherwise.</returns>
    public static bool operator ==(ServerSettings left, ServerSettings right) {
        return Equals(left, right);
    }
    
    /// <summary>
    /// Indicates whether one <see cref="ServerSettings"/> is not equal to another <see cref="ServerSettings"/>.
    /// </summary>
    /// <param name="left">The first <see cref="ServerSettings"/> to compare.</param>
    /// <param name="right">The second <see cref="ServerSettings"/> to compare.</param>
    /// <returns>true if <paramref name="left"/> is not equal to <paramref name="right"/>; false otherwise.</returns>
    public static bool operator !=(ServerSettings left, ServerSettings right) {
        return !Equals(left, right);
    }
}
