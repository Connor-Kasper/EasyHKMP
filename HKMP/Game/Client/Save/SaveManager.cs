// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using Hkmp.Collection;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Room;
using Hkmp.Game.Server.Save;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Serialization;
using Hkmp.Util;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Hkmp.Logging.Logger;
using MapZone = GlobalEnums.MapZone;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Class that manages save data synchronisation.
/// </summary>
internal class SaveManager {
    /// <summary>
    /// The save data instance that contains mappings for what to sync and their indices.
    /// </summary>
    private static SaveDataMapping SaveDataMapping => SaveDataMapping.Instance;

    /// <summary>
    /// The PlayerData value that says the player is arriving by lift, and the entry gate of rooms when they do.
    /// </summary>
    private const string LiftArrival = "liftArrival";
    private const string LiftEntryGate = "elev_entrance";

    /// <summary>
    /// The net client instance to send save updates.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The entity manager to check whether we are scene host.
    /// </summary>
    private readonly EntityManager _entityManager;

    /// <summary>
    /// The save changes instance to apply immediate in-world changes from received save data.
    /// </summary>
    private readonly SaveChanges _saveChanges;

    /// <summary>
    /// List of data classes for each FSM that has a persistent int/bool or geo rock attached to it.
    /// </summary>
    private readonly List<PersistentFsmData> _persistentFsmData;

    /// <summary>
    /// Dictionary of BossSequenceDoor.Completion structs in the PlayerData for comparing changes against.
    /// </summary>
    private readonly Dictionary<string, BossSequenceDoor.Completion> _bsdCompHashes;

    /// <summary>
    /// Dictionary of BossStatue.Completion structs in the PlayerData for comparing changes against.
    /// </summary>
    private readonly Dictionary<string, BossStatue.Completion> _bsCompHashes;
    
    /// <summary>
    /// Dictionary of hash codes for list variables in the PlayerData for comparing changes against.
    /// </summary>
    private readonly Dictionary<string, int> _listHashes;

    /// <summary>
    /// List of FieldInfo for fields in PlayerData that are simple values that should be synced. Used for looping
    /// over to check for changes and network those changes.
    /// </summary>
    private readonly List<FieldInfo> _playerDataSimpleSyncFields;

    /// <summary>
    /// For each of the simple fields, the method that checks whether it changed.
    /// </summary>
    private readonly List<Func<PlayerData, PlayerData, bool>> _playerDataChangeChecks;

    /// <summary>
    /// Dictionary of variable names mapped to FieldInfo for fields in PlayerData that are compound values that should
    /// be synced. Used for resetting the instance of PlayerData for last values and checking for updates to compound
    /// values.
    /// </summary>
    private readonly List<FieldInfo> _playerDataCompoundSyncFields;

    /// <summary>
    /// The time in seconds between looking for changes of PlayerData. There are so many values that doing it with
    /// every frame would take longer than anything else that the mod does.
    /// </summary>
    private const float CheckInterval = 0.05f;

    /// <summary>
    /// The time from which to look for changes again.
    /// </summary>
    private float _nextCheckTime;

    /// <summary>
    /// The number of the frame in which we last looked for changes.
    /// </summary>
    private int _lastCheckFrame;

    /// <summary>
    /// PlayerData instance that contains the last values of the currently used PlayerData for comparison checking.
    /// </summary>
    private PlayerData _lastPlayerData;

    /// <summary>
    /// Whether the player is hosting the server, which means that player specific save data is not networked
    /// to the server.
    /// </summary>
    public bool IsHostingServer { get; set; }

    /// <summary>
    /// Whether the save file of the host still has to be checked for the cost of Void Heart, see
    /// <see cref="DerivedData.UpdateVoidHeart" />.
    /// </summary>
    private bool _isHostUnchecked;

    /// <summary>
    /// Whether every player has their own enemies and bosses, while the rest of the world is shared.
    /// </summary>
    public bool HasOwnEnemies { get; set; }

    /// <summary>
    /// Whether every player has their own value for this, because it is about an enemy or boss that is not shared.
    /// </summary>
    private bool IsOwn(SaveDataMapping.VarProperties varProps) =>
        varProps.Enemy && (HasOwnEnemies || OwnBosses.IsOn && varProps.Boss);

    /// <summary>
    /// The defeated enemies of unfinished arenas that only exist in our game.
    /// </summary>
    private readonly HashSet<PersistentItemKey> _ownArenaEnemies = [];

    /// <summary>
    /// Gives each player their own Geo from rocks and chests that were broken while they were somewhere else.
    /// </summary>
    public GeoShares GeoShares { get; }

    /// <summary>
    /// The items that became activated (opened, broken, defeated) because of another player.
    /// </summary>
    private readonly HashSet<PersistentItemKey> _receivedBools = [];

    /// <summary>
    /// The number of hits left for the geo rocks that were hit by another player.
    /// </summary>
    private readonly Dictionary<PersistentItemKey, int> _receivedGeoRocks = new();

    /// <summary>
    /// Function to check whether there are no other players on the server.
    /// </summary>
    public Func<bool> IsAlone { get; set; }
    
    public SaveManager(NetClient netClient, EntityManager entityManager) {
        _netClient = netClient;
        _entityManager = entityManager;
        _saveChanges = new SaveChanges();
        GeoShares = new GeoShares(netClient);

        _persistentFsmData = [];
        _bsdCompHashes = new Dictionary<string, BossSequenceDoor.Completion>();
        _bsCompHashes = new Dictionary<string, BossStatue.Completion>();
        _listHashes = new Dictionary<string, int>();
        _playerDataSimpleSyncFields = [];
        _playerDataChangeChecks = [];
        _playerDataCompoundSyncFields = [];
    }

    /// <summary>
    /// Initializes the save manager by loading the save data json.
    /// </summary>
    public void Initialize() {
        _netClient.ConnectEvent += _ => OnConnect();

        foreach (var field in typeof(PlayerData).GetFields()) {
            var fieldName = field.Name;

            if (!SaveDataMapping.PlayerDataVarProperties.TryGetValue(fieldName, out var varProps) 
                || !varProps.Sync
            ) {
                continue;
            }
            
            var compoundField = SaveDataMapping.StringListVariables.Contains(fieldName) ||
                                SaveDataMapping.BossSequenceDoorCompletionVariables.Contains(fieldName) ||
                                SaveDataMapping.BossStatueCompletionVariables.Contains(fieldName) ||
                                SaveDataMapping.VectorListVariables.Contains(fieldName) ||
                                SaveDataMapping.IntListVariables.Contains(fieldName);

            if (compoundField) {
                _playerDataCompoundSyncFields.Add(field);
            } else {
                _playerDataSimpleSyncFields.Add(field);
                _playerDataChangeChecks.Add(PlayerDataFields.CreateChangeCheck(field));
            }
        }

        On.GameManager.BeginSceneTransition += OnBeginSceneTransition;
    }

    /// <summary>
    /// The big lifts (Crossroads to the City, the City to the Resting Grounds) set 'liftArrival' when they leave a room
    /// with the player in them, and the lift in the next room takes the player out of it again. If it is still set when
    /// the player walks into such a room, that lift takes the player into it and keeps them there: forget it then.
    /// Older versions shared it with every player of a world, and a world or save file can still have it.
    /// </summary>
    private static void OnBeginSceneTransition(
        On.GameManager.orig_BeginSceneTransition orig,
        global::GameManager self,
        global::GameManager.SceneLoadInfo info
    ) {
        if (info.EntryGateName != LiftEntryGate && PlayerData.instance.GetBoolInternal(LiftArrival)) {
            Logger.Info($"Entering {info.SceneName} at '{info.EntryGateName}', not by lift, clearing {LiftArrival}");
            PlayerData.instance.SetBoolInternal(LiftArrival, false);
        }

        orig(self, info);
    }

