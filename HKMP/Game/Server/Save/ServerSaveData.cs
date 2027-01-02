// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Randomizer;
using Hkmp.Logging;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;

namespace Hkmp.Game.Server.Save;

/// <summary>
/// Class that holds save data from a server. This consists of global data relating to the world and individual
/// data specific to each player. This class is only used for storing the save data while the server is running;
/// serialization of this data to the save file is done with <see cref="ModSaveFile"/>.
/// </summary>
internal class ServerSaveData {
    /// <summary>
    /// Name of the variable in PlayerData that denotes a Steel Soul save file.
    /// </summary>
    private const string SteelSoulVarName = "permadeathMode";
    /// <summary>
    /// Name of the variable in PlayerData that denotes a Godseeker save file.
    /// </summary>
    private const string GodseekerVarName = "bossRushMode";
    
    /// <summary>
    /// Name of the variable in PlayerData for the number of freed grubs.
    /// </summary>
    public const string GrubsVarName = "grubsCollected";
    /// <summary>
    /// The number of grubs in the game.
    /// </summary>
    private const int MaxGrubs = 46;

    /// <summary>
    /// Name of the variable in PlayerData for the number of collected flames of the Grimm Troupe.
    /// </summary>
    public const string FlamesVarName = "flamesCollected";
    /// <summary>
    /// Name of the variable in PlayerData for the level of Grimmchild.
    /// </summary>
    public const string GrimmchildLevelVarName = "grimmChildLevel";
    /// <summary>
    /// Name of the variable in PlayerData that is true once a player took the flame that Brumm offers.
    /// </summary>
    public const string BrummsFlameVarName = "gotBrummsFlame";
    /// <summary>
    /// The level of Grimmchild at which Brumm offers a flame. After this level there are no more flames to collect.
    /// </summary>
    private const int BrummLevel = 3;
    /// <summary>
    /// The number of flames that Grimm needs each time.
    /// </summary>
    private const int NeededFlames = 3;
    /// <summary>
    /// The name of the places where a Grimmkin appears. It is stored as activated once its flame is taken.
    /// </summary>
    public const string GrimmkinPlaceId = "Flamebearer Spawn";
    /// <summary>
    /// The level that Grimmchild needs for the Grimmkin of each room to appear.
    /// </summary>
    private static readonly Dictionary<string, int> GrimmkinLevels = new() {
        ["Mines_10"] = 1,
        ["Ruins1_28"] = 1,
        ["Fungus1_10"] = 1,
        ["Tutorial_01"] = 2,
        ["RestingGrounds_06"] = 2,
        ["Deepnest_East_03"] = 2,
        ["Fungus2_30"] = 3,
        ["Abyss_02"] = 3
    };

    /// <summary>
    /// The file path of the embedded resource file for the Godseeker overrides.
    /// </summary>
    private const string GodseekerFilePath = "Hkmp.Resource.save-data-godseeker.json";
    
    /// <summary>
    /// Save data that is the basis for a Godseeker file and should override player save data when initializing new
    /// save data.
    /// </summary>
    private static readonly Dictionary<ushort, byte[]> GodseekerOverrides;

    /// <summary>
    /// The index that corresponds with the Steel Soul variable.
    /// </summary>
    private static readonly ushort SteelSoulIndex;
    /// <summary>
    /// The index that corresponds with the Godseeker variable.
    /// </summary>
    private static readonly ushort GodseekerIndex;
    
    /// <summary>
    /// The global save data for the server. E.g. broken walls, open doors, etc.
    /// </summary>
    public Dictionary<ushort, byte[]> GlobalSaveData { get; set; }

    /// <summary>
    /// The player specific save data mapped to player's auth keys.
    /// </summary>
    public Dictionary<string, Dictionary<ushort, byte[]>> PlayerSaveData { get; set; }

    /// <summary>
    /// The last location of each player, by their auth key.
    /// </summary>
    public ConcurrentDictionary<string, PlayerLocation> PlayerLocations { get; set; } = new();

    /// <summary>
    /// The key in <see cref="GeoShares" /> for the states that objects had before anyone hit them in this world.
    /// </summary>
    private const string GeoShareStart = "";

    /// <summary>
    /// Up to which state each player got the Geo from geo rocks and chests, see
    /// <see cref="Hkmp.Game.Client.Save.GeoShares" />. By authentication key and then by index.
    /// </summary>
    public Dictionary<string, Dictionary<ushort, byte[]>> GeoShares { get; set; } = new();

    /// <summary>
    /// What players found while the rule Shared Items was on.
    /// </summary>
    public SharedItemLog SharedItems { get; set; } = new();

    /// <summary>
    /// Which item lies where, or null if the world is not randomized. Never changes after the world was started.
    /// </summary>
    public RandomizerData Randomizer { get; set; }

