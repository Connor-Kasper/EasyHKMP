// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Animation.Effects;
using Hkmp.Game.Client.Entity.Action;
using Hkmp.Game.Client.Entity.Component;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using FindGameObject = On.HutongGames.PlayMaker.Actions.FindGameObject;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Manager class that handles entity creation, updating, networking and destruction.
/// </summary>
internal class EntityManager {
    /// <summary>
    /// The net client for networking.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// Dictionary mapping entity IDs to their respective entity instances.
    /// </summary>
    private readonly Dictionary<ushort, Entity> _entities;

    /// <summary>
    /// Whether the scene host is determined for this scene locally.
    /// </summary>
    public bool IsSceneHostDetermined { get; private set; }

    /// <summary>
    /// Whether the client user is the scene host. This is false until it is determined for this scene.
    /// </summary>
    public bool IsSceneHost { get; private set; }

    /// <summary>
    /// The tag of the scene that we are in. Updates for entities of another scene arrived too late and are not for us.
    /// </summary>
    private ushort _scene;

    /// <summary>
    /// Whether we were told to take over as scene host before we knew that another player was the scene host.
    /// </summary>
    private bool _isTakingOver;

    /// <summary>
    /// Actions that tell the server about entities that spawned before the scene host was determined.
    /// </summary>
    private readonly List<System.Action> _earlySpawns = new();

    /// <summary>
    /// Queue of entity updates that have not been applied yet because of a missing entity.
    /// Usually this occurs because the entities are loaded later than the updates are received when the local player
    /// enters a new scene.
    /// </summary>
    private readonly Queue<BaseEntityUpdate> _receivedUpdates;

    /// <summary>
    /// The maximum number of position, scale and animation updates to keep for entities that do not exist (yet).
    /// </summary>
    private const int MaxReceivedUpdates = 1000;

    /// <summary>
    /// Chooses which players the enemies go after.
    /// </summary>
    private readonly EnemyTargeting _enemyTargeting;

    /// <summary>
    /// Lets other players start fights.
    /// </summary>
    private readonly BattleTriggers _battleTriggers = new();

    /// <summary>
    /// Makes bosses last longer for more players.
    /// </summary>
    public BossHealth BossHealth { get; }

    /// <summary>
    /// Function to get the objects of the other players in the room.
    /// </summary>
    private readonly Func<IEnumerable<GameObject>> _getOtherPlayers;

    public EntityManager(NetClient netClient, Func<IEnumerable<GameObject>> getOtherPlayers) {
        _netClient = netClient;
        _getOtherPlayers = getOtherPlayers;
        _enemyTargeting = new EnemyTargeting(getOtherPlayers);
        BossHealth = new BossHealth(GetSimulatedType, () => 1 + getOtherPlayers.Invoke().Count());
        DreamPlatformComponent.GetOtherPlayers = getOtherPlayers;
        _entities = new Dictionary<ushort, Entity>();
        _receivedUpdates = new Queue<BaseEntityUpdate>();
    }

    /// <summary>
    /// Initialize the entity manager by initializing the processor and action hooks.
    /// </summary>
    public void Initialize() {
        EntityProcessor.Initialize(_entities, _netClient);
        OwnBosses.IsRegistered = IsRegistered;
    }