    /// <summary>
    /// Register the relevant hooks for save-related operations.
    /// </summary>
    public void RegisterHooks() {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdatePersistents;

        _receivedBools.Clear();
        _receivedGeoRocks.Clear();
        _ownArenaEnemies.Clear();
        Achievements.Clear();

        On.SceneData.SaveMyState_PersistentBoolData += OnSaveBool;
        On.SceneData.SaveMyState_GeoRockData += OnSaveGeoRock;
        On.HealthManager.Die += OnEnemyDie;
        On.GameManager.ResetSemiPersistentItems += OnResetItems;
    }

    /// <summary>
    /// Deregister the relevant hooks for save-related operations.
    /// </summary>
    public void DeregisterHooks() {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnSceneChanged;

        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdatePersistents;

        On.SceneData.SaveMyState_PersistentBoolData -= OnSaveBool;
        On.SceneData.SaveMyState_GeoRockData -= OnSaveGeoRock;
        On.HealthManager.Die -= OnEnemyDie;
        On.GameManager.ResetSemiPersistentItems -= OnResetItems;
    }

    /// <summary>
    /// Look for changes of PlayerData every few frames.
    /// </summary>
    private void OnUpdate() {
        if (Time.unscaledTime >= _nextCheckTime) {
            CheckChanges();
        }

        Achievements.Update();
    }

    /// <summary>
    /// Send the changes of PlayerData since the last time.
    /// </summary>
    private void CheckChanges() {
        _nextCheckTime = Time.unscaledTime + CheckInterval;
        _lastCheckFrame = Time.frameCount;

        OnUpdatePlayerData();
        OnUpdateCompounds();
    }

    /// <summary>
    /// Callback method for when the game stores the state of an item, for example when leaving the room. If another player
    /// activated the item while we were in the room, our own object may not know this and would undo it.
    /// </summary>
    private void OnSaveBool(
        On.SceneData.orig_SaveMyState_PersistentBoolData orig,
        SceneData self,
        PersistentBoolData data
    ) {
        if (!data.activated &&
            _receivedBools.Contains(new PersistentItemKey { Id = data.id, SceneName = data.sceneName })) {
            data.activated = true;
        }

        orig(self, data);
    }

    /// <summary>
    /// Callback method for when the game stores the state of a geo rock, see <see cref="OnSaveBool"/>.
    /// </summary>
    private void OnSaveGeoRock(On.SceneData.orig_SaveMyState_GeoRockData orig, SceneData self, GeoRockData data) {
        var key = new PersistentItemKey { Id = data.id, SceneName = data.sceneName };
        if (_receivedGeoRocks.TryGetValue(key, out var hitsLeft) && data.hitsLeft > hitsLeft) {
            data.hitsLeft = hitsLeft;
        }

        orig(self, data);
    }

    /// <summary>
    /// Forget what other players did to the items that come back when resting at a bench.
    /// </summary>
    private void ForgetResetItems() {
        _receivedBools.RemoveWhere(key =>
            SaveDataMapping.PersistentBoolVarProperties.TryGetValue(key, out var varProps) && varProps.Reset
        );
    }

    /// <summary>
    /// Callback method for when an enemy dies. Enemies store in the save data that they are dead, but not in an FSM like
    /// other objects, so this is not noticed by <see cref="OnUpdatePersistents"/>.
    /// </summary>
    private void OnEnemyDie(
        On.HealthManager.orig_Die orig,
        HealthManager self,
        float? attackDirection,
        AttackTypes attackType,
        bool ignoreEvasion
    ) {
        // Get these first, because the enemy can be destroyed when it dies
        var item = self.GetComponent<PersistentBoolItem>();
        var key = item ? PersistentItemKey.Of(item) : null;
        var wasDead = self.GetIsDead();
        var isOwnBoss = OwnBosses.IsOwnBoss(self.gameObject);

        orig(self, attackDirection, attackType, ignoreEvasion);

        // Enemies that another player simulates are copies that do not have a key in the mapping
        if (key == null || wasDead || !self.GetIsDead() || !_netClient.IsConnected) {
            return;
        }

        if (SaveDataMapping.PersistentBoolVarProperties.TryGetValue(key, out var varProps) && varProps.Sync &&
            SaveDataMapping.PersistentBoolIndices.TryGetValue(key, out var index)) {
            if (isOwnBoss && !varProps.Boss) {
                // This would also remove the enemy from the arena of the others
                _ownArenaEnemies.Add(key);
                return;
            }

            Logger.Info($"Sending that enemy {key} is dead as save update");

            _netClient.UpdateManager.SetSaveUpdate(index, BitConverter.GetBytes(true));
        }
    }

    /// <summary>
    /// Callback method for when the game brings back enemies, because the player rested at a bench or died.
    /// </summary>
    private void OnResetItems(On.GameManager.orig_ResetSemiPersistentItems orig, global::GameManager self) {
        var hero = HeroController.instance;

        // With shared enemies, the death of one player should not bring back the enemies that the others defeated
        if (_netClient.IsConnected && !HasOwnEnemies && hero && hero.cState.dead && IsAlone?.Invoke() == false) {
            Logger.Info("Player died while others are playing, not bringing back enemies");

            // Arenas that are not shared start again
            foreach (var data in SceneData.instance.persistentBoolItems) {
                if (data.semiPersistent && _ownArenaEnemies.Contains(new PersistentItemKey { Id = data.id, SceneName = data.sceneName })) {
                    data.activated = false;
                }
            }

            _ownArenaEnemies.Clear();
            return;
        }

        ForgetResetItems();
        orig(self);

        if (_netClient.IsConnected) {
            _netClient.UpdateManager.SetSaveUpdate(SaveUpdate.BenchRest, []);
        }
    }

    /// <summary>
    /// Whether a change of a value that normally only the scene host sends should still be sent. This is the case for
    /// things that only go one way, such as opening a door or breaking a wall. Otherwise, these would be lost if it did
    /// not also happen in the game of the scene host.
    /// </summary>
    private bool CanSend(SaveDataMapping.VarProperties varProps, bool isUnlock) =>
        HasOwnEnemies || IsOwn(varProps) || varProps.IgnoreSceneHost || isUnlock || _entityManager.IsSceneHost;

    /// <summary>
    /// Callback method for when the player connects to a server, so we can reset the player data.
    /// </summary>
    private void OnConnect() {
        ResetLastPlayerData();
        _isHostUnchecked = IsHostingServer;
    }

    /// <summary>
    /// Resets the PlayerData instance that stores the last values of all synchronised fields.
    /// </summary>
    private void ResetLastPlayerData() {
        var pd = PlayerData.instance;

        var pdConstructor = typeof(PlayerData).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.CreateInstance | BindingFlags.Instance,
            null,
            [],
            null
        );
        if (pdConstructor == null) {
            Logger.Error("Could not find protected constructor of PlayerData");
            return;
        }
        
        _lastPlayerData = (PlayerData) pdConstructor.Invoke([]);