    /// <summary>
    /// Store that a geo rock was hit or a chest was opened, so players that did not get their Geo can still get it.
    /// </summary>
    public void AddGeoShare(ushort index, byte previousState) {
        var start = GetGeoShares(GeoShareStart);
        if (!start.ContainsKey(index)) {
            start[index] = [previousState];
        }
    }

    /// <summary>
    /// Store that a player got the Geo from a geo rock or chest.
    /// </summary>
    public void SetGeoShare(string authKey, ushort index, byte[] state) => GetGeoShares(authKey)[index] = state;

    /// <summary>
    /// Get the stored states for an authentication key.
    /// </summary>
    private Dictionary<ushort, byte[]> GetGeoShares(string authKey) {
        if (!GeoShares.TryGetValue(authKey, out var shares)) {
            GeoShares[authKey] = shares = new Dictionary<ushort, byte[]>();
        }

        return shares;
    }

    /// <summary>
    /// Static constructor for initializing the indices for the Steel Soul and Godseeker variables and the Godseeker
    /// overrides.
    /// </summary>
    static ServerSaveData() {
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(SteelSoulVarName, out SteelSoulIndex)) {
            Logger.Warn("Could not find index for steel soul variable");
        }
        
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(GodseekerVarName, out GodseekerIndex)) {
            Logger.Warn("Could not find index for godseeker variable");
        }
        
        var deserializedOverrides = FileUtil.LoadObjectFromEmbeddedJson<ModSaveFile.PlayerDataEntries>(GodseekerFilePath);
        GodseekerOverrides = EncodeUtil.ConvertToServerSaveData(new ModSaveFile.SaveData {
            PlayerDataEntries = deserializedOverrides
        });
    }
    
    public ServerSaveData() {
        GlobalSaveData = new Dictionary<ushort, byte[]>();
        PlayerSaveData = new Dictionary<string, Dictionary<ushort, byte[]>>();
    }

    /// <summary>
    /// The version of Hollow Knight of the players. Every player whose login is accepted sets it (they all have the same
    /// version); until then it is the version this build of the mod is for.
    /// </summary>
    public static string GameVersion { get; set; } = Version.Game;

    /// <summary>
    /// Get how many grubs are in the bottles with the given index, or 0 if it is not a grub bottle.
    /// </summary>
    public static int GetGrubs(ushort index) {
        if (!SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(index, out var item) ||
            !item.Id.StartsWith("Grub Bottle")) {
            return 0;
        }

        // In 1.5.78 the three bottles of the Collector have the same name, so the game saves them as one. Newer versions
        // call them Grub Bottle, Grub Bottle 2 and Grub Bottle 3
        return item.SceneName == "Ruins2_11" && item.Id == "Grub Bottle" && GameVersion == "1.5.78" ? 3 : 1;
    }

    /// <summary>
    /// Whether the number of collected flames can change when the value with the given index does.
    /// </summary>
    public static bool IsFlame(ushort index) =>
        SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(index, out var item)
            ? item.Id == GrimmkinPlaceId && GrimmkinLevels.ContainsKey(item.SceneName)
            : SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(index, out var name) &&
              name is GrimmchildLevelVarName or BrummsFlameVarName;

    /// <summary>
    /// Count the collected flames from the ones that were taken. Grimm only shows up, and the way to the Nightmare King only
    /// opens, with exactly as many flames as needed. Adding what each player sends would count a flame twice if players have
    /// their own enemies, and lose flames if a player hands over the old ones after another player found a new one.
    /// </summary>
    /// <param name="isNewLevel">Whether the flames of the level before were just handed over.</param>
    /// <returns>The number of flames, or null if it can't be known, such as after the last flame.</returns>
    public int? UpdateFlames(bool isNewLevel = false) {
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(FlamesVarName, out var index)) {
            return null;
        }

        var level = GetGrimmchildLevel();
        if (level is < 1 or > BrummLevel) {
            return null;
        }

        var count = GlobalSaveData.Count(data =>
            data.Value.Length > 0 && data.Value[0] == 1 &&
            SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(data.Key, out var item) &&
            item.Id == GrimmkinPlaceId && GrimmkinLevels.TryGetValue(item.SceneName, out var grimmkinLevel) &&
            grimmkinLevel == level
        );

        if (level == BrummLevel &&
            SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(BrummsFlameVarName, out var brummIndex) &&
            GlobalSaveData.TryGetValue(brummIndex, out var brumm) && brumm.Length > 0 && brumm[0] == 1) {
            count++;
        }

        // Older versions did not store which flames other players than the host took, so these are not lost
        if (!isNewLevel && GlobalSaveData.TryGetValue(index, out var value)) {
            count = System.Math.Max(count, (int) EncodeUtil.DecodeSaveDataValue(FlamesVarName, value));
        }

        count = System.Math.Min(count, NeededFlames);
        GlobalSaveData[index] = EncodeUtil.EncodeSaveDataValue(count);
        return count;
    }

    /// <summary>
    /// Get the level of Grimmchild in the world, which is 1 if nobody has it yet.
    /// </summary>
    public int GetGrimmchildLevel() =>
        SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(GrimmchildLevelVarName, out var index) &&
        GlobalSaveData.TryGetValue(index, out var value)
            ? (int) EncodeUtil.DecodeSaveDataValue(GrimmchildLevelVarName, value)
            : 1;

    /// <summary>
    /// Whether something else than a grub can be in a bottle, because the world is randomized.
    /// </summary>
    public bool IsRandomBottle(ushort index) =>
        Randomizer != null && GetGrubs(index) > 0 &&
        SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(index, out var item) &&
        Randomizer.TryGet(RandomizerLogic.MadeUpPrefix + item.Id, item.SceneName, out _);

    /// <summary>
    /// Whether a place has a grub because the world is randomized.
    /// </summary>
    public bool IsRandomGrub(ushort index) =>
        Randomizer != null && SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(index, out var item) &&
        Randomizer.TryGet(item.Id, item.SceneName, out var name) && name == RandomizerLogic.Grub;

    /// <summary>
    /// Get how many places with a grub any player took in a randomized world.
    /// </summary>
    private int GetRandomGrubs() => Randomizer == null ? 0 : PlayerSaveData.Values
        .SelectMany(save => save)
        .Where(data => data.Value.Length > 0 && data.Value[0] == 1 && IsRandomGrub(data.Key))
        .Select(data => data.Key)
        .Distinct()
        .Count();

    /// <summary>
    /// Update the number of freed grubs. It is at least the number of opened bottles, because older versions could miss
    /// some. It never gets lower, because the save file can have grubs of which the bottle is not known.
    /// </summary>
    /// <param name="added">How many grubs were freed just now.</param>
    /// <returns>The number of freed grubs.</returns>
    public int UpdateGrubs(int added = 0) {
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(GrubsVarName, out var index)) {
            return 0;
        }

        var current = GlobalSaveData.TryGetValue(index, out var value)
            ? (int) EncodeUtil.DecodeSaveDataValue(GrubsVarName, value)
            : 0;
        var freed = GlobalSaveData
            .Where(data => data.Value.Length > 0 && data.Value[0] == 1)
            .Sum(data => IsRandomBottle(data.Key) ? 0 : GetGrubs(data.Key));
        freed += GetRandomGrubs();

        var count = System.Math.Max(current, System.Math.Min(MaxGrubs, System.Math.Max(current + added, freed)));
        if (count != current) {
            GlobalSaveData[index] = EncodeUtil.EncodeSaveDataValue(count);
        }

        return count;
    }

    /// <summary>
    /// Get save data that contains global save data and player specific save data for the player with the given auth
    /// key. 
    /// </summary>
    /// <param name="authKey">The auth key that corresponds to the player for the player specific data.</param>
    /// <param name="hasOwnEnemies">Whether every player has their own enemies and bosses.</param>
    /// <param name="hasOwnBosses">Whether every player has their own bosses.</param>
    /// <returns>A dictionary mapping save data indices to byte encoded values.</returns>
    public CurrentSave GetCurrentSaveData(string authKey, bool hasOwnEnemies, bool hasOwnBosses) {
        UpdateGrubs();
        UpdateFlames();

        var currentSave = new CurrentSave();
        
        if (!PlayerSaveData.TryGetValue(authKey, out var playerSaveData)) {
            if (IsGodseeker()) {
                Logger.Debug("Global server data indicates Godseeker mode, adding overrides for new player data");
                // Obtain a new dictionary with the Godseeker overrides
                playerSaveData = new Dictionary<ushort, byte[]>(GodseekerOverrides);

                // And immediately store it in the player save data dictionary for future use
                PlayerSaveData[authKey] = playerSaveData;
            } else {
                playerSaveData = new Dictionary<ushort, byte[]>();
                currentSave.NewForPlayer = true;

                Logger.Debug("No save data for player yet, marking in CurrentSave");
            }
        }

        // Defeated enemies and bosses are either those of the world, or those of the player
        var saveData = new Dictionary<ushort, byte[]>();
        foreach (var data in GlobalSaveData) {
            if (!IsOwnValue(data.Key)) {
                saveData[data.Key] = data.Value;
            }
        }

        foreach (var data in playerSaveData) {
            if (!IsEnemyValue(data.Key) || IsOwnValue(data.Key) ||
                SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(data.Key, out var name) &&
                IsTakenEssence(name, data.Value) && IsWarriorDefeated(data.Key)) {
                saveData[data.Key] = data.Value;
            }
        }

        currentSave.SaveData = saveData;
        currentSave.Randomizer = Randomizer;

        currentSave.GeoShares = new Dictionary<ushort, byte[]>(GetGeoShares(GeoShareStart));
        foreach (var share in GetGeoShares(authKey)) {
            currentSave.GeoShares[share.Key] = share.Value;
        }

        if (!currentSave.NewForPlayer && PlayerLocations.TryGetValue(authKey, out var location)) {
            currentSave.Location = location;
        }

        return currentSave;

        bool IsOwnValue(ushort index) =>
            SaveDataMapping.Instance.TryGetVarProperties(index, out var varProps) &&
            varProps.Enemy && (hasOwnEnemies || hasOwnBosses && varProps.Boss);
    }

    /// <summary>
    /// The values of PlayerData that say where a player comes back after dying.
    /// </summary>
    private static readonly string[] RespawnNames = ["respawnScene", "respawnMarkerName", "respawnType", "mapZone"];

    /// <summary>
    /// Let a player who is new in this world start where the host is, instead of at the beginning of the game. Until they
    /// rest at a bench themselves, they come back at the bench of the host after dying.
    /// </summary>
    /// <param name="authKey">The auth key of the new player.</param>
    /// <param name="currentSave">The save data for the new player, which is changed.</param>
    /// <param name="hostKey">The auth key of the host, or null if there is none.</param>
    /// <param name="hostLocation">Where the host is now, or null to start at the bench of the host.</param>
    public void StartWithHost(string authKey, CurrentSave currentSave, string hostKey, PlayerLocation hostLocation) {
        if (hostKey == null || !PlayerSaveData.TryGetValue(hostKey, out var hostData)) {
            return;
        }

        var start = new Dictionary<ushort, byte[]>();
        foreach (var name in RespawnNames) {
            if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(name, out var index) ||
                !hostData.TryGetValue(index, out var value)) {
                return;
            }

            start[index] = value;
        }

        PlayerSaveData[authKey] = start;
        foreach (var data in start) {
            currentSave.SaveData[data.Key] = data.Value;
        }

        currentSave.NewForPlayer = false;
        currentSave.Location = hostLocation;
    }

    /// <summary>
    /// Whether a value says that a player took the Essence of a dream warrior.
    /// </summary>
    public static bool IsTakenEssence(string name, byte[] value) =>
        SharedItemTable.IsWarriorMark(name, out var takenValue) && value is { Length: 4 } &&
        BitConverter.ToInt32(value, 0) >= takenValue;

    /// <summary>
    /// Whether a dream warrior is defeated in the world.
    /// </summary>
    public bool IsWarriorDefeated(ushort index) =>
        GlobalSaveData.TryGetValue(index, out var value) && value is { Length: 4 } && BitConverter.ToInt32(value, 0) >= 1;

    /// <summary>
    /// The save file of the host says with one value that a dream warrior is defeated and that the host took the Essence.
    /// The first is true for everyone in the world, the second only for the host.
    /// </summary>
    /// <param name="hostKey">The authentication key of the host.</param>
    public void SeparateTakenEssence(string hostKey) {
        foreach (var data in GlobalSaveData.ToList()) {
            if (SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(data.Key, out var name) &&
                IsTakenEssence(name, data.Value)) {
                GetPlayerSaveData(hostKey)[data.Key] = data.Value;
                GlobalSaveData[data.Key] = EncodeUtil.EncodeSaveDataValue(1);
            }
        }
    }

    /// <summary>
    /// Get the save data of one player, which is new if there is none yet.
    /// </summary>
    public Dictionary<ushort, byte[]> GetPlayerSaveData(string authKey) {
        if (!PlayerSaveData.TryGetValue(authKey, out var playerSaveData)) {
            PlayerSaveData[authKey] = playerSaveData = new Dictionary<ushort, byte[]>();
        }

        return playerSaveData;
    }

    private static bool IsEnemyValue(ushort index) =>
        SaveDataMapping.Instance.TryGetVarProperties(index, out var varProps) && varProps.Enemy;

    /// <summary>
    /// Whether the global save data in this instance is for Steel Soul mode.
    /// </summary>
    /// <returns>True if the save data is for Steel Soul mode, false otherwise.</returns>
    public bool IsSteelSoul() {
        if (!GlobalSaveData.TryGetValue(SteelSoulIndex, out var value)) {
            return false;
        }

        return value.Length > 0 && value[0] != 0;
    }

    /// <summary>
    /// Whether the global save data in this instance is for Godseeker mode.
    /// </summary>
    /// <returns>True if the save data is for Godseeker mode, false otherwise.</returns>
    private bool IsGodseeker() {
        if (!GlobalSaveData.TryGetValue(GodseekerIndex, out var value)) {
            return false;
        }

        return value.Length > 0 && value[0] == 1;
    }
}