    /// <summary>
    /// Whether an object or one of its parents is an entity.
    /// </summary>
    private bool IsRegistered(GameObject gameObject) {
        for (var transform = gameObject.transform; transform; transform = transform.parent) {
            var current = transform.gameObject;
            if (_entities.Values.Any(entity => entity.Object.Host == current || entity.Object.Client == current)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Get the ID of the enemy of which the given object is our copy, while another player simulates it.
    /// </summary>
    public bool TryGetIdOfCopy(GameObject gameObject, out ushort id) {
        id = 0;
        if (IsSceneHost || !IsSceneHostDetermined) {
            return false;
        }

        foreach (var pair in _entities) {
            if (pair.Value.Object.Client == gameObject) {
                id = pair.Key;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Get the ID of the enemy of which the given object is our simulated object or our copy.
    /// </summary>
    public bool TryGetId(GameObject gameObject, out ushort id) {
        id = 0;
        if (!IsSceneHostDetermined || !gameObject) {
            return false;
        }

        foreach (var pair in _entities) {
            if (pair.Value.Object.Host == gameObject || pair.Value.Object.Client == gameObject) {
                id = pair.Key;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Get the object of the enemy with the given ID that is active here, the simulated one or our copy, or null.
    /// </summary>
    public GameObject GetActive(ushort id) {
        if (!IsSceneHostDetermined || !_entities.TryGetValue(id, out var entity)) {
            return null;
        }

        var gameObject = IsSceneHost ? entity.Object.Host : entity.Object.Client;
        return gameObject && gameObject.activeInHierarchy ? gameObject : null;
    }

    /// <summary>
    /// Find the first entity of the given type in this room, or null if there is none.
    /// </summary>
    public Entity Find(EntityType type) => _entities.Values.FirstOrDefault(entity => entity.Type == type);

    /// <summary>
    /// Get the object of the enemy with the given ID, or null if we do not simulate it.
    /// </summary>
    public GameObject GetSimulated(ushort id) =>
        IsSceneHost && IsSceneHostDetermined && _entities.TryGetValue(id, out var entity) ? entity.Object.Host : null;

    /// <summary>
    /// Get the type of the enemy that has the given object, or null if we do not simulate it.
    /// </summary>
    private EntityType? GetSimulatedType(GameObject gameObject) {
        if (!IsSceneHost || !IsSceneHostDetermined) {
            return null;
        }

        foreach (var entity in _entities.Values) {
            if (entity.Object.Host == gameObject) {
                return entity.Type;
            }
        }

        // Grimm takes the damage of the bat among his bats when he comes back, and the bat has no entity of its own
        return gameObject.name == "Real Bat"
            ? (Find(EntityType.Grimm) ?? Find(EntityType.NightmareKingGrimm))?.Type
            : null;
    }

    /// <summary>
    /// Register the hooks for entity-related operations.
    /// </summary>
    public void RegisterHooks() {
        ResetSceneHost(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);

        FsmActionHooks.RegisterHooks();
        MusicComponent.RegisterHooks();
        Entity.RegisterHooks();
        
        EntityFsmActions.EntitySpawnEvent += OnGameObjectSpawned;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        OwnBosses.RegisterHooks();
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;
        
        FindGameObject.Find += OnFindGameObject;

        _enemyTargeting.RegisterHooks();
        BossHealth.RegisterHooks();
        DiveLanding.Landed += OnDiveLanded;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Deregister the hooks for entity-related operations.
    /// </summary>
    public void DeregisterHooks() {
        FsmActionHooks.DeregisterHooks();
        MusicComponent.DeregisterHooks();
        
        EntityFsmActions.EntitySpawnEvent -= OnGameObjectSpawned;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        OwnBosses.DeregisterHooks();
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnSceneChanged;
        
        FindGameObject.Find -= OnFindGameObject;

        _enemyTargeting.DeregisterHooks();
        BossHealth.DeregisterHooks();
        DiveLanding.Landed -= OnDiveLanded;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;

        ClearEntities();
        Entity.DeregisterHooks();
        MissedEvents.Clear();
    }

    /// <summary>
    /// Callback method for when another player in the room lands after a dive. The game tells every enemy when the local
    /// player does, which throws a Dung Defender that digs under the ground out of it. The enemies that we simulate have
    /// to hear about the dives of the others too.
    /// </summary>
    private void OnDiveLanded() {
        if (!IsSceneHost || !IsSceneHostDetermined || OwnBosses.IsInRoom) {
            return;
        }

        // An enemy can spawn others when it hears about it
        foreach (var entity in _entities.Values.ToList()) {
            var host = entity.Object.Host;
            if (!host || !host.activeInHierarchy) {
                continue;
            }

            foreach (var fsm in host.GetComponents<PlayMakerFSM>()) {
                fsm.SendEvent(DiveLanding.EventName);
            }
        }
    }

    /// <summary>
    /// Callback method for every frame, to let enemies notice other players.
    /// </summary>
    private void OnUpdate() {
        if (IsSceneHost && IsSceneHostDetermined) {
            _enemyTargeting.Update(_entities.Values);
            _battleTriggers.Update(_getOtherPlayers.Invoke(), _entities.Values);
        }
    }

    /// <summary>
    /// Initializes the entity manager if we are the scene host.
    /// </summary>
    public void InitializeSceneHost() {
        Logger.Info("We are scene host, releasing control of all registered entities");

        IsSceneHost = true;

        ForEachEntity(entity => entity.InitializeHost());
        
        IsSceneHostDetermined = true;

        foreach (var earlySpawn in _earlySpawns) {
            earlySpawn.Invoke();
        }

        _earlySpawns.Clear();
        _isTakingOver = false;
        
        CheckReceivedUpdates();
    }

    /// <summary>
    /// Initializes the entity manager if we are a scene client.
    /// </summary>
    public void InitializeSceneClient() {
        Logger.Info("We are scene client, taking control of all registered entities");

        IsSceneHost = false;
        _earlySpawns.Clear();

        ForEachEntity(entity => entity.InitializeClient());
        
        IsSceneHostDetermined = true;
        
        CheckReceivedUpdates();
    }

    /// <summary>
    /// Updates the entity manager if we become the scene host.
    /// </summary>
    public void BecomeSceneHost() {
        // The state of the entities in this scene did not arrive yet
        if (!IsSceneHostDetermined) {
            Logger.Info("Becoming scene host after the scene is initialized");
            _isTakingOver = true;
            return;
        }

        if (IsSceneHost) {
            Logger.Info("We are scene host already");
            return;
        }

        Logger.Info("Becoming scene host");

        IsSceneHost = true;

        ForEachEntity(entity => entity.MakeHost());
        ForEachEntity(entity => entity.LeaveParent());
        ForEachEntity(entity => entity.RestoreFsms());
        ForEachEntity(entity => entity.ContinueAsHost());
        ForEachEntity(entity => entity.TakeOverParentFsms());
        ForEachEntity(entity => entity.WakeAsHost());
    }

    /// <summary>
    /// Called when everything that the server knew about the scene that we entered is applied.
    /// </summary>
    public void OnSceneInitialized() {
        if (_isTakingOver) {
            _isTakingOver = false;
            BecomeSceneHost();
        }
    }

    /// <summary>
    /// Whether something that was received is about the scene that we are in.
    /// </summary>
    /// <param name="scene">The tag of the scene that it is about.</param>
    /// <param name="description">What was received, for the log.</param>
    public static bool IsForCurrentScene(ushort scene, string description) {
        var currentScene = SceneUtil.GetCurrentSceneName();
        if (scene == SceneTag.Get(currentScene)) {
            return true;
        }

        Logger.Info($"Ignoring {description}, because it is not for this scene ({currentScene})");
        return false;
    }

    /// <summary>
    /// Forget who the scene host is, because we are in another scene.
    /// </summary>
    /// <param name="sceneName">The name of the scene that we are in now.</param>
    private void ResetSceneHost(string sceneName) {
        _scene = SceneTag.Get(sceneName);
        _isTakingOver = false;
        _earlySpawns.Clear();

        IsSceneHostDetermined = false;
        IsSceneHost = false;
    }

    /// <summary>
    /// Execute an action for each entity. If it fails for one, the others still need to work.
    /// </summary>
    private void ForEachEntity(Action<Entity> action) {
        foreach (var entity in _entities.Values.ToList()) {
            try {
                action.Invoke(entity);
            } catch (Exception e) {
                Logger.Error($"Could not change who simulates entity ({entity.Id}, {entity.Type}):\n{e}");
            }
        }
    }

    /// <summary>
    /// Spawn an entity with the given ID and type, that was spawned from the given entity type.
    /// </summary>
    /// <param name="entitySpawn">The ID, scene and types of the entity.</param>
    public void SpawnEntity(EntitySpawn entitySpawn) {
        var id = entitySpawn.Id;
        var spawningType = entitySpawn.SpawningType;
        var spawnedType = entitySpawn.SpawnedType;

        if (!IsForCurrentScene(entitySpawn.Scene, $"spawn of entity ({id}, {spawnedType})")) {
            return;
        }

        Logger.Info($"Trying to spawn entity with ID {id} with types: {spawningType}, {spawnedType}");

        // If an entity with the new ID already exists, we return
        if (_entities.ContainsKey(id)) {
            Logger.Info($"  Entity with ID {id} already exists, assuming it has been spawned by action");
            return;
        }

        // Find an entity that has the same type as the spawning type. Doesn't matter if it is the correct instance,
        // because the FSMs and components will be identical
        var spawningEntity = _entities.Values.FirstOrDefault(
            e => e.Type == spawningType
        );

        if (spawningEntity == null) {
            Logger.Warn("Could not find entity with same type for spawning");
            return;
        }

        var spawnedObject = EntitySpawner.SpawnEntityGameObject(
            spawningType,
            spawnedType,
            spawningEntity.Object.Client,
            spawningEntity.GetClientFsms()
        );
        if (spawnedObject == null) {
            return;
        }

        var processor = new EntityProcessor {
            GameObject = spawnedObject,
            Scene = _scene,
            IsSceneHost = IsSceneHost,
            IsSceneHostDetermined = IsSceneHostDetermined,
            LateLoad = true,
            SpawnedId = id
        }.Process();

        if (!processor.Success) {
            Logger.Warn($"Could not process game object of spawned entity: {spawnedObject.name}");
            return;
        }

        if (spawningType == EntityType.VengeflyKing && spawnedType == EntityType.VengeflySummon &&
            BossSceneController.IsBossScene) {
            EntitySpawner.StoreVengeflySummon(spawningEntity.GetHostFsms()[0], processor.Entities[0].Object.Host);
        }

        // Updates for this entity may have arrived before it existed
        CheckReceivedUpdates();
    }
    
    /// <summary>
    /// Method for handling received entity updates.
    /// </summary>
    /// <param name="entityUpdate">The entity update to handle.</param>
    /// <param name="alreadyInSceneUpdate">Whether this is the update from the already in scene packet.</param>
    public bool HandleEntityUpdate(EntityUpdate entityUpdate, bool alreadyInSceneUpdate = false) {
        if (IsSceneHost || entityUpdate.Scene != _scene) {
            return true;
        }

        if (!_entities.TryGetValue(entityUpdate.Id, out var entity) || !IsSceneHostDetermined) {
            if (IsSceneHostDetermined) {
                Logger.Debug($"Could not find entity ({entityUpdate.Id}) to apply update for; storing update for now");
            } else {
                Logger.Debug("Scene host is not determined yet to apply update; storing update for now");
            }

            if (_receivedUpdates.Count < MaxReceivedUpdates) {
                _receivedUpdates.Enqueue(entityUpdate);
            }

            return false;
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Position)) {
            entity.UpdatePosition(entityUpdate.Position);
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Scale)) {
            entity.UpdateScale(entityUpdate.Scale);
        }
            
        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Animation)) {
            entity.UpdateAnimation(
                entityUpdate.AnimationId, 
                entityUpdate.AnimationWrapMode,
                entityUpdate.AnimationFrame,
                alreadyInSceneUpdate
            );
        }

        return true;
    }

    /// <summary>
    /// Method for handling received reliable entity updates.
    /// </summary>
    /// <param name="entityUpdate">The reliable entity update to handle.</param>
    /// <param name="alreadyInSceneUpdate">Whether this is the update from the already in scene packet.</param>
    public bool HandleReliableEntityUpdate(ReliableEntityUpdate entityUpdate, bool alreadyInSceneUpdate = false) {
        // The same ID is another entity in another scene
        if (!IsForCurrentScene(entityUpdate.Scene, $"update of entity ({entityUpdate.Id})")) {
            return true;
        }

        if (!_entities.TryGetValue(entityUpdate.Id, out var entity) || !IsSceneHostDetermined) {
            if (IsSceneHostDetermined) {
                Logger.Debug($"Could not find entity ({entityUpdate.Id}) to apply update for; storing update for now");
            } else {
                Logger.Debug("Scene host is not determined yet to apply update; storing update for now");
            }
            
            _receivedUpdates.Enqueue(entityUpdate);

            return false;
        }

        // Check if we are not the scene host for processing this data, active state and host FSM data should only
        // be applied if we not the scene host, while data type below should always be applied
        if (!IsSceneHost) {
            if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Active)) {
                entity.UpdateIsActive(entityUpdate.IsActive);
            }
            
            if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.HostFsm)) {
                entity.UpdateHostFsmData(entityUpdate.HostFsmData);
            }
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Data)) {
            entity.UpdateData(entityUpdate.GenericData, alreadyInSceneUpdate);
        }

        return true;
    }

    /// <summary>
    /// Callback method for when a game object is spawned from an existing entity.
    /// </summary>
    /// <param name="details">The entity spawn details containing how the entity was spawned.</param>
    /// <returns>Whether an entity was registered from this spawn.</returns>
    private bool OnGameObjectSpawned(EntitySpawnDetails details) {
        if (_entities.Values.Any(existingEntity => existingEntity.Object.Host == details.GameObject)) {
            Logger.Debug("Spawned object was already a registered entity");
            return true;
        }

        // What a boss or arena that only exists in our game calls is also only for us
        if (OwnBosses.IsOn && (OwnBosses.IsOwnBoss(details.Action?.Fsm?.GameObject) ||
                               details.GameObject && OwnBosses.IsOwnKind(details.GameObject))) {
            return false;
        }

        var processor = new EntityProcessor {
            GameObject = details.GameObject,
            Scene = _scene,
            IsSceneHost = IsSceneHost,
            IsSceneHostDetermined = IsSceneHostDetermined,
            LateLoad = true
        }.Process();

        if (!processor.Success) {
            return false;
        }

        if (IsSceneHostDetermined && !IsSceneHost) {
            Logger.Warn("Game object was spawned while not scene host, this shouldn't happen");
            return false;
        }
        
        string spawningObjectName;
        EntityType spawningType;
        var topLevelEntity = processor.Entities[0];

        if (details.Type == EntitySpawnType.FsmAction) {
            spawningObjectName = details.Action.Fsm.GameObject.name;
            if (EntityRegistry.TryGetEntry(details.Action.Fsm.GameObject, out var entry)) {
                spawningType = entry.Type;
            } else {
                Logger.Warn("Could not find registry entry for spawning type of object");
                return false;
            }
        } else if (details.Type == EntitySpawnType.EnemySpawnerComponent) {
            spawningObjectName = "Vengefly Summon";
            spawningType = EntityType.VengeflySummon;
        } else if (details.Type == EntitySpawnType.SpawnJarComponent) {
            spawningObjectName = "Spawn Jar";
            spawningType = EntityType.CollectorJar;
        } else {
            Logger.Error($"Invalid EntitySpawnDetails type: {details.Type}");
            return false;
        }

        var spawnedObjectName = details.GameObject.name;

        if (IsSceneHostDetermined) {
            NotifyServer();
        } else {
            _earlySpawns.Add(NotifyServer);
        }

        return true;

        void NotifyServer() {
            Logger.Info(
                $"Notifying server of entity ({spawningObjectName}, {spawningType}) spawning entity ({spawnedObjectName}, {topLevelEntity.Type}) with ID {topLevelEntity.Id}");
            _netClient.UpdateManager.SetEntitySpawn(
                topLevelEntity.Id,
                topLevelEntity.Scene,
                spawningType,
                topLevelEntity.Type
            );
        }
    }

    /// <summary>
    /// Check to see if there are received un-applied entity updates.
    /// </summary>
    private void CheckReceivedUpdates() {
        if (!IsSceneHostDetermined) {
            return;
        }

        // Go through the queue once. Updates for entities that still do not exist are put back in the same order
        for (var count = _receivedUpdates.Count; count > 0; count--) {
            var update = _receivedUpdates.Dequeue();

            if (update is EntityUpdate entityUpdate) {
                HandleEntityUpdate(entityUpdate);
            } else if (update is ReliableEntityUpdate reliableEntityUpdate) {
                HandleReliableEntityUpdate(reliableEntityUpdate);
            }
        }
    }

    /// <summary>
    /// Callback method for when the scene changes. Will clear existing entities and start checking for
    /// new entities.
    /// </summary>
    /// <param name="oldScene">The old scene.</param>
    /// <param name="newScene">The new scene.</param>
    private void OnSceneChanged(Scene oldScene, Scene newScene) {
        Logger.Info("Scene changed, clearing registered entities");
            
        ClearEntities();
        ResetSceneHost(newScene.name);

        if (!_netClient.IsConnected) {
            return;
        }

        FindEntitiesInScene(newScene, false);
        
        // Since we have tried finding entities in the scene, we also check whether there are un-applied updates for
        // those entities
        CheckReceivedUpdates();
    }

    /// <summary>
    /// Clears all the registered entities, and resets static components.
    /// </summary>
    private void ClearEntities() {
        foreach (var entity in _entities.Values) {
            entity.Destroy();
        }

        // Clear the list of entities and the queue of received updates that have not been applied yet
        _entities.Clear();
        _receivedUpdates.Clear();
        _enemyTargeting.Clear();
        _battleTriggers.Clear();
        BossHealth.Clear();
        OwnBosses.IsInRoom = false;
        OwnBosses.ClearAreas();
        
        MusicComponent.ClearInstance();
    }

    /// <summary>
    /// Callback method for when a scene is loaded.
    /// </summary>
    /// <param name="scene">The scene that is loaded.</param>
    /// <param name="mode">The load scene mode.</param>
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        // Boss fights can be in a separate scene that is loaded later
        _battleTriggers.Clear();
        OwnBosses.ClearAreas();

        var currentSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        // If this scene is a boss or boss-defeated scene it starts with the same name, so we skip all other
        // loaded scenes
        if (!scene.name.StartsWith(currentSceneName) || scene.name.Equals(currentSceneName)) {
            return;
        }

        Logger.Info($"Additional scene loaded ({scene.name}), looking for entities");

        FindEntitiesInScene(scene, true);

        // Since we have tried finding entities in the scene, we also check whether there are un-applied updates for
        // those entities
        CheckReceivedUpdates();
    }