        foreach (var field in _playerDataSimpleSyncFields) {
            var value = field.GetValue(pd);
            field.SetValue(_lastPlayerData, value);
        }

        foreach (var field in _playerDataCompoundSyncFields) {
            var value = field.GetValue(pd);
            field.SetValue(_lastPlayerData, GetCompoundCopy(value));
        }
    }
    
    /// <summary>
    /// Update hook to check for changes in the PlayerData instance.
    /// </summary>
    private void OnUpdatePlayerData() {
        var pd = PlayerData.instance;
        if (_lastPlayerData == null) {
            return;
        }

        var gm = global::GameManager.instance;
        if (!gm) {
            return;
        }

        if (gm.gameState == GameState.MAIN_MENU) {
            return;
        }

        WorldPlayTime.Update();

        // In a pantheon, the charms can be taken away for a while
        if (_isHostUnchecked && gm.gameState == GameState.PLAYING && !BossSequenceController.IsInSequence) {
            _isHostUnchecked = false;
            DerivedData.UpdateVoidHeart();
        }

        for (var i = 0; i < _playerDataSimpleSyncFields.Count; i++) {
            if (_playerDataChangeChecks[i].Invoke(pd, _lastPlayerData)) {
                OnPlayerDataChanged(_playerDataSimpleSyncFields[i], pd);
            }
        }
    }

    /// <summary>
    /// Callback method for when the value of a field in the player data changed.
    /// </summary>
    private void OnPlayerDataChanged(FieldInfo field, PlayerData pd) {
        var currentValue = field.GetValue(pd);
        var lastValue = field.GetValue(_lastPlayerData);

        Logger.Debug($"PlayerData value changed from: {lastValue} to {currentValue}");

        field.SetValue(_lastPlayerData, currentValue);

        if (field.FieldType == typeof(int)) {
            CheckSendSaveUpdate(
                field.Name, 
                () => EncodeSaveDataValue(currentValue), 
                () => {
                    var delta = (int) currentValue - (int) lastValue;
                    return EncodeSaveDataValue(delta);
                }
            );
        } else {
            CheckSendSaveUpdate(
                field.Name,
                () => EncodeSaveDataValue(currentValue),
                isUnlock: currentValue is true
            );
        }
    }

    /// <summary>
    /// Watch the state of an object in this room, to send it when it changes.
    /// </summary>
    private void AddPersistentBool(PersistentBoolItem persistentBoolItem) {
        var itemObject = persistentBoolItem.gameObject;

        var persistentItemData = PersistentItemKey.Of(persistentBoolItem);

        Logger.Info($"Found persistent bool in scene: {persistentItemData}");

        Func<bool> getCurrentBoolFunc = null;
        Action<bool> setCurrentBoolAction = null;
        Func<bool> setOffFunc = null;

        var fsm = FSMUtility.FindFSMWithPersistentBool(itemObject.GetComponents<PlayMakerFSM>());
        if (fsm) {
            var fsmBool = fsm.FsmVariables.GetFsmBool("Activated");
            getCurrentBoolFunc = () => fsmBool.Value;
            setCurrentBoolAction = value => fsmBool.Value = value;
            setOffFunc = () => SaveChanges.SetOff(fsm);
        }

        var vinePlatform = itemObject.GetComponent<VinePlatform>();
        if (vinePlatform) {
            getCurrentBoolFunc = () => ReflectionHelper.GetField<VinePlatform, bool>(vinePlatform, "activated");
            setCurrentBoolAction = value => ReflectionHelper.SetField(vinePlatform, "activated", value);
            setOffFunc = () => RoomObjects.CutVine(vinePlatform);
        }

        var breakable = itemObject.GetComponent<Breakable>();
        if (breakable) {
            getCurrentBoolFunc = () => ReflectionHelper.GetField<Breakable, bool>(breakable, "isBroken");
            setCurrentBoolAction = value => ReflectionHelper.SetField(breakable, "isBroken", value);
            setOffFunc = () => {
                breakable.Break(70f, 110f, 1f);
                return true;
            };
        }

        var dreamPlant = itemObject.GetComponent<DreamPlant>();
        if (dreamPlant) {
            getCurrentBoolFunc = () => ReflectionHelper.GetField<DreamPlant, bool>(dreamPlant, "completed");
            setCurrentBoolAction = value => ReflectionHelper.SetField(dreamPlant, "completed", value);
        }
        
        var dreamPlantOrb = itemObject.GetComponent<DreamPlantOrb>();
        if (dreamPlantOrb) {
            getCurrentBoolFunc = () => ReflectionHelper.GetField<DreamPlantOrb, bool>(dreamPlantOrb, "pickedUp");
            setCurrentBoolAction = value => ReflectionHelper.SetField(dreamPlantOrb, "pickedUp", value);
        }

        if (getCurrentBoolFunc == null) {
            return;
        }
        
        var persistentFsmData = new PersistentFsmData {
            PersistentItemKey = persistentItemData,
            GetCurrentBool = getCurrentBoolFunc,
            SetCurrentBool = setCurrentBoolAction,
            LastBoolValue = getCurrentBoolFunc.Invoke(),
            KnownBool = SceneData.instance.FindMyState(new PersistentBoolData {
                id = persistentItemData.Id,
                sceneName = persistentItemData.SceneName
            })?.activated,
            Fsm = fsm,
            SetOff = setOffFunc
        };

        _persistentFsmData.Add(persistentFsmData);
        GeoShares.OnEnterRoom(persistentFsmData);
    }

    /// <summary>
    /// Callback method for when the scene changes. Used to check for GeoRock, PersistentInt and PersistentBool
    /// instances in the scene.
    /// </summary>
    /// <param name="oldScene">The old scene.</param>
    /// <param name="newScene">The new scene.</param>
    private void OnSceneChanged(Scene oldScene, Scene newScene) {
        _persistentFsmData.Clear();

        foreach (var geoRock in Object.FindObjectsOfType<GeoRock>()) {
            var geoRockObject = geoRock.gameObject;

            if (geoRockObject.scene != newScene) {
                continue;
            }

            var persistentItemData = new PersistentItemKey {
                Id = geoRockObject.name,
                SceneName = global::GameManager.GetBaseSceneName(geoRockObject.scene.name)
            };

            Logger.Info($"Found Geo Rock in scene: {persistentItemData}");

            var fsm = geoRock.GetComponent<PlayMakerFSM>();
            if (!fsm) {
                Logger.Info("  Could not find FSM belonging to Geo Rock object, skipping");
                continue;
            }

            var fsmInt = fsm.FsmVariables.GetFsmInt("Hits");

            var persistentFsmData = new PersistentFsmData {
                PersistentItemKey = persistentItemData,
                GetCurrentInt = () => fsmInt.Value,
                SetCurrentInt = value => fsmInt.Value = value,
                LastIntValue = fsmInt.Value,
                KnownInt = SceneData.instance.FindMyState(new GeoRockData {
                    id = persistentItemData.Id,
                    sceneName = persistentItemData.SceneName
                })?.hitsLeft,
                Fsm = fsm
            };

            _persistentFsmData.Add(persistentFsmData);
            GeoShares.OnEnterRoom(persistentFsmData);
        }

        // The places where a Grimmkin appears are not active here, because it is not known yet who simulates the enemies.
        // Without them, nobody else knew that a flame was taken, and another player could take the same one again
        foreach (var persistentBoolItem in Resources.FindObjectsOfTypeAll<PersistentBoolItem>()) {
            if (persistentBoolItem.gameObject.scene == newScene && (
                    persistentBoolItem.gameObject.activeInHierarchy ||
                    PersistentItemKey.Of(persistentBoolItem).Id == ServerSaveData.GrimmkinPlaceId)) {
                AddPersistentBool(persistentBoolItem);
            }
        }

        foreach (var persistentIntItem in Object.FindObjectsOfType<PersistentIntItem>()) {
            var itemObject = persistentIntItem.gameObject;

            if (itemObject.scene != newScene) {
                continue;
            }

            var persistentItemData = PersistentItemKey.Of(persistentIntItem);

            Logger.Info($"Found persistent int in scene: {persistentItemData}");

            var fsm = FSMUtility.FindFSMWithPersistentBool(itemObject.GetComponents<PlayMakerFSM>());
            if (!fsm) {
                Logger.Info("  Could not find FSM belonging to persistent int object, skipping");
                continue;
            }

            var fsmInt = fsm.FsmVariables.GetFsmInt("Value");

            var persistentFsmData = new PersistentFsmData {
                PersistentItemKey = persistentItemData,
                GetCurrentInt = () => fsmInt.Value,
                SetCurrentInt = value => fsmInt.Value = value,
                LastIntValue = fsmInt.Value,
                KnownInt = SceneData.instance.FindMyState(new PersistentIntData {
                    id = persistentItemData.Id,
                    sceneName = persistentItemData.SceneName
                })?.value,
                Fsm = fsm
            };

            _persistentFsmData.Add(persistentFsmData);
        }
    }

    /// <summary>
    /// Checks if a save update should be sent and send it using the encode function to encode the value of the
    /// changed variable.
    /// </summary>
    /// <param name="name">The name of the variable that was changed.</param>
    /// <param name="encodeFunc">Function to encode the value of the variable to a byte array.</param>
    /// <param name="deltaEncodeFunc">Function to encode the delta value of the variable of the type is applicable.
    /// </param>
    /// <param name="isUnlock">Whether a boolean variable changed to true.</param>
    private void CheckSendSaveUpdate(
        string name,
        Func<byte[]> encodeFunc,
        Func<byte[]> deltaEncodeFunc = null,
        bool isUnlock = false
    ) {
        // If we are not connected or the 'permadeathMode' is 2, meaning we have broken/lost Steel Soul
        if (!_netClient.IsConnected || PlayerData.instance.GetInt("permadeathMode") == 2) {
            return;
        }
        
        if (!SaveDataMapping.PlayerDataVarProperties.TryGetValue(name, out var varProps)) {
            Logger.Info($"Not in save data values, not sending save update ({name})");
            return;
        }

        if (!varProps.Sync) {
            Logger.Info($"Value should not sync, not sending save update ({name})");
            return;
        }
        
        // If we should do the scene host check and the player is not scene host, skip sending
        // Each player takes the Essence of a defeated dream warrior themselves
        var isTakenEssence = SharedItemTable.IsWarriorMark(name, out var takenValue) &&
                             PlayerData.instance.GetIntInternal(name) >= takenValue;
        if (!CanSend(varProps, isUnlock || isTakenEssence ||
                     GuestProgress.IsAllowed(name, SceneUtil.GetCurrentSceneName()))) {
            Logger.Info($"Not scene host, but required, not sending save update ({name})");
            return;
        }

        if (!SaveDataMapping.PlayerDataIndices.TryGetValue(name, out var index)) {
            Logger.Info($"Cannot find save data index, not sending save update ({name})");
            return;
        }

        Func<byte[]> toUseEncodeFunc;
        if (varProps.Additive && deltaEncodeFunc != null && !IsOwn(varProps)) {
            toUseEncodeFunc = deltaEncodeFunc;
            
            Logger.Debug($"Sending \"{name}\" as save update (additive)");
        } else {
            toUseEncodeFunc = encodeFunc;
            
            Logger.Debug($"Sending \"{name}\" as save update");
        }

        _netClient.UpdateManager.SetSaveUpdate(
            index,
            toUseEncodeFunc.Invoke()
        );
    }

    /// <summary>
    /// Called every unity update. Used to check for changes in the GeoRock/PersistentInt/PersistentBool FSMs.
    /// </summary>
    private void OnUpdatePersistents() {
        using var enumerator = _persistentFsmData.GetEnumerator();

        while (enumerator.MoveNext()) {
            var persistentFsmData = enumerator.Current;
            if (persistentFsmData == null) {
                continue;
            }

            if (persistentFsmData.IsInt) {
                var value = persistentFsmData.GetCurrentInt.Invoke();
                if (value == persistentFsmData.LastIntValue) {
                    continue;
                }

                var previousValue = persistentFsmData.LastIntValue;
                var isLower = value < previousValue;

                persistentFsmData.LastIntValue = value;

                var itemData = persistentFsmData.PersistentItemKey;

                // The object only took over the state that it already had in the shared world
                if (value == persistentFsmData.KnownInt) {
                    continue;
                }

                persistentFsmData.KnownInt = value;

                Logger.Info($"Value for {itemData} changed to: {value}");

                if (!_netClient.IsConnected) {
                    continue;
                }

                if (SaveDataMapping.GeoRockBools.TryGetValue(itemData, out var shouldSync) && shouldSync) {
                    if (!_entityManager.IsSceneHost && !HasOwnEnemies && !isLower) {
                        Logger.Info(
                            $"Not scene host, not sending geo rock save update ({itemData.Id}, {itemData.SceneName})");
                        continue;
                    }
                    
                    if (!SaveDataMapping.GeoRockIndices.TryGetValue(itemData, out var index)) {
                        Logger.Info(
                            $"Cannot find geo rock save data index, not sending save update ({itemData.Id}, {itemData.SceneName})");
                        continue;
                    }

                    Logger.Info($"Sending geo rock ({itemData.Id}, {itemData.SceneName}) as save update");

                    GeoShares.OnChangeHere(index, value);

                    // The old value tells the server what the other players did not get yet
                    _netClient.UpdateManager.SetSaveUpdate(
                        index,
                        [(byte) value, (byte) previousValue]
                    );
                } else if (
                    SaveDataMapping.PersistentIntVarProperties.TryGetValue(itemData, out var varProps) && 
                    varProps.Sync
                ) {
                    // If we should do the scene host check and the player is not scene host, skip sending
                    if (!CanSend(varProps, false)) {
                        Logger.Info(
                            $"Not scene host, not sending persistent int save update ({itemData.Id}, {itemData.SceneName})");
                        continue;
                    }

                    if (!SaveDataMapping.PersistentIntIndices.TryGetValue(itemData, out var index)) {
                        Logger.Info(
                            $"Cannot find persistent int save data index, not sending save update ({itemData.Id}, {itemData.SceneName})");
                        continue;
                    }

                    Logger.Info($"Sending persistent int ({itemData.Id}, {itemData.SceneName}) as save update");

                    _netClient.UpdateManager.SetSaveUpdate(
                        index,
                        [(byte) value]
                    );
                } else {
                    Logger.Info("Cannot find persistent int/geo rock data bool, not sending save update");
                }
            } else {
                var value = persistentFsmData.GetCurrentBool.Invoke();
                if (value == persistentFsmData.LastBoolValue) {
                    continue;
                }

                persistentFsmData.LastBoolValue = value;

                var itemData = persistentFsmData.PersistentItemKey;

                // The object only took over the state that it already had in the shared world
                if (value == persistentFsmData.KnownBool) {
                    continue;
                }

                persistentFsmData.KnownBool = value;

                Logger.Info($"Value for {itemData} changed to: {value}");
                
                if (!_netClient.IsConnected) {
                    continue;
                }

                if (!SaveDataMapping.PersistentBoolVarProperties.TryGetValue(itemData, out var varProps) ||
                    !varProps.Sync) {
                    Logger.Info(
                        $"Not in persistent bool save data values or false in sync props, not sending save update ({itemData.Id}, {itemData.SceneName})");
                    continue;
                }
                
                // If we should do the scene host check and the player is not scene host, skip sending
                if (!CanSend(varProps, value)) {
                    Logger.Info(
                        $"Not scene host, not sending persistent bool save update ({itemData.Id}, {itemData.SceneName})");
                    continue;
                }

                if (!SaveDataMapping.PersistentBoolIndices.TryGetValue(itemData, out var index)) {
                    Logger.Info(
                        $"Cannot find persistent bool save data index, not sending save update ({itemData.Id}, {itemData.SceneName})");
                    continue;
                }

                Logger.Info($"Sending persistent bool ({itemData.Id}, {itemData.SceneName}) as save update");

                if (value && GeoShares.IsGeoChest(persistentFsmData)) {
                    GeoShares.OnChangeHere(index, 0);
                }

                _netClient.UpdateManager.SetSaveUpdate(
                    index,
                    BitConverter.GetBytes(value)
                );
            }
        }
    }

    /// <summary>
    /// Called every unity update. Used to check for changes in non-primitive variables in the PlayerData.
    /// </summary>
    private void OnUpdateCompounds() {
        // Separate from the check, because the lambdas create garbage even if nothing changed
        void OnChanged<TVar>(string varName, TVar currentValue, Func<object, object, byte[]> deltaEncodeFunc) {
            Logger.Debug($"Compound variable ({varName}) changed value");

            if (deltaEncodeFunc == null) {
                CheckSendSaveUpdate(varName, () => EncodeSaveDataValue(currentValue));
            } else {
                var lastValue = _lastPlayerData.GetVariableInternal<TVar>(varName);

                CheckSendSaveUpdate(
                    varName,
                    () => EncodeSaveDataValue(currentValue),
                    () => deltaEncodeFunc.Invoke(currentValue, lastValue)
                );

                // Also update the current value in the PlayerData instance for last values
                // We copy the value, because otherwise it will be updated whenever the list is updated
                _lastPlayerData.SetVariableInternal(varName, (TVar) GetCompoundCopy(currentValue));
            }
        }

        void CheckUpdates<TVar, TCheck>(
            List<string> variableNames,
            Dictionary<string, TCheck> checkDict,
            Func<TVar, TCheck> newCheckFunc,
            Func<TCheck, TCheck, bool> changeFunc,
            Func<object, object, byte[]> deltaEncodeFunc = null
        ) {
            foreach (var varName in variableNames) {
                // Get current value from player data based on the variable name
                var currentValue = PlayerDataFields.Get<TVar>(PlayerData.instance, varName);
                // Get the value with which to check whether this current value is new or not
                // In some cases this is the same value, in others this is a hash of the value
                var currentCheckValue = newCheckFunc.Invoke(currentValue);

                // Check if the dictionary contains the last value to check against
                if (!checkDict.TryGetValue(varName, out var lastCheckValue)) {
                    // If not, we put the value in the dictionary and continue
                    checkDict[varName] = currentCheckValue;
                    continue;
                }

                // Invoke the change function to check whether there is a difference between the current and last value
                if (!changeFunc(currentCheckValue, lastCheckValue)) {
                    continue;
                }

                // Since the value changed, we update it in the dictionary
                checkDict[varName] = currentCheckValue;
                OnChanged(varName, currentValue, deltaEncodeFunc);
            }
        }

        CheckUpdates<List<string>, int>(
            SaveDataMapping.StringListVariables,
            _listHashes,
            GetListHashCode,
            (hash1, hash2) => hash1 != hash2,
            (currentValue, lastValue) => {
                var currentList = currentValue as List<string>;
                var lastList = lastValue as List<string>;

                // TODO: also allow for negative updates, where something is deleted from the list
                // this also holds for the other two lambdas below
                var deltaList = currentList!.Except(lastList!).ToList();
                
                Logger.Debug($"String list var updated, currentList: {string.Join(", ", currentList)}, lastList: {string.Join(", ", lastList)}, deltaList: {string.Join(", ", deltaList)}");

                return EncodeSaveDataValue(deltaList);
            }
        );

        CheckUpdates<BossSequenceDoor.Completion, BossSequenceDoor.Completion>(
            SaveDataMapping.BossSequenceDoorCompletionVariables,
            _bsdCompHashes,
            bsdComp => bsdComp,
            (b1, b2) =>
                b1.canUnlock != b2.canUnlock ||
                b1.unlocked != b2.unlocked ||
                b1.completed != b2.completed ||
                b1.allBindings != b2.allBindings ||
                b1.noHits != b2.noHits ||
                b1.boundNail != b2.boundNail ||
                b1.boundShell != b2.boundShell ||
                b1.boundCharms != b2.boundCharms ||
                b1.boundSoul != b2.boundSoul
        );

        CheckUpdates<BossStatue.Completion, BossStatue.Completion>(
            SaveDataMapping.BossStatueCompletionVariables,
            _bsCompHashes,
            bsComp => bsComp,
            (b1, b2) =>
                b1.hasBeenSeen != b2.hasBeenSeen ||
                b1.isUnlocked != b2.isUnlocked ||
                b1.completedTier1 != b2.completedTier1 ||
                b1.completedTier2 != b2.completedTier2 ||
                b1.completedTier3 != b2.completedTier3 ||
                b1.seenTier3Unlock != b2.seenTier3Unlock ||
                b1.usingAltVersion != b2.usingAltVersion
        );
        
        CheckUpdates<List<Vector3>, int>(
            SaveDataMapping.VectorListVariables,
            _listHashes,
            GetListHashCode,
            (hash1, hash2) => hash1 != hash2,
            (currentValue, lastValue) => {
                var currentList = currentValue as List<Vector3>;
                var lastList = lastValue as List<Vector3>;

                var deltaList = currentList!.Except(lastList!).ToList();
                
                Logger.Debug($"Vector3 list var updated, currentList: {string.Join(", ", currentList)}, lastList: {string.Join(", ", lastList)}, deltaList: {string.Join(", ", deltaList)}");

                return EncodeSaveDataValue(deltaList);
            }
        );
        
        CheckUpdates<List<int>, int>(
            SaveDataMapping.IntListVariables,
            _listHashes,
            GetListHashCode,
            (hash1, hash2) => hash1 != hash2,
            (currentValue, lastValue) => {
                var currentList = currentValue as List<int>;
                var lastList = lastValue as List<int>;

                var deltaList = currentList!.Except(lastList!).ToList();
                
                Logger.Debug($"Integer list var updated, currentList: {string.Join(", ", currentList)}, lastList: {string.Join(", ", lastList)}, deltaList: {string.Join(", ", deltaList)}");

                return EncodeSaveDataValue(deltaList);
            }
        );
    }

    /// <summary>
    /// Callback method for when a save update is received.
    /// </summary>
    /// <param name="saveUpdate">The save update that was received.</param>
    public void UpdateSaveWithData(SaveUpdate saveUpdate) {
        // The play time comes from every player every 10 seconds, which is not worth a line in the log each time
        if (SaveDataMapping.PlayerDataIndices.TryGetValue(saveUpdate.SaveDataIndex, out var updateName) &&
            updateName == WorldPlayTime.Name) {
            Logger.Debug($"Received save update for index: {saveUpdate.SaveDataIndex}");
        } else {
            Logger.Info($"Received save update for index: {saveUpdate.SaveDataIndex}");
        }

        var index = saveUpdate.SaveDataIndex;
        var value = saveUpdate.Value;

        if (index == SaveUpdate.BenchRest) {
            // Another player rested at a bench. Enemies in the current room come back when we enter it again
            ForgetResetItems();
            SceneData.instance.ResetSemiPersistentItems();
            return;
        }

        // Our own changes since the last time would be overwritten without being sent
        if (_lastCheckFrame != Time.frameCount) {
            CheckChanges();
        }

        UpdateSaveWithData(index, value, true);
    }

    /// <summary>
    /// Send the changes of PlayerData now instead of a few frames later.
    /// </summary>
    public void SendPlayerData() => OnUpdatePlayerData();

    /// <summary>
    /// Store and send that the local player took an object. Some objects only store that a while after the player has what
    /// was in them, and some were not in the room yet when the player entered it.
    /// </summary>
    public void SendTaken(ushort index, PersistentItemKey key) {
        SetTaken(key);

        if (_netClient.IsConnected) {
            _netClient.UpdateManager.SetSaveUpdate(index, [1]);
        }
    }

    /// <summary>
    /// Store that an object was taken, by the local player or by another one.
    /// </summary>
    public void SetTaken(PersistentItemKey key) {
        foreach (var persistentFsmData in _persistentFsmData.Where(data => data.PersistentItemKey.Equals(key))) {
            persistentFsmData.KnownBool = true;
        }

        _receivedBools.Add(key);

        SceneData.instance.SaveMyState(new PersistentBoolData {
            id = key.Id,
            sceneName = key.SceneName,
            activated = true
        });
    }

    /// <summary>
    /// Set the save data from the given CurrentSave by overriding all values.
    /// </summary>
    /// <param name="currentSave">The save data to set.</param>
    public void SetSaveWithData(CurrentSave currentSave) {
        if (IsHostingServer) {
            Logger.Info("Received current save, but player is hosting, not updating");
            return;
        }
        
        Logger.Info("Received current save, updating...");

        // Start from an empty save, so nothing of the player's own progress ends up in the world of the host
        PlayerData.instance.Reset();
        SceneData.instance.Reset();
        ResetLastPlayerData();
        Achievements.Clear();

        foreach (var keyValuePair in currentSave.SaveData) {
            var index = keyValuePair.Key;
            var value = keyValuePair.Value;

            UpdateSaveWithData(index, value, false);
        }

        // What this changes is sent to the server once the player is in the game
        DerivedData.Update();
    }

    /// <summary>
    /// Update the local save with the given data (index and encoded value).
    /// </summary>
    /// <param name="index">The index of the save data.</param>
    /// <param name="encodedValue">A byte array containing the encoded value of the save data.</param>
    /// <param name="isLive">Whether it changed just now. What happened before the local player joined only gives a share of
    /// the Geo if the server stored that.</param>
    /// <exception cref="NotImplementedException">Thrown when the type belonging to the save data cannot be decoded
    /// due to a missing implementation.</exception>
    private void UpdateSaveWithData(ushort index, byte[] encodedValue, bool isLive) {
        var pd = PlayerData.instance;
        var sceneData = SceneData.instance;

        if (SaveDataMapping.PlayerDataIndices.TryGetValue(index, out var name)) {
            if (CheckPlayerSpecificHosting(SaveDataMapping.PlayerDataVarProperties, name)) {
                return;
            }

            // A world saved by an older version can still hold values that are only for the local player, such as
            // 'liftArrival', which made a lift treat a player that walked in as if they arrived in it
            if (SaveDataMapping.PlayerDataVarProperties.TryGetValue(name, out var receivedProps) &&
                !receivedProps.Sync) {
                Logger.Info($"Received save update ({index}, {name}), but it is not synced, ignoring it");
                return;
            }

            if (name == WorldPlayTime.Name) {
                Logger.Debug($"Received save update ({index}, {name})");
            } else {
                Logger.Info($"Received save update ({index}, {name})");
            }

            var decodedObject = DecodeSaveDataValue(name, encodedValue);

            if (name == WorldPlayTime.Name && decodedObject is float playTime) {
                WorldPlayTime.Receive(playTime, isLive);
                _lastPlayerData?.SetFloatInternal(name, pd.playTime);
                return;
            }

            if (decodedObject is bool decodedBool) {
                _lastPlayerData?.SetBoolInternal(name, decodedBool);
                pd.SetBoolInternal(name, decodedBool);
            } else if (decodedObject is float decodedFloat) {
                _lastPlayerData?.SetFloatInternal(name, decodedFloat);
                pd.SetFloatInternal(name, decodedFloat);
            } else if (decodedObject is int decodedInt) {
                _lastPlayerData?.SetIntInternal(name, decodedInt);
                pd.SetIntInternal(name, decodedInt);
            } else if (decodedObject is string decodedString) {
                _lastPlayerData?.SetStringInternal(name, decodedString);
                pd.SetStringInternal(name, decodedString);
            } else if (decodedObject is Vector3 decodedVec3) {
                _lastPlayerData?.SetVector3Internal(name, decodedVec3);
                pd.SetVector3Internal(name, decodedVec3);
            } else if (decodedObject is List<string> decodedStringList) {
                // First set the new string list hash, so we don't trigger an update and subsequently a feedback loop
                _listHashes[name] = GetListHashCode(decodedStringList);
                _lastPlayerData?.SetVariableInternal(name, (List<string>) GetCompoundCopy(decodedStringList));
                pd.SetVariableInternal(name, decodedStringList);
            } else if (decodedObject is BossSequenceDoor.Completion decodedBsdComp) {
                // First set the new bsdComp obj in the dict, so we don't trigger an update and subsequently a
                // feedback loop
                _bsdCompHashes[name] = decodedBsdComp;
                _lastPlayerData?.SetVariableInternal(name, (BossSequenceDoor.Completion) GetCompoundCopy(decodedBsdComp));
                pd.SetVariableInternal(name, decodedBsdComp);
            } else if (decodedObject is BossStatue.Completion decodedBsComp) {
                // First set the new bsComp obj in the dict, so we don't trigger an update and subsequently a
                // feedback loop
                _bsCompHashes[name] = decodedBsComp;
                _lastPlayerData?.SetVariableInternal(name, (BossStatue.Completion) GetCompoundCopy(decodedBsComp));
                pd.SetVariableInternal(name, decodedBsComp);
            } else if (decodedObject is List<Vector3> decodedVec3List) {
                // First set the new string list hash, so we don't trigger an update and subsequently a feedback loop
                _listHashes[name] = GetListHashCode(decodedVec3List);
                _lastPlayerData?.SetVariableInternal(name, (List<Vector3>) GetCompoundCopy(decodedVec3List));
                pd.SetVariableInternal(name, decodedVec3List);
            } else if (decodedObject is MapZone decodedMapZone) {
                _lastPlayerData?.SetVariableInternal(name, decodedMapZone);
                pd.SetVariableInternal(name, decodedMapZone);
            } else if (decodedObject is List<int> decodedIntList) {
                // First set the new string list hash, so we don't trigger an update and subsequently a feedback loop
                _listHashes[name] = GetListHashCode(decodedIntList);
                _lastPlayerData?.SetVariableInternal(name, (List<int>) GetCompoundCopy(decodedIntList));
                pd.SetVariableInternal(name, decodedIntList);
            } else {
                throw new ArgumentException($"Could not decode type: {decodedObject.GetType()}");
            }
            
            _saveChanges.ApplyPlayerDataSaveChange(name);
        }

        if (SaveDataMapping.GeoRockIndices.TryGetValue(index, out var itemData)) {
            var value = encodedValue[0];

            Logger.Info($"Received geo rock save update: {itemData.Id}, {itemData.SceneName}, {value}");

            var isHere = false;

            foreach (var persistentFsmData in _persistentFsmData) {
                var existingItemData = persistentFsmData.PersistentItemKey;

                if (existingItemData.Id == itemData.Id && existingItemData.SceneName == itemData.SceneName) {
                    isHere = true;
                    persistentFsmData.KnownInt = value;
                    GeoShares.OnRockHitByOther(index, persistentFsmData, value);
                }
            }

            if (!isHere && isLive) {
                GeoShares.OnChangeElsewhere(index, encodedValue.Length > 1 ? encodedValue[1] : null);
            }

            _receivedGeoRocks[itemData] = value;

            sceneData.SaveMyState(new GeoRockData {
                id = itemData.Id,
                sceneName = itemData.SceneName,
                hitsLeft = value
            });
        } else if (SaveDataMapping.PersistentBoolIndices.TryGetValue(index, out itemData)) {
            if (CheckPlayerSpecificHosting(SaveDataMapping.PersistentBoolVarProperties, itemData)) {
                return;
            }

            var value = encodedValue[0] == 1;

            Logger.Info($"Received persistent bool save update: {itemData.Id}, {itemData.SceneName}, {value}");

            var isHere = false;
            // Whether something happens in this room that the object did not do by itself yet
            var isChanged = false;

            foreach (var persistentFsmData in _persistentFsmData) {
                var existingItemData = persistentFsmData.PersistentItemKey;

                if (existingItemData.Id != itemData.Id || existingItemData.SceneName != itemData.SceneName) {
                    continue;
                }

                isHere = true;
                persistentFsmData.KnownBool = value;
                persistentFsmData.LastBoolValue = value;

                if (persistentFsmData.GetCurrentBool.Invoke() == value) {
                    continue;
                }

                isChanged = true;

                if (value && GeoShares.IsGeoChest(persistentFsmData)) {
                    GeoShares.OnChangeHere(index, 0);
                }

                var isSetOff = false;
                if (value && persistentFsmData.SetOff != null) {
                    try {
                        isSetOff = persistentFsmData.SetOff.Invoke();
                    } catch (Exception e) {
                        Logger.Error($"Could not set off {existingItemData}:\n{e}");
                    }
                }

                if (!isSetOff) {
                    persistentFsmData.SetCurrentBool.Invoke(value);
                }
            }

            if (!isHere && value && isLive) {
                GeoShares.OnChangeElsewhere(index, itemData.Id.Contains("Chest") ? (byte) 1 : null);
            }

            if (value) {
                _receivedBools.Add(itemData);
            } else {
                _receivedBools.Remove(itemData);
            }

            sceneData.SaveMyState(new PersistentBoolData {
                id = itemData.Id,
                sceneName = itemData.SceneName,
                activated = value,
                semiPersistent = SaveDataMapping.PersistentBoolVarProperties.TryGetValue(itemData, out var props) &&
                                 props.Reset
            });

            if (isChanged) {
                _saveChanges.ApplyPersistentValueSaveChange(itemData);
            }
        } else if (SaveDataMapping.PersistentIntIndices.TryGetValue(index, out itemData)) {
            if (CheckPlayerSpecificHosting(SaveDataMapping.PersistentIntVarProperties, itemData)) {
                return;
            }

            var value = (int) encodedValue[0];
            // Add a special case for the -1 value that some persistent ints might have
            // 255 is never used in the byte space, so we use it for compact networking
            if (value == 255) {
                value = -1;
            }

            Logger.Info($"Received persistent int save update: {itemData.Id}, {itemData.SceneName}, {value}");

            foreach (var persistentFsmData in _persistentFsmData) {
                var existingItemData = persistentFsmData.PersistentItemKey;

                if (existingItemData.Id == itemData.Id && existingItemData.SceneName == itemData.SceneName) {
                    persistentFsmData.SetCurrentInt.Invoke(value);
                    persistentFsmData.LastIntValue = value;
                    persistentFsmData.KnownInt = value;
                }
            }

            sceneData.SaveMyState(new PersistentIntData {
                id = itemData.Id,
                sceneName = itemData.SceneName,
                value = value,
                semiPersistent = SaveDataMapping.PersistentIntVarProperties.TryGetValue(itemData, out var props) &&
                                 props.Reset
            });
            
            _saveChanges.ApplyPersistentValueSaveChange(itemData);
        }

        // Do the checks for whether the player is hosting and the received save data is player specific and should
        // thus be ignored. Returns true if the data should be ignored, false otherwise.
        bool CheckPlayerSpecificHosting<TKey>(Dictionary<TKey, SaveDataMapping.VarProperties> dict, TKey value) {
            if (!IsHostingServer) {
                return false;
            }

            if (!dict.TryGetValue(value, out var varProps)) {
                return true;
            }

            if (varProps.SyncType != SaveDataMapping.SyncType.Player && !IsOwn(varProps)) {
                return false;
            }

            Logger.Info($"Received player specific save update ({index}, {name}), but player is hosting");
            return true;
        }
    }

    /// <summary>
    /// Encode a save data value by first recasting HK/Unity internal types to HKMP types and then using the EncodeUtil.
    /// </summary>
    /// <param name="value">The object to encode, which should be part of save data.</param>
    /// <returns>A byte array containing the encoded data.</returns>
    private static byte[] EncodeSaveDataValue(object value) {
        // First cast HK or Unity internal types to HKMP types, this is to make sure we can use our internal
        // EncodeUtil to encode all types. This util is also used on the server side, where (in the case of the
        // standalone server) we have no reference of HK or Unity internal types
        if (value is Vector3 vector3) {
            value = (Math.Vector3) vector3;
        } else if (value is MapZone mapZone) {
            value = (Serialization.MapZone) mapZone;
        } else if (value is BossStatue.Completion bsCompletion) {
            value = (BossStatueCompletion) bsCompletion;
        } else if (value is BossSequenceDoor.Completion bsdCompletion) {
            value = (BossSequenceDoorCompletion) bsdCompletion;
        } else if (value is List<Vector3> vector3List) {
            value = vector3List.Select(v => (Math.Vector3) v).ToList();
        }

        return EncodeUtil.EncodeSaveDataValue(value);
    }

    /// <summary>
    /// Decode a save data value by first using the EncodeUtil and then recasting HKMP types to HK/Unity internal types. 
    /// </summary>
    /// <param name="name">The name of the save data variable.</param>
    /// <param name="encodedValue">A byte array containing the encoded data.</param>
    /// <returns>The decoded object.</returns>
    private static object DecodeSaveDataValue(string name, byte[] encodedValue) {
        var decodedValue = EncodeUtil.DecodeSaveDataValue(name, encodedValue);
        
        // Now we cast HKMP types to HK or Unity internal types, this is to make sure we can use our internal
        // EncodeUtil to decode all types. This util is also used on the server side, where (in the case of the
        // standalone server) we have no reference of HK or Unity internal types
        if (decodedValue is Math.Vector3 vector3) {
            decodedValue = (Vector3) vector3;
        } else if (decodedValue is Serialization.MapZone mapZone) {
            decodedValue = (MapZone) mapZone;
        } else if (decodedValue is BossStatueCompletion bsCompletion) {
            decodedValue = (BossStatue.Completion) bsCompletion;
        } else if (decodedValue is BossSequenceDoorCompletion bsdCompletion) {
            decodedValue = (BossSequenceDoor.Completion) bsdCompletion;
        } else if (decodedValue is List<Math.Vector3> vector3List) {
            decodedValue = vector3List.Select(v => (Vector3) v).ToList();
        }

        return decodedValue;
    }

    /// <summary>
    /// Get the current save data as a dictionary with mapped indices and encoded values. This returns the global save
    /// data if the <paramref name="server"/> boolean is set. Otherwise, it returns the player save data.
    /// </summary>
    /// <returns>A dictionary with mapped indices and byte-encoded values.</returns>
    public static Dictionary<ushort, byte[]> GetCurrentSaveData(bool server) {
        var pd = PlayerData.instance;
        var sd = SceneData.instance;

        var saveData = new Dictionary<ushort, byte[]>();

        void AddToSaveData<TCollection, TLookup>(
            IEnumerable<TCollection> enumerable,
            Func<TCollection, TLookup> keyFunc,
            object syncMapping,
            BiLookup<TLookup, ushort> indexMapping,
            Func<TCollection, object> valueFunc
        ) {
            foreach (var collectionValue in enumerable) {
                var key = keyFunc.Invoke(collectionValue);

                if (syncMapping is Dictionary<TLookup, bool> boolMapping) {
                    if (!boolMapping.TryGetValue(key, out var shouldSync) || !shouldSync) {
                        continue;
                    }

                    // Since all geo rocks are server data, we need to check whether we are actually trying to get
                    // server data or not and continue appropriately
                    if (!server) {
                        continue;
                    }
                } else if (syncMapping is Dictionary<TLookup, SaveDataMapping.VarProperties> syncPropMapping) {
                    if (!syncPropMapping.TryGetValue(key, out var varProps)) {
                        continue;
                    }

                    // Skip values that are not supposed to be synced, or ones that have the property that it is
                    // server data. Since we will not require the hosting player's save data on the server.
                    if (!varProps.Sync) {
                        continue;
                    }

                    // Check whether the sync type corresponds with the server parameter. If it is server data, but
                    // we are trying to get player data, we continue
                    if ((varProps.SyncType == SaveDataMapping.SyncType.Server) != server) {
                        continue;
                    }
                }

                if (!indexMapping.TryGetValue(key, out var index)) {
                    continue;
                }

                // A save can have an entry twice, of which the game only uses the first
                if (saveData.ContainsKey(index)) {
                    Logger.Warn($"Save has more than one entry for {key} ({index}), using the first");
                    continue;
                }

                try {
                    saveData.Add(index, EncodeSaveDataValue(valueFunc.Invoke(collectionValue)));
                } catch (Exception e) {
                    // One damaged entry is no reason to not let anybody host or join
                    Logger.Error($"Could not read entry {key} ({index}) of the save, leaving it out:\n{e}");
                }
            }
        }

        AddToSaveData(
            typeof(PlayerData).GetFields(),
            fieldInfo => fieldInfo.Name,
            SaveDataMapping.PlayerDataVarProperties,
            SaveDataMapping.PlayerDataIndices,
            fieldInfo => fieldInfo.GetValue(pd)
        );

        AddToSaveData(
            sd.geoRocks,
            geoRock => new PersistentItemKey {
                Id = geoRock.id,
                SceneName = geoRock.sceneName
            },
            SaveDataMapping.GeoRockBools,
            SaveDataMapping.GeoRockIndices,
            geoRock => geoRock.hitsLeft
        );

        AddToSaveData(
            sd.persistentBoolItems,
            boolData => new PersistentItemKey {
                Id = boolData.id,
                SceneName = boolData.sceneName
            },
            SaveDataMapping.PersistentBoolVarProperties,
            SaveDataMapping.PersistentBoolIndices,
            boolData => boolData.activated
        );

        AddToSaveData(
            sd.persistentIntItems,
            intData => new PersistentItemKey {
                Id = intData.id,
                SceneName = intData.sceneName
            },
            SaveDataMapping.PersistentIntVarProperties,
            SaveDataMapping.PersistentIntIndices,
            intData => intData.value
        );
        
        return saveData;
    }

    /// <summary>
    /// Get the hash code of the combined values in a list.
    /// </summary>
    /// <param name="list">The list to calculate the hash code for.</param>
    /// <returns>0 if the list is empty, otherwise a hash code matching the specific order of values in the list.
    /// </returns>
    private static int GetListHashCode<T>(List<T> list) {
        var total = 0;
        foreach (var item in list) {
            total ^= item.GetHashCode();
        }

        return total;
    }

    /// <summary>
    /// Get a copy of the given object for compound objects in the PlayerData, such as string lists, integer lists,
    /// completion for boss sequences or boss doors, etc.
    /// </summary>
    /// <param name="value">The object value to get a copy from.</param>
    /// <returns>The copy of the given value.</returns>
    /// <exception cref="ArgumentException">Thrown when a copy cannot be made, due to the given value being null or
    /// of a non-compound or non-PlayerData type.</exception>
    private static object GetCompoundCopy(object value) {
        if (value == null) {
            throw new ArgumentException("Cannot get copy of null");
        }
        
        if (value is List<string> stringListValue) {
            return new List<string>(stringListValue);
        }

        if (value is List<int> intListValue) {
            return new List<int>(intListValue);
        }
        
        if (value is List<Vector3> vecListValue) {
            return new List<Vector3>(vecListValue);
        }

        if (value is BossSequenceDoor.Completion bsdComp) {
            return new BossSequenceDoor.Completion {
                canUnlock = bsdComp.canUnlock,
                unlocked = bsdComp.unlocked,
                completed = bsdComp.completed,
                allBindings = bsdComp.allBindings,
                noHits = bsdComp.noHits,
                boundNail = bsdComp.boundNail,
                boundShell = bsdComp.boundShell,
                boundCharms = bsdComp.boundCharms,
                boundSoul = bsdComp.boundSoul,
                viewedBossSceneCompletions = bsdComp.viewedBossSceneCompletions == null 
                    ? [] 
                    : [..bsdComp.viewedBossSceneCompletions]
            };
        }

        if (value is BossStatue.Completion bsComp) {
            return new BossStatue.Completion {
                hasBeenSeen = bsComp.hasBeenSeen,
                isUnlocked = bsComp.isUnlocked,
                completedTier1 = bsComp.completedTier1,
                completedTier2 = bsComp.completedTier2,
                completedTier3 = bsComp.completedTier3,
                seenTier3Unlock = bsComp.seenTier3Unlock,
                usingAltVersion = bsComp.usingAltVersion
            };
        }

        throw new ArgumentException($"Cannot get copy of value with type: {value.GetType()}");
    }
}