    /// <summary>
    /// Find entities to register in the given scene.
    /// </summary>
    /// <param name="scene">The scene to find entities in.</param>
    /// <param name="lateLoad">Whether this scene was loaded late.</param>
    private void FindEntitiesInScene(Scene scene, bool lateLoad) {
        // Results for objects that were already checked, because most objects have the same parents
        var ownObjects = new Dictionary<Transform, bool>();

        // Find all EnemyDeathEffects components
        var objectsToCheck = Object.FindObjectsOfType<EnemyDeathEffects>()
            // Filter out EnemyDeathEffects components not in the current scene
            .Where(e => e.gameObject.scene == scene && !IsOwn(e.gameObject))
            // Project each death effect to their GameObject and the corpse of the pre-instantiated EnemyDeathEffects
            // component
            .SelectMany(enemyDeathEffects => {
                try {
                    enemyDeathEffects.PreInstantiate();
                } catch (Exception) {
                    // If we get an exception it might not be possible to pre-instantiate the enemy death effects
                    // This can happen when the object uses a PersonalObjectPool, which can't be pre-instantiated
                    // this early, so we return only the original gameobject
                    return new[] { enemyDeathEffects.gameObject };
                }

                var corpse = ReflectionHelper.GetField<EnemyDeathEffects, GameObject>(
                    enemyDeathEffects, 
                    "corpse"
                );

                return new[] { enemyDeathEffects.gameObject, corpse };
            })
            // Concatenate all GameObjects for PlayMakerFSM components in the current scene, and check whether it is the
            // FSM for a Colosseum Cage, in which case we pre-instantiate the enemy inside and concatenate it as well
            .Concat(Object.FindObjectsOfType<PlayMakerFSM>(true)
                .Where(fsm => fsm.gameObject.scene == scene && !IsOwn(fsm.gameObject))
                .SelectMany(fsm => {
                    if (!fsm.name.StartsWith("Colosseum Cage Small") &&
                        !fsm.name.StartsWith("Colosseum Cage Large") &&
                        !fsm.name.StartsWith("Colosseum Cage Zote")) {
                        return new[] { fsm.gameObject };
                    }
                
                    if (!fsm.Fsm.Name.Equals("Spawn") &&
                        !fsm.Fsm.Name.Equals("Control")
                    ) {
                        return new[] { fsm.gameObject };
                    }
                    
                    var createAction = fsm.GetFirstAction<CreateObject>("Init");
                    EntityFsmActions.ApplyNetworkDataFromAction(null, createAction);

                    createAction.Enabled = false;

                    var createdObject = createAction.storeObject.Value;
                    if (createdObject == null) {
                        return new[] { fsm.gameObject };
                    }

                    var fsmTransform = fsm.gameObject.transform;
                    
                    createdObject.transform.position = fsmTransform.position;
                    createdObject.transform.rotation = Quaternion.Euler(fsmTransform.eulerAngles);
                    createdObject.SetActive(false);

                    return new[] { fsm.gameObject, createdObject };
                })
            )
            // Project each GameObject into its children including itself
            .SelectMany(obj => obj == null ? Array.Empty<GameObject>() : obj.GetChildren().Prepend(obj))
            // Concatenate all GameObjects for Climber components (Tiktiks)
            .Concat(Object.FindObjectsOfType<Climber>(true).Select(climber => climber.gameObject))
            // Concatenate all GameObjects for Walker components (Amblooms)
            .Concat(Object.FindObjectsOfType<Walker>(true).Select(walker => walker.gameObject))
            // Concatenate all GameObjects for BigCentipede components (Garpedes)
            .Concat(Object.FindObjectsOfType<BigCentipede>(true).Select(centipede => centipede.gameObject))
            // Concatenate all GameObjects for CameraLockArea components
            .Concat(Object.FindObjectsOfType<CameraLockArea>(true).Select(cameraLockArea => cameraLockArea.gameObject))
            // Concatenate all GameObjects for FlipPlatform components
            .Concat(Object.FindObjectsOfType<FlipPlatform>(true).Select(flipPlatform => flipPlatform.gameObject))
            // Concatenate all GameObjects for DreamPlatform components
            .Concat(Object.FindObjectsOfType<DreamPlatform>(true).Select(dreamPlatform => dreamPlatform.gameObject))
            // Filter out GameObjects not in the current scene
            .Where(obj => obj.scene == scene && !IsOwn(obj))
            .Distinct();

        foreach (var obj in objectsToCheck) {
            new EntityProcessor {
                GameObject = obj,
                Scene = _scene,
                IsSceneHost = IsSceneHost,
                IsSceneHostDetermined = IsSceneHostDetermined,
                LateLoad = lateLoad
            }.Process();
        }

        return;

        // Bosses that every player has for themselves stay as the game made them
        bool IsOwn(GameObject obj) {
            if (!OwnBosses.IsOwnKind(obj, ownObjects)) {
                return false;
            }

            OwnBosses.IsInRoom |= !obj.GetComponent<CameraLockArea>();
            return true;
        }
    }

    /// <summary>
    /// Callback method for when the find method of FindGameObject is called. This is to look for objects that are
    /// normally not found by the action due to our entity system making certain objects inactive. If we notice that
    /// the find failed, but the name to look for was one of our host objects in the entity system, we set that object
    /// instead.
    /// </summary>
    private void OnFindGameObject(FindGameObject.orig_Find orig, HutongGames.PlayMaker.Actions.FindGameObject self) {
        orig(self);

        // If the object was found after the method executed, we skip
        if (self.store.Value != null) {
            return;
        }
        
        // Check for specific instances where we don't want to manually find the entity, because it messes
        // with the logic of the FSM
        if (self.State.Name.Equals("Can Roller?") && self.Fsm.Name.Equals("Blocker Control")) {
            return;
        }
        
        Logger.Debug($"OnFindGameObject, find failed: looking for '{self.objectName.Value}'");
        
        // If the object to find is tagged we skip, since this doesn't happen in our case
        if (self.withTag.Value != "Untagged") {
            return;
        }

        // Check if the name we are looking for is one of our registered entity's host objects
        foreach (var entity in _entities.Values) {
            var obj = entity.Object.Host;
            if (obj != null && obj.name == self.objectName.Value) {
                // The host object of the entity matches the name the action was looking for, so we set the variable
                self.store.Value = obj;
                
                Logger.Debug($"  Name matches host object of entity: ({entity.Id}, {entity.Type})");
                return;
            }
        }
        
        Logger.Debug("  Name did not match any entity");
    }
}
