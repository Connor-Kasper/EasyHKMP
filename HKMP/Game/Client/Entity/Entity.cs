// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Hkmp.Collection;
using Hkmp.Fsm;
using Hkmp.Game.Client.Entity.Action;
using Hkmp.Game.Client.Entity.Component;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using HutongGames.PlayMaker;
using Modding;
using On.HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Vector2 = Hkmp.Math.Vector2;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// A networked entity that is either sending behaviour updates to the server or is entirely controlled by
/// updates from the server.
/// </summary>
internal class Entity {
    /// <summary>
    /// The net client for networking.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// Whether the entity has a parent entity.
    /// </summary>
    private readonly bool _hasParent;

    /// <summary>
    /// The ID of the entity.
    /// </summary>
    public ushort Id { get; }

    /// <summary>
    /// The tag of the scene that the entity belongs to, which is sent with every update.
    /// </summary>
    public ushort Scene { get; }

    /// <summary>
    /// The type of the entity.
    /// </summary>
    public EntityType Type { get; }

    /// <summary>
    /// Host-client pair for the game objects.
    /// </summary>
    public HostClientPair<GameObject> Object { get; }

    /// <summary>
    /// Host-client pair for the sprite animators.
    /// </summary>
    private readonly HostClientPair<tk2dSpriteAnimator> _animator;

    /// <summary>
    /// Bi-directional lookup for animation clip names to IDs.
    /// </summary>
    private readonly BiLookup<string, byte> _animationClipNameIds;

    /// <summary>
    /// Host-client pair for the lists of FSMs on the entity.
    /// </summary>
    private readonly HostClientPair<List<PlayMakerFSM>> _fsms;

    /// <summary>
    /// Dictionary mapping data types to entity components.
    /// </summary>
    private readonly Dictionary<EntityComponentType, EntityComponent> _components;

    /// <summary>
    /// Dictionary mapping FSM actions to their entity action data instances.
    /// </summary>
    private readonly Dictionary<FsmStateAction, HookedEntityAction> _hookedActions;
    /// <summary>
    /// Set of FSM action types that have been hooked to prevent duplicate hooks.
    /// </summary>
    private readonly HashSet<Type> _hookedTypes;

    /// <summary>
    /// Whether the unity game object for the host entity was originally active.
    /// </summary>
    private bool _originalIsActive;

    /// <summary>
    /// Whether the host object was only active when the entity was made because the game prepares it, see
    /// <see cref="PreparedHosts"/>.
    /// </summary>
    public bool WasOnlyPrepared { get; }

    /// <summary>
    /// Whether the entity is controlled, i.e. in control by updates from the server.
    /// </summary>
    private bool _isControlled;

    /// <summary>
    /// Whether the scene host is determined, or alternatively whether the entity has been determined to be a host or client entity.
    /// </summary>
    private bool _isSceneHostDetermined;

    /// <summary>
    /// The last position of the entity.
    /// </summary>
    private Vector3 _lastPosition;

    /// <summary>
    /// How many seconds an entity that we simulate has to stand still until the others are told that it stopped.
    /// </summary>
    private const float StopDelay = 0.1f;

    /// <summary>
    /// When the others are told that this entity stopped, or 0 if they know.
    /// </summary>
    private float _stopTime;
    /// <summary>
    /// The last scale of the entity.
    /// </summary>
    private Vector3 _lastScale;
    /// <summary>
    /// The scale that the client object should have: the scale of the host object when the entity was made, or the last
    /// one that was received.
    /// </summary>
    private Vector3 _clientScale;
    /// <summary>
    /// Whether the game object for the entity was last active.
    /// </summary>
    private bool _lastIsActive;

    /// <summary>
    /// Whether to allow the client entity to animate itself.
    /// </summary>
    private bool _allowClientAnimation;

    /// <summary>
    /// Flags that are sent together with the wrap mode of an animation (which only uses the lowest three bits). Restart:
    /// the clip starts again from the sent frame, also if it was already playing. Frozen: the animation stands still on
    /// the sent frame, because the game stopped or paused it.
    /// </summary>
    private const byte AnimationRestartFlag = 0x10;
    private const byte AnimationFrozenFlag = 0x08;
    private const byte AnimationWrapModeMask = 0x07;

    /// <summary>
    /// Whether the animation of the host object stood still at the last check.
    /// </summary>
    private bool _lastAnimationFrozen;

    /// <summary>
    /// The state that ContinueAsHost enters again and all of its actions. For that moment the state holds only its continuous
    /// actions, so the position of an action in it is not the one that the others use.
    /// </summary>
    private FsmState _restoringState;
    private FsmStateAction[] _restoringActions;

    /// <summary>
    /// Whether MakeHost got the host object ready to simulate, so its FSMs can be restored.
    /// </summary>
    private bool _isReadyToRestore;

    /// <summary>
    /// The FSMs that RestoreFsms put into the state where the previous player left them, for ContinueAsHost. With each, that
    /// state and whether the FSM was active at that moment.
    /// </summary>
    private readonly List<(PlayMakerFSM Fsm, FsmState State, bool IsActive)> _fsmsToContinue = [];

    /// <summary>
    /// Whether the enemy was woken in our game while another player simulated it.
    /// </summary>
    private bool _wasWoken;

    /// <summary>
    /// Whether the Hollow Knight was taking a player into the dream when we took over.
    /// </summary>
    private bool _isEnteringDream;

    /// <summary>
    /// List of snapshots for each FSM of a host entity that contain latest values for state and FSM variables.
    /// Used to check whether state/variables change and to update the server accordingly.
    /// </summary>
    private readonly List<FsmSnapshot> _fsmSnapshots;

    /// <summary>
    /// The entities by the sprite animators of their host and client objects.
    /// </summary>
    private static readonly Dictionary<tk2dSpriteAnimator, Entity> AnimatorEntities = new();

    /// <summary>
    /// The client objects of all entities.
    /// </summary>
    private static readonly Dictionary<GameObject, GameObject> ClientObjects = new();

    /// <summary>
    /// Whether an object is the copy of an enemy that another player simulates.
    /// </summary>
    public static bool IsClientObject(GameObject gameObject) => ClientObjects.ContainsKey(gameObject);

    /// <summary>
    /// Get the host object of the entity that the given object is the copy of, or null if it is not such a copy.
    /// </summary>
    public static GameObject GetHostObject(GameObject clientObject) =>
        ClientObjects.TryGetValue(clientObject, out var hostObject) ? hostObject : null;

    /// <summary>
    /// The entities by their host objects, while the ActivateGameObject action is watched for them: until it is known who
    /// simulates them, and while another player does.
    /// </summary>
    private static readonly Dictionary<GameObject, Entity> WatchedHosts = new();

    /// <summary>
    /// Objects that the game turned on for a moment while their room loads, so that they are prepared, and turns off again
    /// in the next Start (AwakenChildren, for example on the dream warriors).
    /// </summary>
    private static readonly HashSet<GameObject> PreparedHosts = new();

    /// <summary>
    /// Events that the FSMs of the host object did not get while it was held back, before the scene host was
    /// determined. They are given to the FSMs when we turn out to be the scene host.
    /// </summary>
    private readonly List<(PlayMakerFSM fsm, string eventName)> _missedEvents = new();

    /// <summary>
    /// Parts of the client object that the initialization of its FSMs took out of it. They are only seen while another
    /// player simulates the entity, because the host object has such parts of its own.
    /// </summary>
    private readonly List<GameObject> _detachedClientParts = new();

    /// <summary>
    /// The parts of the host object whose copies are in <see cref="_detachedClientParts"/>. The components that pair the
    /// children of the host and client object leave them out, so that a later child with the same name is not paired
    /// with the copy of the wrong one.
    /// </summary>
    private readonly HashSet<Transform> _hostPartsWithoutCopy = new();

    public Entity(
        NetClient netClient,
        ushort id,
        ushort scene,
        EntityType type,
        GameObject hostObject,
        GameObject clientObject = null,
        params EntityComponentType[] types
    ) {
        _netClient = netClient;
        Id = id;
        Scene = scene;

        Type = type;

        _isControlled = true;

        if (clientObject == null) {
            Object = new HostClientPair<GameObject> {
                Host = hostObject,
                Client = UnityEngine.Object.Instantiate(
                    hostObject,
                    hostObject.transform.position,
                    hostObject.transform.rotation
                )
            };

            DestroyManagedChildren(Object.Client);

            _hasParent = false;
        } else {
            Object = new HostClientPair<GameObject> {
                Host = hostObject,
                Client = clientObject
            };

            _hasParent = true;
        }

        Object.Client.transform.localScale = _lastScale = _hasParent 
            ? Object.Host.transform.localScale 
            : Object.Host.transform.lossyScale;
        _clientScale = _lastScale;

        // Store whether the host object was active and set it not active until we know if we are scene host
        WasOnlyPrepared = PreparedHosts.Contains(hostObject);
        _originalIsActive = Object.Host.activeSelf && !WasOnlyPrepared;

        _lastIsActive = _hasParent ? Object.Host.activeSelf : Object.Host.activeInHierarchy;

        Logger.Info(
            $"Entity '{Object.Host.name}' was original active: {_originalIsActive}, last active: {_lastIsActive}");

        // Add a position interpolation component to the enemy so we can smooth out position updates
        Object.Client.AddComponent<PositionInterpolation>();

        // Register an update event to send position updates and check for certain value changes. This happens after
        // all updates of the frame, because the game often corrects a position there, after physics moved the object
        // (for example the defeated God Tamer, who is put back on the floor every frame)
        MonoBehaviourUtil.Instance.OnLateUpdateEvent += OnUpdate;

        _animator = new HostClientPair<tk2dSpriteAnimator> {
            Host = Object.Host.GetComponent<tk2dSpriteAnimator>(),
            Client = Object.Client.GetComponent<tk2dSpriteAnimator>()
        };
        if (_animator.Host != null) {
            _animationClipNameIds = new BiLookup<string, byte>();

            var index = 0;
            foreach (var animationClip in _animator.Host.Library.clips) {
                if (_animationClipNameIds.ContainsFirst(animationClip.name)) {
                    continue;
                }

                _animationClipNameIds.Add(animationClip.name, (byte)index++);

                if (index > byte.MaxValue) {
                    Logger.Error($"Too many animation clips to fit in a byte for entity: {Object.Client.name}");
                    break;
                }
            }

            AnimatorEntities[_animator.Host] = this;
            if (_animator.Client != null) {
                AnimatorEntities[_animator.Client] = this;
            }
        }
        
        // Always disallow the client object from being recycled, because it will simply be destroyed
        ClientObjects[Object.Client] = Object.Host;
        
        // Watch the ActivateGameObject action to update the active state of the host game object before scene host is
        // determined
        WatchedHosts[Object.Host] = this;

        _fsms = new HostClientPair<List<PlayMakerFSM>> {
            Host = Object.Host.GetComponents<PlayMakerFSM>().ToList(),
            Client = Object.Client.GetComponents<PlayMakerFSM>().ToList()
        };

        _hookedActions = new Dictionary<FsmStateAction, HookedEntityAction>();
        _hookedTypes = new HashSet<Type>();
        _fsmSnapshots = new List<FsmSnapshot>();
        foreach (var fsm in _fsms.Host) {
            ProcessHostFsm(fsm);
        }

        // Remove all components that (re-)activate FSMs
        foreach (var fsmActivator in Object.Client.GetComponents<FSMActivator>()) {
            fsmActivator.StopAllCoroutines();
            UnityEngine.Object.Destroy(fsmActivator);
        }

        // Initializing the FSMs of the copy can take parts out of it, such as the beam of the Crystal Guardian
        var clientParts = Object.Client.GetComponentsInChildren<Transform>(true);
        // The copy was just made from the host object, so until then their parts are in the same order
        var hostParts = Object.Host.GetComponentsInChildren<Transform>(true);
        foreach (var fsm in _fsms.Client) {
            ProcessClientFsm(fsm);
        }

        for (var i = 0; i < clientParts.Length; i++) {
            var part = clientParts[i];
            if (part != null && !part.IsChildOf(Object.Client.transform)) {
                _detachedClientParts.Add(part.gameObject);

                if (hostParts.Length == clientParts.Length && hostParts[i].name == part.name) {
                    _hostPartsWithoutCopy.Add(hostParts[i]);
                }
            }
        }

        _components = new Dictionary<EntityComponentType, EntityComponent>();
        HandleComponents(types);
        foreach (var component in _components.Values) {
            component.Scene = scene;
        }

        
        HandleEnemyDeathEffects();

        Object.Host.SetActive(false);
        Object.Client.SetActive(false);
        MissedEvents.Add(this);
        
        CheckGodhome();
        
        // // Debug code that logs each action's OnEnter method call
        // foreach (var fsm in _fsms.Host) {
        //     foreach (var state in fsm.FsmStates) {
        //         foreach (var action in state.Actions) {
        //             FsmActionHooks.RegisterFsmStateActionType(action.GetType(), stateAction => {
        //                 if (stateAction != action) {
        //                     return;
        //                 }
        //                 
        //                 Logger.Debug($"Entity ({Id}, {Type}) has host FSM enter action: {state.Name}, {action.GetType()}, {state.Actions.ToList().IndexOf(action)}");
        //             });
        //         }
        //     }
        // }
    }

    /// <summary>
    /// Destroy the children of the given game object that are registered entities in the system themselves.
    /// Recursively go through the non-registered children as well.
    /// </summary>
    /// <param name="root">The root game object to start searching for children.</param>
    private void DestroyManagedChildren(GameObject root) {
        foreach (var child in root.GetChildren()) {
            if (EntityRegistry.TryGetEntry(child, out var entry)) {
                Logger.Debug($"Found managed child: {child.name}, {entry.Type}, destroying it");
                UnityEngine.Object.Destroy(child);
            } else {
                DestroyManagedChildren(child);
            }
        }
    }

    /// <summary>
    /// Processes the given FSM for the host entity by hooking supported FSM actions.
    /// </summary>
    /// <param name="fsm">The Playmaker FSM to process.</param>
    private void ProcessHostFsm(PlayMakerFSM fsm) {
        Logger.Info($"Processing host FSM: {fsm.Fsm.Name}");

        EntityInitializer.CheckPreProcessFsm(fsm);
        
        for (var i = 0; i < fsm.FsmStates.Length; i++) {
            var state = fsm.FsmStates[i];
            var stateName = state.Name;

            for (var j = 0; j < state.Actions.Length; j++) {
                var action = state.Actions[j];
                if (!action.Enabled) {
                    continue;
                }

                if (!EntityFsmActions.SupportedActionTypes.Contains(action.GetType())) {
                    continue;
                }

                if (action.Fsm == null) {
                    Logger.Error($"FSM in action for state ({i}, {state.Name}), action ({j}, {action.GetType()}) is null");
                    continue;
                }

                _hookedActions[action] = new HookedEntityAction {
                    Action = action,
                    FsmIndex = _fsms.Host.IndexOf(fsm),
                    StateIndex = i,
                    ActionIndex = j
                };
                Logger.Info(
                    $"Created hooked action: {action.GetType()}, {_fsms.Host.IndexOf(fsm)}, {stateName}, {j}");

                if (_hookedTypes.Add(action.GetType())) {
                    FsmActionHooks.RegisterFsmStateActionType(action.GetType(), OnActionEntered);
                }
            }
        }

        var snapshot = new FsmSnapshot {
            CurrentState = fsm.ActiveStateName
        };

        snapshot.Floats = fsm.FsmVariables.FloatVariables.Select(f => f.Value).ToArray();
        snapshot.Ints = fsm.FsmVariables.IntVariables.Select(i => i.Value).ToArray();
        snapshot.Bools = fsm.FsmVariables.BoolVariables.Select(b => b.Value).ToArray();
        snapshot.Strings = fsm.FsmVariables.StringVariables.Select(s => s.Value).ToArray();
        snapshot.Vector2s = fsm.FsmVariables.Vector2Variables.Select(v => v.Value).ToArray();
        snapshot.Vector3s = fsm.FsmVariables.Vector3Variables.Select(v => v.Value).ToArray();

        _fsmSnapshots.Add(snapshot);
    }

    /// <summary>
    /// Processes the given FSM for the client entity by disabling it.
    /// </summary>
    /// <param name="fsm">The Playmaker FSM to process.</param>
    private void ProcessClientFsm(PlayMakerFSM fsm) {
        Logger.Info($"Processing client FSM: {fsm.Fsm.Name}");
        EntityInitializer.InitializeFsm(fsm);
        fsm.enabled = false;
    }

    /// <summary>
    /// Check the host and client objects for components that are supported for networking.
    /// </summary>
    private void HandleComponents(EntityComponentType[] types) {
        var addedComponentsString = $"Adding components to entity ({Object.Host.name}, {Id}):";
        
        var hostHealthManager = Object.Host.GetComponent<HealthManager>();
        var clientHealthManager = Object.Client.GetComponent<HealthManager>();
        if (hostHealthManager != null && clientHealthManager != null) {
            var healthManager = new HostClientPair<HealthManager> {
                Host = hostHealthManager,
                Client = clientHealthManager
            };

            var hmComponent = new HealthManagerComponent(
                _netClient,
                Id,
                Object,
                healthManager
            );
            _components[EntityComponentType.Death] = hmComponent;
            _components[EntityComponentType.Invincibility] = hmComponent;
            _components[EntityComponentType.Health] = hmComponent;

            // Check if the object from the health manager is in any of the colosseum trial scenes and remove the
            // geo drops from them if so
            var goScene = hostHealthManager.gameObject.scene.name;
            if (goScene is "Room_Colosseum_Bronze" or "Room_Colosseum_Silver" or "Room_Colosseum_Gold") {
                clientHealthManager.SetGeoSmall(0);
                clientHealthManager.SetGeoMedium(0);
                clientHealthManager.SetGeoLarge(0);
            }

            addedComponentsString += " Death Invincibility";
        }

        var climber = Object.Client.GetComponent<Climber>();
        if (climber != null) {
            _components[EntityComponentType.Climber] = new ClimberComponent(
                _netClient,
                Id,
                Object,
                climber
            );
            _components[EntityComponentType.Rotation] = new RotationComponent(
                _netClient,
                Id,
                Object
            );
            
            addedComponentsString += " Climber Rotation";
        }

        var hostCollider = Object.Host.GetComponent<Collider2D>();
        var clientCollider = Object.Client.GetComponent<Collider2D>();
        if (hostCollider != null && clientCollider != null) {
            Logger.Info($"Adding collider component to entity: {Object.Host.name}");

            var collider = new HostClientPair<Collider2D> {
                Host = hostCollider,
                Client = clientCollider
            };

            _components[EntityComponentType.Collider] = new ColliderComponent(
                _netClient,
                Id,
                Object,
                collider
            );
            
            addedComponentsString += " Collider";
        }

        var hostDamageHero = Object.Host.GetComponent<DamageHero>();
        var clientDamageHero = Object.Client.GetComponent<DamageHero>();
        if (hostDamageHero != null && clientDamageHero != null) {
            Logger.Info($"Adding DamageHero component to entity: {Object.Host.name}");

            var damageHero = new HostClientPair<DamageHero> {
                Host = hostDamageHero,
                Client = clientDamageHero
            };

            _components[EntityComponentType.DamageHero] = new DamageHeroComponent(
                _netClient,
                Id,
                Object,
                damageHero
            );
            
            addedComponentsString += " DamageHero";
        }
        
        var hostMeshRenderer = Object.Host.GetComponent<MeshRenderer>();
        var clientMeshRenderer = Object.Client.GetComponent<MeshRenderer>();
        if (hostMeshRenderer != null && clientMeshRenderer != null) {
            Logger.Info($"Adding MeshRenderer component to entity: {Object.Host.name}");

            var meshRenderer = new HostClientPair<MeshRenderer> {
                Host = hostMeshRenderer,
                Client = clientMeshRenderer
            };

            _components[EntityComponentType.MeshRenderer] = new MeshRendererComponent(
                _netClient,
                Id,
                Object,
                meshRenderer
            );
            
            addedComponentsString += " MeshRenderer";
        }

        EntityInitializer.RemoveClientTypes(Object.Client);

        // Instantiate all types defined in the entity registry, which are passed to the constructor
        foreach (var type in types) {
            var component = ComponentFactory.InstantiateByType(type, _netClient, Id, Object);
            if (component == null) {
                Logger.Debug($"Could not instantiate component for type: {type}");
            } else {
                _components[type] = component;
            }
            
            addedComponentsString += $" {type}";
        }

        // A boss that starts its own music, such as Sly or the Mantis Lords, also needs it to be the same for everyone
        if (!types.Contains(EntityComponentType.Music) && _fsms.Host.Any(fsm => fsm.FsmStates.Any(
                state => state.Actions.Any(action => action is HutongGames.PlayMaker.Actions.ApplyMusicCue
                    or HutongGames.PlayMaker.Actions.TransitionToAudioSnapshot)
            ))) {
            var component = ComponentFactory.InstantiateByType(EntityComponentType.Music, _netClient, Id, Object);
            if (component != null) {
                _components[EntityComponentType.Music] = component;
                addedComponentsString += $" {EntityComponentType.Music}";
            }
        }

        // Children that are drawn or hurt the player are the same for everyone, except where each player's own game
        // shows them
        if (!types.Contains(EntityComponentType.DreamPlatform) && !types.Contains(EntityComponentType.FlipPlatform) &&
            !types.Contains(EntityComponentType.ChildrenActivation)) {
            var childVisibility = new ChildVisibilityComponent(_netClient, Id, Object, _hostPartsWithoutCopy);
            if (childVisibility.HasParts) {
                _components[EntityComponentType.ChildVisibility] = childVisibility;
                addedComponentsString += " ChildVisibility";
            }

            var childAnimation = new ChildAnimationComponent(_netClient, Id, Object, _hostPartsWithoutCopy);
            if (childAnimation.HasAnimators) {
                _components[EntityComponentType.ChildAnimation] = childAnimation;
                addedComponentsString += " ChildAnimation";
            }
        }

        // The layer and depth are the same for everyone too
        _components[EntityComponentType.Transform] = new TransformComponent(
            _netClient,
            Id,
            Object,
            _hasParent,
            !types.Contains(EntityComponentType.ZPosition)
        );
        addedComponentsString += " Transform";

        // The FSMs of objects that hold the entity, such as the entrance of the God Tamer, go at the same time for everyone
        var parentFsm = new ParentFsmComponent(_netClient, Id, Type, Object);
        if (parentFsm.HasFsms) {
            _components[EntityComponentType.ParentFsm] = parentFsm;
            addedComponentsString += " ParentFsm";
        }

        Logger.Debug(addedComponentsString);
    }

    /// <summary>
    /// Handle specifics for a set of enemies that rely on EnemyDeathEffects for additional enemies.
    /// </summary>
    private void HandleEnemyDeathEffects() {
        string corpseName;
        switch (Type) {
            case EntityType.Ooma:
            // The jellyfish of Uumuu in Godhome, an Ooma with a type of its own
            case EntityType.UumuuJellyfish:
                corpseName = "Corpse Jellyfish(Clone)";
                break;
            case EntityType.Flukemon:
                corpseName = "Corpse Flukeman(Clone)";
                break;
            case EntityType.HuskHornhead:
                corpseName = "Zombie Spider 2(Clone)";
                break;
            case EntityType.WanderingHusk:
                corpseName = "Zombie Spider 1(Clone)";
                break;
            case EntityType.DungDefender:
                corpseName = "Corpse Dung Defender(Clone)";
                break;
            case EntityType.BrokenVessel:
                corpseName = "Corpse Infected Knight(Clone)";
                break;
            case EntityType.LostKin:
                corpseName = "Corpse Infected Knight Dream(Clone)";
                break;
            default:
                return;
        }
        
        Logger.Debug($"Entity ({Id}, {Type}) has corpse that is also enemy, deleting death effects and corpse from client entity");
        
        var enemyDeathEffects = Object.Client.GetComponent<EnemyDeathEffects>();
        if (enemyDeathEffects == null) {
            Logger.Debug("  EnemyDeathEffects is null, cannot remove");
        }
        UnityEngine.Object.Destroy(enemyDeathEffects);

        var corpse = Object.Client.FindGameObjectInChildren(corpseName);
        if (corpse != null) {
            Logger.Debug($"  Destroying corpse of client object: {corpse.name}");
            UnityEngine.Object.Destroy(corpse);
        } else {
            Logger.Debug("  Could not find corpse of client object");
        }
    }

    /// <summary>
    /// Checks whether this is an enemy in a godhome fight. If that's the case, the health manager of the client
    /// object will have their death be registered as a trigger for the boss scene controller. This ensures that
    /// fights will end on scene clients if the client objects die.
    /// </summary>
    private void CheckGodhome() {
        var hostHealthManager = Object.Host.GetComponent<HealthManager>();
        if (hostHealthManager == null) {
            return;
        }
        
        var clientHealthManager = Object.Client.GetComponent<HealthManager>();
        if (clientHealthManager == null) {
            Logger.Debug($"Entity ({Id}, {Type}) has HealthManager on host but not on client");
            return;
        }
        
        // Searching all objects takes milliseconds, which was done for every spawned object, so the controller that the
        // game remembers is used if it belongs to this scene
        var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var bossSceneController = BossSceneController.Instance;
        if (bossSceneController == null) {
            return;
        }

        if (!bossSceneController.gameObject.scene.Equals(activeScene)) {
            bossSceneController = UnityEngine.Object.FindObjectsOfType<BossSceneController>().FirstOrDefault(
                con => con.gameObject.scene.Equals(activeScene)
            );
            if (bossSceneController == null) {
                return;
            }
        }
        
        if (!bossSceneController.bosses.Contains(hostHealthManager)) {
            return;
        }
        
        Logger.Debug($"Entity ({Id}, {Type}) is contained in the boss scene controller, registering on death");
        
        // Somebody who arrives while the boss dies can hear it both as it happens and as something that happened before
        var isCounted = false;

        clientHealthManager.OnDeath += OnBossDeath;

        // If the boss died before we arrived, it will not die here
        if (_components.TryGetValue(EntityComponentType.Death, out var component)) {
            ((HealthManagerComponent) component).DiedEarlierEvent += OnBossDeath;
        }

        return;

        void OnBossDeath() {
            if (isCounted) {
                return;
            }

            isCounted = true;

            Logger.Debug("OnDeath triggered for health manager in boss scene controller");

            var bossesLeft = ReflectionHelper.GetField<BossSceneController, int>(bossSceneController, "bossesLeft");
            ReflectionHelper.SetField(bossSceneController, "bossesLeft", bossesLeft - 1);
            
            ReflectionHelper.CallMethod(bossSceneController, "CheckBossesDead");
        }
    }

    /// <summary>
    /// Callback method for entering a hooked FSM action.
    /// </summary>
    /// <param name="self">The FSM action instance that was entered.</param>
    private void OnActionEntered(FsmStateAction self) {
        if (_isControlled) {
            return;
        }

        if (!_hookedActions.TryGetValue(self, out var hookedEntityAction) &&
            !TryFindReloadedAction(self, out hookedEntityAction)) {
            return;
        }

        Logger.Info(
            $"Entity ({Id}, {Type}) hooked action: {self.Fsm.Name}, {self.State.Name}, {self.GetType()} ({hookedEntityAction.FsmIndex}, {hookedEntityAction.StateIndex}, {hookedEntityAction.ActionIndex})");

        var networkData = new EntityNetworkData {
            Type = EntityComponentType.Fsm
        };

        if (_fsms.Host.Count > 1) {
            networkData.Packet.Write((byte)hookedEntityAction.FsmIndex);
        }

        networkData.Packet.Write((byte)hookedEntityAction.StateIndex);
        networkData.Packet.Write((byte)hookedEntityAction.ActionIndex);

        // Only if the GetNetworkDataFromAction method returns true do we add the entity data
        // for sending
        if (EntityFsmActions.GetNetworkDataFromAction(networkData, self)) {
            _netClient.UpdateManager.AddEntityData(Id, Scene, networkData);
        }
    }

    /// <summary>
    /// Find an action of one of our host FSMs that is not among the hooked actions. The game loads the actions of an FSM
    /// again when its object becomes active for the first time. For a boss that is still inactive when the room loads,
    /// such as Grimm, the hooked actions are then not the ones that run, and nothing that it does would reach the others.
    /// </summary>
    /// <param name="self">The FSM action instance that was entered.</param>
    /// <param name="hookedEntityAction">Where the action is in our FSMs, if it is one of them.</param>
    /// <returns>Whether the action belongs to one of our host FSMs and is supported.</returns>
    private bool TryFindReloadedAction(FsmStateAction self, out HookedEntityAction hookedEntityAction) {
        hookedEntityAction = null;

        // This runs for every hooked action that any FSM in the game enters, so the cheap checks come first and the search
        // needs no closure or Unity null checks
        if (self.State == null || !self.Enabled || !EntityFsmActions.SupportedActionTypes.Contains(self.GetType())) {
            return false;
        }

        var fsmIndex = -1;
        for (var i = 0; i < _fsms.Host.Count; i++) {
            if (_fsms.Host[i].Fsm == self.Fsm) {
                fsmIndex = i;
                break;
            }
        }

        if (fsmIndex < 0) {
            return false;
        }

        var stateIndex = Array.IndexOf(_fsms.Host[fsmIndex].FsmStates, self.State);
        var actionIndex = Array.IndexOf(self.State == _restoringState ? _restoringActions : self.State.Actions, self);
        if (stateIndex < 0 || actionIndex < 0) {
            return false;
        }

        hookedEntityAction = _hookedActions[self] = new HookedEntityAction {
            Action = self,
            FsmIndex = fsmIndex,
            StateIndex = stateIndex,
            ActionIndex = actionIndex
        };
        return true;
    }

    /// <summary>
    /// Callback method for handling updates.
    /// </summary>
    [SuppressMessage("ReSharper", "CompareOfFloatsByEqualityOperator")]
    private void OnUpdate() {
        // Scripts of the copy itself can change its scale, which the scene host never sends because its own object stays
        // the same. For example, the copy of the Enraged Guardian faced the other way for the whole fight
        if (_isControlled && Object.Client != null && Object.Client.transform.localScale != _clientScale) {
            Object.Client.transform.localScale = _clientScale;
        }

        // If the enemy dies or disappears in the middle of a state, we never hear that it left that state
        if (_isControlled && (Object.Client == null || !Object.Client.activeInHierarchy)) {
            StopActionsInState();
        }

        if (Object.Host == null) {
            if (_lastIsActive) {
                // If the host object was active, but now it null (or destroyed in Unity), we can send
                // to the server that the entity can be regarded as inactive
                if (Object.Client == null) {
                    Logger.Info($"Entity ({Id}, {Type}) host and client object is null (or destroyed) and was active");
                } else {
                    Logger.Info($"Entity '{Object.Client.name}' host object is null (or destroyed) and was active");
                }

                _lastIsActive = false;

                // The host object is not used while another player simulates the entity
                if (_isControlled) {
                    return;
                }

                _netClient.UpdateManager.UpdateEntityIsActive(
                    Id,
                    Scene,
                    false
                );
            }

            return;
        }

        var hostObjectActive = Object.Host.activeSelf;

        if (_isControlled) {
            if (hostObjectActive) {
                if (!_isSceneHostDetermined) {
                    Logger.Info($"Entity '{Object.Host.name}' host object became active, but scene host is not determined yet, re-disabling for now");
                    _originalIsActive = true;
                } else {
                    Logger.Info($"Entity '{Object.Host.name}' host object became active, re-disabling");
                }

                Object.Host.SetActive(false);
            }

            return;
        }

        var transform = Object.Host.transform;

        var newPosition = _hasParent ? transform.localPosition : transform.position;
        if (newPosition != _lastPosition) {
            _lastPosition = newPosition;
            _stopTime = Time.fixedTime + StopDelay;

            _netClient.UpdateManager.UpdateEntityPosition(
                Id,
                Scene,
                new Vector2(newPosition.x, newPosition.y)
            );
        } else if (_stopTime > 0f && Time.fixedTime > _stopTime) {
            // Once more, so the others know that it stopped. See PositionInterpolation.Velocity. This is the time of the
            // physics, because everything stands still for a moment while we leave the room or when the game freezes for a hit
            _stopTime = 0f;

            _netClient.UpdateManager.UpdateEntityPosition(
                Id,
                Scene,
                new Vector2(newPosition.x, newPosition.y)
            );
        }

        const float epsilon = 0.0001f;

        var newScale = _hasParent ? transform.localScale : transform.lossyScale;
        if (newScale != _lastScale) {
            var scaleData = new EntityUpdate.ScaleData {
                origin = true
            };

            if (newScale.x != _lastScale.x) {
                scaleData.x = true;
                scaleData.xScale = newScale.x;

                if (System.Math.Abs(newScale.x - _lastScale.x * -1) < epsilon) {
                    scaleData.xFlipped = true;
                }
            }
            
            if (newScale.y != _lastScale.y) {
                scaleData.y = true;
                scaleData.yScale = newScale.y;

                if (System.Math.Abs(newScale.y - _lastScale.y * -1) < epsilon) {
                    scaleData.yFlipped = true;
                }
            }
            
            if (newScale.z != _lastScale.z) {
                scaleData.z = true;
                scaleData.zScale = newScale.z;

                if (System.Math.Abs(newScale.z - _lastScale.z * -1) < epsilon) {
                    scaleData.zFlipped = true;
                }
            }

            _netClient.UpdateManager.UpdateEntityScale(Id, Scene, scaleData);
            
            _lastScale = newScale;
        }

        CheckAnimationFrozen();

        var newActive = _hasParent ? Object.Host.activeSelf : Object.Host.activeInHierarchy;
        if (newActive != _lastIsActive) {
            _lastIsActive = newActive;

            Logger.Info($"Entity '{Object.Host.name}' changed active: {newActive}");

            _netClient.UpdateManager.UpdateEntityIsActive(
                Id,
                Scene,
                newActive
            );
        }

        for (byte fsmIndex = 0; fsmIndex < _fsms.Host.Count; fsmIndex++) {
            var fsm = _fsms.Host[fsmIndex];
            var snapshot = _fsmSnapshots[fsmIndex];

            // Only created for a change, because this is done for every enemy with every frame
            EntityHostFsmData data = null;

            var lastStateName = snapshot.CurrentState;
            var stateName = fsm.ActiveStateName;
            if (stateName != lastStateName) {
                snapshot.CurrentState = stateName;

                data = new EntityHostFsmData();
                data.Types.Add(EntityHostFsmData.Type.State);
                data.CurrentState = (byte) Array.IndexOf(fsm.FsmStates, fsm.Fsm.ActiveState);
                
                Logger.Debug($"Entity ({Id}, {Type}) host changed states: {lastStateName}, {stateName}");
            }

            // Define a method that allows generalization of checking for changes in all FSM variables
            void CondAddData<TVar, TBase, TData>(
                TVar[] fsmVars,
                TBase[] snapshotArray,
                Func<TVar, TBase> fsmVarValue,
                EntityHostFsmData.Type type,
                Func<EntityHostFsmData, Dictionary<byte, TData>> getDataDict
            ) {
                for (byte i = 0; i < fsmVars.Length; i++) {
                    var fsmVar = fsmVars[i];
                    var snapshotVar = snapshotArray[i];

                    if (snapshotVar == null) {
                        Logger.Warn("No last value found for FSM var");
                        continue;
                    }

                    var value = fsmVarValue.Invoke(fsmVar);
                    if (value != null && !EqualityComparer<TBase>.Default.Equals(value, snapshotVar)) {
                        // Update the value in the snapshot since it changed
                        snapshotArray[i] = value;

                        data ??= new EntityHostFsmData();
                        data.Types.Add(type);
                        var dataDict = getDataDict.Invoke(data);
                        // Some funky casting here to make sure we can use this method with Vector2 and Vector3
                        // Since there is a mismatch between our Hkmp.Math.Vector2 and Unity's Vector2
                        // But our types have explicit converters, so casting is possible
                        if (value is UnityEngine.Vector2 vec2) {
                            dataDict[i] = (TData) (object) (Vector2) vec2;
                        } else if (value is Vector3 vec3) {
                            dataDict[i] = (TData) (object) (Hkmp.Math.Vector3) vec3;
                        } else {
                            dataDict[i] = (TData) (object) value;
                        }
                    }
                }
            }

            CondAddData(
                fsm.FsmVariables.FloatVariables, 
                snapshot.Floats,
                fsmFloat => fsmFloat.Value,
                EntityHostFsmData.Type.Floats,
                hostData => hostData.Floats
            );
            CondAddData(
                fsm.FsmVariables.IntVariables, 
                snapshot.Ints,
                fsmInt => fsmInt.Value,
                EntityHostFsmData.Type.Ints,
                hostData => hostData.Ints
            );
            CondAddData(
                fsm.FsmVariables.BoolVariables, 
                snapshot.Bools,
                fsmBool => fsmBool.Value,
                EntityHostFsmData.Type.Bools,
                hostData => hostData.Bools
            );
            CondAddData(
                fsm.FsmVariables.StringVariables, 
                snapshot.Strings,
                fsmString => fsmString.Value,
                EntityHostFsmData.Type.Strings,
                hostData => hostData.Strings
            );
            CondAddData(
                fsm.FsmVariables.Vector2Variables, 
                snapshot.Vector2s,
                fsmVec2 => fsmVec2.Value,
                EntityHostFsmData.Type.Vector2s,
                hostData => hostData.Vec2s
            );
            CondAddData(
                fsm.FsmVariables.Vector3Variables, 
                snapshot.Vector3s,
                fsmVec3 => fsmVec3.Value,
                EntityHostFsmData.Type.Vector3s,
                hostData => hostData.Vec3s
            );

            if (data != null) {
                _netClient.UpdateManager.AddEntityHostFsmData(Id, Scene, fsmIndex, data);
            }
        }
    }

    /// <summary>
    /// Register the hooks that all entities share. One hook for all is much faster than one for each entity, because
    /// adding and removing a hook takes long, which was done for every spawned projectile, and because each animation,
    /// recycled object and activated object of the game went through the hooks of all entities.
    /// </summary>
    public static void RegisterHooks() {
        On.tk2dSpriteAnimator.Play_tk2dSpriteAnimationClip_float_float += OnAnyAnimationPlayed;
        On.ObjectPool.Recycle_GameObject += OnAnyObjectRecycled;
        ActivateGameObject.DoActivateGameObject += OnAnyDoActivateGameObject;
#if GAME_12620
        On.AwakenChildren.Awake += OnAnyAwakenChildrenAwake;
        On.AwakenChildren.Start += OnAnyAwakenChildrenStart;
#endif
        ActivateAllChildren.OnEnter += OnAnyActivateAllChildren;
    }

    /// <summary>
    /// Deregister the hooks that all entities share.
    /// </summary>
    public static void DeregisterHooks() {
        On.tk2dSpriteAnimator.Play_tk2dSpriteAnimationClip_float_float -= OnAnyAnimationPlayed;
        On.ObjectPool.Recycle_GameObject -= OnAnyObjectRecycled;
        ActivateGameObject.DoActivateGameObject -= OnAnyDoActivateGameObject;
#if GAME_12620
        On.AwakenChildren.Awake -= OnAnyAwakenChildrenAwake;
        On.AwakenChildren.Start -= OnAnyAwakenChildrenStart;
#endif
        PreparedHosts.Clear();
        ActivateAllChildren.OnEnter -= OnAnyActivateAllChildren;

        AnimatorEntities.Clear();
        ClientObjects.Clear();
        WatchedHosts.Clear();
    }

    /// <summary>
    /// Pass an animation that is played to the entity of the animator, if it belongs to one.
    /// </summary>
    private static void OnAnyAnimationPlayed(
        On.tk2dSpriteAnimator.orig_Play_tk2dSpriteAnimationClip_float_float orig,
        tk2dSpriteAnimator self,
        tk2dSpriteAnimationClip clip,
        float clipStartTime,
        float overrideFps
    ) {
        if ((object) self != null && AnimatorEntities.TryGetValue(self, out var entity)) {
            entity.OnAnimationPlayed(orig, self, clip, clipStartTime, overrideFps);
        } else {
            orig(self, clip, clipStartTime, overrideFps);
        }
    }

    /// <summary>
    /// Prevent client objects of entities from being recycled.
    /// </summary>
    private static void OnAnyObjectRecycled(On.ObjectPool.orig_Recycle_GameObject orig, GameObject obj) {
        if ((object) obj != null && ClientObjects.ContainsKey(obj)) {
            Logger.Debug($"Client object of entity: {obj.name} tried to be recycled");
            return;
        }

        orig(obj);
    }

    /// <summary>
    /// Pass a change of the 'active' of an object to the entity of the object, while it is watched.
    /// </summary>
    private static void OnAnyDoActivateGameObject(
        ActivateGameObject.orig_DoActivateGameObject orig,
        HutongGames.PlayMaker.Actions.ActivateGameObject self
    ) {
        if (WatchedHosts.Count > 0) {
            var target = self.Fsm.GetOwnerDefaultTarget(self.gameObject);
            if ((object) target != null && WatchedHosts.TryGetValue(target, out var entity)) {
                entity.OnDoActivateGameObject(orig, self);
                return;
            }
        }

        orig(self);
    }

#if GAME_12620
    /// <summary>
    /// The game turns some objects on for a moment when a room loads, so that they are prepared, and turns them off again
    /// in the next Start (AwakenChildren, for example on the dream warriors Elder Hu, No Eyes, Markoth, Xero and
    /// Gorb). Entities are made in between, also for a part of the room that is loaded later (Xero, Gorb). They noted their
    /// object as active and turned it on when the scene host was known (or showed it to the others for a moment), so a
    /// dream warrior fought without being woken with the Dream Nail. Note these objects, so the entity starts with the
    /// state that the game gives back.
    /// </summary>
    private static void OnAnyAwakenChildrenAwake(On.AwakenChildren.orig_Awake orig, AwakenChildren self) {
        orig(self);

        ForEachPrepared(self, target => PreparedHosts.Add(target));
    }

    /// <summary>
    /// The game turned the prepared objects off again, see <see cref="OnAnyAwakenChildrenAwake"/>.
    /// </summary>
    private static void OnAnyAwakenChildrenStart(On.AwakenChildren.orig_Start orig, AwakenChildren self) {
        orig(self);

        ForEachPrepared(self, target => PreparedHosts.Remove(target));
    }

    /// <summary>
    /// Do something for each object that an AwakenChildren turned on to prepare it. It only does that for objects that were
    /// not active, and never touches the others.
    /// </summary>
    private static void ForEachPrepared(AwakenChildren awaken, System.Action<GameObject> action) {
        if (!ReflectionHelper.GetField<AwakenChildren, bool>(awaken, "didAwaken")) {
            return;
        }

        var targets = ReflectionHelper.GetField<AwakenChildren, List<GameObject>>(awaken, "awakenTarget");
        var states = ReflectionHelper.GetField<AwakenChildren, bool[]>(awaken, "activeState");
        if (targets == null || states == null) {
            return;
        }

        for (var i = 0; i < targets.Count && i < states.Length; i++) {
            if (!states[i] && (object) targets[i] != null) {
                action.Invoke(targets[i]);
            }
        }
    }
#endif

    /// <summary>
    /// Pass a change of the 'active' of the children of an object to the entities of those children, while they are
    /// watched, like <see cref="OnAnyDoActivateGameObject"/>. When a room loads after its fight was won, some fights turn
    /// off all of their parts this way, the gates included (the arena in Abyss_17). Before, the entity of such a gate turned
    /// it on again once it was known who simulates the room, and the gate stayed closed for good.
    /// </summary>
    private static void OnAnyActivateAllChildren(
        ActivateAllChildren.orig_OnEnter orig,
        HutongGames.PlayMaker.Actions.ActivateAllChildren self
    ) {
        var parent = WatchedHosts.Count > 0 && self.gameObject != null ? self.gameObject.Value : null;
        if (parent == null || !parent.transform.Cast<Transform>().Any(child => WatchedHosts.ContainsKey(child.gameObject))) {
            orig(self);
            return;
        }

        foreach (Transform child in parent.transform) {
            if (!WatchedHosts.TryGetValue(child.gameObject, out var entity) || entity.LetGameActivate(self.activate)) {
                child.gameObject.SetActive(self.activate);
            }
        }

        self.Finish();
    }

    /// <summary>
    /// Whether the game may turn the host object on or off itself now. If not, the entity keeps what the game wanted, for
    /// when it is known who simulates the room. The same choice as <see cref="OnDoActivateGameObject"/> makes.
    /// </summary>
    private bool LetGameActivate(bool active) {
        if (Object.Host == null) {
            return true;
        }

        if (_isSceneHostDetermined) {
            return !(_isControlled && active);
        }

        _originalIsActive = active;
        return false;
    }

    /// <summary>
    /// Stop watching the ActivateGameObject action for the host object, because we simulate the entity or it is gone.
    /// </summary>
    private void StopWatchingActivation() {
        if (WatchedHosts.TryGetValue(Object.Host, out var entity) && entity == this) {
            WatchedHosts.Remove(Object.Host);
        }
    }

    /// <summary>
    /// Callback method for when the sprite animator plays an animation.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The sprite animator instance.</param>
    /// <param name="clip">The animation clip that was played.</param>
    /// <param name="clipStartTime">The start time of the animation clip.</param>
    /// <param name="overrideFps">The FPS override for the clip.</param>
    private void OnAnimationPlayed(
        On.tk2dSpriteAnimator.orig_Play_tk2dSpriteAnimationClip_float_float orig,
        tk2dSpriteAnimator self,
        tk2dSpriteAnimationClip clip,
        float clipStartTime,
        float overrideFps
    ) {
        if (self == _animator.Client) {
            if (!_allowClientAnimation) {
                Logger.Info($"Entity '{Object.Client.name}' client animator tried playing animation");
            } else {
                // Logger.Info($"Entity '{_object.Client.name}' client animator was allowed to play animation");

                orig(self, clip, clipStartTime, overrideFps);

                _allowClientAnimation = false;
            }

            return;
        }

        // Playing the clip that is already playing does nothing, unless it is played from a given time
        var restarts = self == _animator.Host && clip != null && (clipStartTime != 0f || !self.IsPlaying(clip));

        orig(self, clip, clipStartTime, overrideFps);

        if (self != _animator.Host) {
            return;
        }

        if (_isControlled || clip == null) {
            return;
        }

        SendAnimation(clip, restarts ? AnimationRestartFlag : (byte) 0, self.CurrentFrame);
    }

    /// <summary>
    /// Sends the given animation clip of the host object, with flags for how it plays and the frame it is on.
    /// </summary>
    private void SendAnimation(tk2dSpriteAnimationClip clip, byte flags, int frame) {
        if (!_animationClipNameIds.TryGetValue(clip.name, out var animationId)) {
            Logger.Warn($"Entity '{Object.Client.name}' played unknown animation: {clip.name}");
            return;
        }

        Logger.Info($"Entity '{Object.Host.name}' sends animation: {clip.name}, {animationId}, {clip.wrapMode}, {flags}, {frame}");
        _netClient.UpdateManager.UpdateEntityAnimation(
            Id,
            Scene,
            animationId,
            (byte) ((byte) clip.wrapMode | flags),
            (byte) Mathf.Clamp(frame, 0, byte.MaxValue)
        );
    }

    /// <summary>
    /// Sends it when the animation of the host object stops or continues without a new clip, for example when the game
    /// stops or pauses it on a frame. A clip that played once and ended on its last frame does the same for others.
    /// </summary>
    private void CheckAnimationFrozen() {
        var animator = _animator.Host;
        if (animator == null || animator.CurrentClip == null) {
            return;
        }

        var frozen = !animator.Playing || animator.Paused;
        if (frozen == _lastAnimationFrozen) {
            return;
        }

        _lastAnimationFrozen = frozen;

        var clip = animator.CurrentClip;
        var frame = animator.CurrentFrame;
        if (frozen && !animator.Paused && clip.frames != null && frame >= clip.frames.Length - 1 &&
            clip.wrapMode is tk2dSpriteAnimationClip.WrapMode.Once or tk2dSpriteAnimationClip.WrapMode.Single) {
            return;
        }

        // Continuing is like starting the clip again from the frame it stood on
        SendAnimation(clip, frozen ? AnimationFrozenFlag : AnimationRestartFlag, frame);
    }
    
    /// <summary>
    /// Callback method for when the 'active' of the host game object is changed. Used to update whether the host
    /// game object should return to what active state after the scene host is determined.
    /// </summary>
    private void OnDoActivateGameObject(ActivateGameObject.orig_DoActivateGameObject orig, HutongGames.PlayMaker.Actions.ActivateGameObject self) {
        // If the game object in the action is not our host game object, we skip it
        if (self.Fsm.GetOwnerDefaultTarget(self.gameObject) != Object.Host || Object.Host == null) {
            orig(self);
            return;
        }
        
        if (_isSceneHostDetermined) {
            // While another player simulates the enemy, the room's own FSMs must not turn on our object. It would run its
            // FSM until it is turned off again, and what that does stays. For example, Grimm shows his bow then, and
            // nothing hides it again for a player who comes in during the fight
            if (_isControlled && self.activate.Value) {
                return;
            }

            orig(self);
            return;
        }
        
        Logger.Debug($"Entity '{Object.Host.name}' tried changing active of host object, while host is not determined yet, updating original active to: {self.activate.Value}");

        // Update the original active value to whatever this action will set
        // Also, we do not let this action execute any further since we do not want it to modify our host object
        // before the scene host is determined
        _originalIsActive = self.activate.Value;
    }

    /// <summary>
    /// Initializes the entity when the client user is the scene host.
    /// </summary>
    public void InitializeHost() {
        HideDetachedClientParts();

        // The game removes some objects when loading the room, for example a boss that was already defeated
        if (Object.Host == null) {
            if (Object.Client != null) {
                Object.Client.SetActive(false);
            }

            _lastIsActive = false;
            _netClient.UpdateManager.UpdateEntityIsActive(Id, Scene, false);

            SetNotControlled();
            _isSceneHostDetermined = true;

            StopWatchingActivation();
            MissedEvents.Remove(this);
            return;
        }

        Object.Host.SetActive(_originalIsActive);

        // Also update the last active variable to account for this potential change
        // Otherwise we might trigger the update sending of activity twice
        _lastIsActive = _hasParent ? Object.Host.activeSelf : Object.Host.activeInHierarchy;

        Logger.Info(
            $"Initializing entity '{Object.Host.name}' with active: {_originalIsActive}, sending active: {_lastIsActive}");

        _netClient.UpdateManager.UpdateEntityIsActive(Id, Scene, _lastIsActive);

        _isControlled = false;
        _isSceneHostDetermined = true;

        // A clip that already plays is not played again, so the others would only see a still image. This happens to an
        // object that the game takes from a pool in a later visit of the room: it plays its clip again when it is turned
        // on, before it is an entity (the fireballs of Grimm, which have no FSM to play their animation)
        var animator = _animator.Host;
        if (animator != null && animator.CurrentClip != null && animator.Playing && !animator.Paused) {
            SendAnimation(animator.CurrentClip, AnimationRestartFlag, animator.CurrentFrame);
        }

        foreach (var component in _components.Values) {
            component.IsControlled = false;
            component.InitializeHost();
        }
        
        // Stop watching the ActivateGameObject action for updating the active value of the host object
        StopWatchingActivation();

        MissedEvents.Remove(this);
        DeliverMissedEvents();
    }

    /// <summary>
    /// Send the scale, layer and depth of the host object once, for an entity that was spawned while we simulate the scene.
    /// Its copy is made on the other computers from what the copy of the spawning entity holds there, and an object that
    /// the game takes from a pool keeps the scale of its last use.
    /// </summary>
    public void SendInitialTransform() {
        if (Object.Host != null) {
            var scale = _hasParent ? Object.Host.transform.localScale : Object.Host.transform.lossyScale;
            _netClient.UpdateManager.UpdateEntityScale(Id, Scene, new EntityUpdate.ScaleData {
                origin = true,
                x = true, y = true, z = true,
                xScale = scale.x, yScale = scale.y, zScale = scale.z
            });
            _lastScale = scale;
        }

        if (_components.TryGetValue(EntityComponentType.Transform, out var component)) {
            ((TransformComponent) component).SendInitial();
        }
    }

    /// <summary>
    /// Note an event that the FSMs of the host object did not get, because we hold the object back.
    /// </summary>
    /// <param name="fsmEvent">The event.</param>
    /// <param name="fsmName">The name of the FSM that it was for, or null if it was for all FSMs of the object.</param>
    public void NoteMissedEvent(FsmEvent fsmEvent, string fsmName) {
        // Without the mod, an object that is not active would not have gotten it either
        if (_isSceneHostDetermined || !_originalIsActive || _missedEvents.Count >= 32) {
            return;
        }

        foreach (var fsm in _fsms.Host) {
            if (string.IsNullOrEmpty(fsmName) || fsm.FsmName == fsmName) {
                Logger.Info($"Entity ({Id}, {Type}) missed event '{fsmEvent.Name}' for FSM '{fsm.FsmName}' while held back");
                _missedEvents.Add((fsm, fsmEvent.Name));
            }
        }
    }

    /// <summary>
    /// Note that the enemy was woken in our game while another player simulates it.
    /// </summary>
    public void NoteWake() => _wasWoken = _isControlled;

    /// <summary>
    /// Wake the enemy after taking over, if it still sleeps although it was woken in our game. That happens if the other
    /// player leaves right at that moment: what controls the fight woke the enemy here while its object was turned off, and
    /// does not do it again. A Watcher Knight that sleeps for the rest of the fight can't be hit, so the gates stay closed.
    /// </summary>
    public void WakeAsHost() {
        if (!_wasWoken) {
            return;
        }

        _wasWoken = false;
        for (var i = 0; i < _fsms.Host.Count; i++) {
            var fsm = _fsms.Host[i];
            var state = fsm ? fsm.GetState(_fsmSnapshots[i].CurrentState) ?? fsm.Fsm.ActiveState : null;
            if (state != null && state.Transitions.Any(transition => transition.EventName == MissedEvents.WakeEvent)) {
                _missedEvents.Add((fsm, MissedEvents.WakeEvent));
            }
        }

        DeliverMissedEvents();
    }

    /// <summary>
    /// Give the FSMs of the host object the events that they missed while it was held back. The FSMs start again when
    /// the object is enabled, so each event is given once the FSM is in a state that reacts to it, as it would have been.
    /// </summary>
    private void DeliverMissedEvents() {
        if (_missedEvents.Count == 0) {
            return;
        }

        if (Object.Host == null || !Object.Host.activeInHierarchy) {
            _missedEvents.Clear();
            return;
        }

        MonoBehaviourUtil.Instance.StartCoroutine(Deliver());
        return;

        IEnumerator Deliver() {
            var end = Time.realtimeSinceStartup + 3f;
            while (_missedEvents.Count > 0 && Time.realtimeSinceStartup < end && Object.Host != null && !_isControlled) {
                for (var i = 0; i < _missedEvents.Count; i++) {
                    var (fsm, eventName) = _missedEvents[i];
                    if (fsm == null || !fsm.enabled || !fsm.Fsm.Active) {
                        continue;
                    }

                    if (!fsm.Fsm.ActiveState.Transitions.Any(t => t.EventName == eventName) &&
                        !fsm.FsmGlobalTransitions.Any(t => t.EventName == eventName)) {
                        continue;
                    }

                    Logger.Info($"Entity ({Id}, {Type}) gets missed event '{eventName}' in FSM '{fsm.FsmName}', state '{fsm.ActiveStateName}'");
                    _missedEvents.RemoveAt(i--);
                    fsm.SendEvent(eventName);
                }

                yield return null;
            }

            _missedEvents.Clear();
        }
    }

    /// <summary>
    /// Mark the entity and its components as simulated by the local player.
    /// </summary>
    private void SetNotControlled() {
        _isControlled = false;

        foreach (var component in _components.Values) {
            component.IsControlled = false;
        }
    }

    /// <summary>
    /// Turn off the parts that the initialization took out of the client object, because the host object is used now.
    /// Otherwise they stay in the room, such as a glow of the beam of the Crystal Guardian that never goes away.
    /// </summary>
    private void HideDetachedClientParts() {
        foreach (var part in _detachedClientParts) {
            if (part != null) {
                part.SetActive(false);
            }
        }
    }

    /// <summary>
    /// Initializes the entity when the client user is a scene client. Only sets a variable to indicate the scene
    /// host has been determined.
    /// </summary>
    public void InitializeClient() {
        _isSceneHostDetermined = true;
        
        // The other player's game gets the room's events itself (the hook for the active value of the host object stays,
        // so the room's FSMs can't turn on an object another player simulates)
        MissedEvents.Remove(this);
        MissedEvents.AddSleeping(this);
        _missedEvents.Clear();
    }

    /// <summary>
    /// Makes the entity a host entity if the client user became the scene host. This doesn't restore its FSMs yet, see
    /// <see cref="RestoreFsms"/> and <see cref="ContinueAsHost"/>.
    /// </summary>
    public void MakeHost() {
        Logger.Info($"Making entity ({Id}, {Type}) a host entity");

        _isReadyToRestore = false;
        _isEnteringDream = false;

        // From now on the FSMs of the host object do this
        StopActionsInState();
        HideDetachedClientParts();

        // If the client object is null, we don't have to care about doing anything for the host object anymore
        if (Object.Client == null) {
            if (Object.Host != null) {
                Object.Host.SetActive(false);
            }
            
            SetNotControlled();

            Logger.Debug("  Client object null, disabling host object and returning");
            return;
        }

        // If the game removed the host object, there is nothing to simulate
        if (Object.Host == null) {
            Object.Client.SetActive(false);
            SetNotControlled();

            Logger.Debug("  Host object null, disabling client object and returning");
            return;
        }

        if (_hasParent) {
            Logger.Debug("  Entity has parent, only setting local transform");

            Object.Host.transform.localPosition = _lastPosition = Object.Client.transform.localPosition;
            Object.Host.transform.localScale = _lastScale = Object.Client.transform.localScale;
        } else {
            Logger.Debug("  Entity has no parent, calculating transform");

            var clientPos = Object.Client.transform.localPosition;
            var parentPos = Vector3.zero;
            if (Object.Host.transform.parent != null) {
                parentPos = Object.Host.transform.parent.position;
            }
        
            var newPosX = clientPos.x - parentPos.x;
            var newPosY = clientPos.y - parentPos.y;
            var newPosZ = clientPos.z - parentPos.z;
        
            Object.Host.transform.localPosition = _lastPosition = new Vector3(newPosX, newPosY, newPosZ);
            
            // Since the scale of the client object is the entire scale we have and the host object scale can be in a
            // hierarchy, we need to calculate what the new local scale of the host will be to match the client scale
            var clientScale = Object.Client.transform.localScale;
            var hostLocalScale = Object.Host.transform.localScale;
            var hostLossyScale = Object.Host.transform.lossyScale;
            
            var newScaleX = hostLocalScale.x == 0 || hostLossyScale.x == 0
                ? 0f
                : clientScale.x / (hostLossyScale.x / hostLocalScale.x);
            var newScaleY = hostLocalScale.y == 0 || hostLossyScale.y == 0
                ? 0f
                : clientScale.y / (hostLossyScale.y / hostLocalScale.y);
            var newScaleZ = hostLocalScale.z == 0 || hostLossyScale.z == 0
                ? 0f
                : clientScale.z / (hostLossyScale.z / hostLocalScale.z);
        
            Object.Host.transform.localScale = _lastScale = new Vector3(newScaleX, newScaleY, newScaleZ);
        }

        // Make sure that the sprite animator doesn't play the default clip after enabling the object
        if (_animator.Host != null) {
            _animator.Host.playAutomatically = false;
        }

        var interpolation = Object.Client.GetComponent<PositionInterpolation>();
        var velocity = interpolation != null ? interpolation.Velocity : Vector3.zero;

        // The angle changes at once, but the position follows a bit later. An enemy that climbs around a corner would be
        // turned to a wall that it did not reach yet
        if (interpolation != null && Object.Host.GetComponent<Climber>()) {
            Object.Client.transform.localPosition = interpolation.Target;
        }

        var clientActive = Object.Client.activeSelf;

        // Camera areas can be in a group that is only activated later in the fight
        var parent = Object.Host.transform.parent;
        if (Type == EntityType.CameraLockArea && !clientActive && parent && !parent.gameObject.activeInHierarchy) {
            clientActive = _originalIsActive;
        } else if (Type == EntityType.CameraLockArea && clientActive && parent && !parent.gameObject.activeSelf &&
                   parent.Cast<Transform>().All(child => child.GetComponent<CameraLockArea>())) {
            // The player who simulated the room until now got that far, but the group of these areas is only activated by
            // the boss
            parent.gameObject.SetActive(true);
        }

        _isEnteringDream = KeepPartsTakingPlayerAway();
        Object.Client.SetActive(false);
        Object.Host.SetActive(clientActive);

        Logger.Debug($"  Set Active of host object to: {clientActive}, disabling client object");

        // We need to set the isKinematic property of rigid bodies to ensure physics work again after enabling
        // the host object. In Hornet 1 this is necessary because another state sets this property normally in the
        // fight. See the "Wake" or "Refight Ready" state of the "Control" FSM on Hornet 1.
        // For the Mantis Lord and City Elevator entity, this should never be disabled, since they are always kinematic.
        // It stays for others as long as it was for the previous player. The Hive Knight waits above the arena without a
        // collider, so he would fall through the floor before the fight starts.
        var rigidBody = Object.Host.GetComponent<Rigidbody2D>();
        if (rigidBody != null && Type != EntityType.MantisLord && Type != EntityType.CityElevator) {
            if (_components.TryGetValue(EntityComponentType.Transform, out var transform) &&
                ((TransformComponent) transform).IsKinematic) {
                Logger.Debug("  Rigidbody stays kinematic, like it was for the previous player");
                rigidBody.isKinematic = true;
            } else if (!IsMatoWaiting()) {
                Logger.Debug("  Resetting isKinematic of Rigidbody to ensure physics work for host object");
                rigidBody.isKinematic = false;
            }

            // Let it keep moving, because some states only set the velocity when they start
            rigidBody.velocity = velocity;
        }

        _lastIsActive = _hasParent ? Object.Host.activeSelf : Object.Host.activeInHierarchy;
        
        _isControlled = false;

        foreach (var component in _components.Values) {
            component.IsControlled = false;
        }

        if (_animator.Client != null && _animator.Host != null) {
            var currentClip = _animator.Client.CurrentClip;
            if (currentClip != null) {
                var clientAnimation = currentClip.name;
                var frame = _animator.Client.CurrentFrame;
                var frozen = !_animator.Client.Playing || _animator.Client.Paused;
            
                Logger.Debug($"  Animator and current clip present, updating animation: {clientAnimation}, {frame}, {frozen}");
            
                // Continue on the same frame, so the pose doesn't change for anyone
                _animator.Host.PlayFromFrame(clientAnimation, frame);
                if (frozen) {
                    _animator.Host.Stop();
                }

                // Playing it again told the others that it plays, so the next check sends that it stands still
                _lastAnimationFrozen = false;
            }
        }

        if (_components.TryGetValue(EntityComponentType.ChildAnimation, out var childAnimation)) {
            ((ChildAnimationComponent) childAnimation).TakeOver();
        }

        RestartWalking();

        // Force initialize the host FSMs, since they might have been disabled before initializing
        foreach (var fsm in _fsms.Host) {
            EntityInitializer.InitializeFsm(fsm, true);
        }

        foreach (var component in _components.Values) {
            component.RestoreAfterTakeOver();
        }

        SetUpWeapons();

        _isReadyToRestore = true;
    }

    /// <summary>
    /// Finishes what the weapons that a boss throws do once when they become active: they leave the object of the boss and turn
    /// themselves off. If the boss turned them off before that, it only happened after the first throw. The needle of Hornet
    /// was gone right away then, and she waited for it forever.
    /// </summary>
    private void SetUpWeapons() {
        if (!Object.Host.activeInHierarchy) {
            return;
        }

        foreach (var fsm in Object.Host.GetComponentsInChildren<PlayMakerFSM>(true)) {
            var weapon = fsm.transform.parent;
            if (fsm.FsmName != "Setup and Follow" || !weapon || weapon == Object.Host.transform ||
                fsm.GetState("Setup") == null || fsm.GetState("Deparent") == null) {
                continue;
            }

            Logger.Debug($"  Setting up weapon: {weapon.name}");

            weapon.gameObject.SetActive(true);
            if (!fsm.Fsm.Started) {
                fsm.Fsm.Start();
            }

            if (fsm.ActiveStateName is null or "" or "Pause") {
                fsm.SetState("Setup");
            }
        }
    }

    /// <summary>
    /// Hornet waits until her needle comes back, but the needle that the previous player saw isn't there for us.
    /// </summary>
    private IEnumerator CatchNeedle(PlayMakerFSM fsm) {
        yield return new WaitForSeconds(0.5f);

        if (fsm && !_isControlled && fsm.ActiveStateName == "Thrown") {
            fsm.SendEvent("NEEDLE RETURN");
        }
    }

    /// <summary>
    /// Puts the FSMs of an entity that we took over where the previous player left them, but doesn't let them go on yet. This
    /// comes after MakeHost was called for all entities, because an FSM starts over when its object is turned on, and that
    /// object can be part of the object of another entity. For example, Oro and Mato are part of a group.
    /// </summary>
    public void RestoreFsms() {
        _fsmsToContinue.Clear();

        if (!_isReadyToRestore) {
            return;
        }

        Logger.Debug($"Restoring FSMs of entity ({Id}, {Type}) from snapshots");

        for (var fsmIndex = 0; fsmIndex < _fsms.Host.Count; fsmIndex++) {
            var fsm = _fsms.Host[fsmIndex];

            Logger.Debug($"    Restoring FSM: {fsm.Fsm.Name}");

            var snapshot = _fsmSnapshots[fsmIndex];

            for (var i = 0; i < snapshot.Floats.Length; i++) {
                fsm.FsmVariables.FloatVariables[i].Value = snapshot.Floats[i];
            }
            for (var i = 0; i < snapshot.Ints.Length; i++) {
                fsm.FsmVariables.IntVariables[i].Value = snapshot.Ints[i];
            }
            for (var i = 0; i < snapshot.Bools.Length; i++) {
                fsm.FsmVariables.BoolVariables[i].Value = snapshot.Bools[i];
            }
            for (var i = 0; i < snapshot.Strings.Length; i++) {
                fsm.FsmVariables.StringVariables[i].Value = snapshot.Strings[i];
            }
            for (var i = 0; i < snapshot.Vector2s.Length; i++) {
                fsm.FsmVariables.Vector2Variables[i].Value = snapshot.Vector2s[i];
            }
            for (var i = 0; i < snapshot.Vector3s.Length; i++) {
                fsm.FsmVariables.Vector3Variables[i].Value = snapshot.Vector3s[i];
            }

            var state = fsm.GetState(snapshot.CurrentState);
            if (state == null) {
                Logger.Debug("  Not setting FSM state, because current state is empty");
                continue;
            }

            PutInState(fsm, state);
            _fsmsToContinue.Add((fsm, state, fsm.isActiveAndEnabled));
        }
    }

    /// <summary>
    /// Put an FSM into a state without doing anything of that state yet.
    /// </summary>
    private static void PutInState(PlayMakerFSM fsm, FsmState state) {
        var isEntered = ReflectionHelper.GetField<HutongGames.PlayMaker.Fsm, bool>(fsm.Fsm, "activeStateEntered");
        if (isEntered && fsm.Fsm.ActiveState is { } oldState) {
            ReflectionHelper.CallMethod(fsm.Fsm, "ExitState", oldState);
        }

        ReflectionHelper.SetField(fsm.Fsm, "activeState", state);
        ReflectionHelper.SetField(fsm.Fsm, "activeStateName", state.Name);
        ReflectionHelper.SetField(fsm.Fsm, "activeStateEntered", false);
    }

    /// <summary>
    /// Take the host object out of an object that let go of it for the previous player and is turned off since. The Mantis
    /// Petras in the arenas are summoned like that: in our game they would stay turned off together with what summoned them,
    /// so nobody could beat the wave. The body of a boss is in the boss until it dies: the bodies of Dung Defender and Broken
    /// Vessel end their room in Godhome, so if the player who simulated them left in that moment, it never ended.
    /// This has to be called when all entities are host entities, because until then their objects are turned off anyway.
    /// </summary>
    public void LeaveParent() {
        if (_isControlled || Object.Host == null || !Object.Host.activeSelf || Object.Host.activeInHierarchy) {
            return;
        }

        for (var parent = Object.Host.transform.parent; parent; parent = parent.parent) {
            if (parent.gameObject.activeSelf) {
                continue;
            }

            var letsGo = parent.GetComponents<PlayMakerFSM>().Any(fsm => fsm.FsmStates.Any(state =>
                state.Actions.OfType<HutongGames.PlayMaker.Actions.SetParent>().Any(action => action.Enabled && action.parent?.Value == null &&
                    state.Actions.OfType<HutongGames.PlayMaker.Actions.ActivateGameObject>().Any(activate => !activate.activate.Value))
            ));
            var deathEffects = parent.GetComponent<EnemyDeathEffects>();
            var isBody = deathEffects &&
                         ReflectionHelper.GetField<EnemyDeathEffects, GameObject>(deathEffects, "corpse") == Object.Host;

            if (letsGo || isBody) {
                Logger.Info($"Entity ({Id}, {Type}) leaves '{parent.name}', which let go of it");
                Object.Host.transform.SetParent(null, true);
            }

            return;
        }
    }

    /// <summary>
    /// Go on with the FSMs of the objects that hold this entity, also if the entity itself is already dead.
    /// </summary>
    public void TakeOverParentFsms() {
        if (_components.TryGetValue(EntityComponentType.ParentFsm, out var parentFsm)) {
            ((ParentFsmComponent) parentFsm).TakeOver();
        }
    }

    /// <summary>
    /// Lets the FSMs of an entity that we took over go on. This comes after RestoreFsms was called for all entities. An FSM can
    /// leave its state right away, for example that of the Radiance, who waits for a player to reach the top of the climb
    /// where we already are. It tells other FSMs about it, and those have to be in the state where they wait for that.
    /// </summary>
    public void ContinueAsHost() {
        if (!_isReadyToRestore) {
            return;
        }

        _isReadyToRestore = false;

        var fsms = _fsmsToContinue.ToList();
        _fsmsToContinue.Clear();

        foreach (var (fsm, state, wasActive) in fsms) {
            if (!fsm) {
                continue;
            }

            // Another FSM turned its object on or off, so the game starts it itself, now or when the object is on again
            if (fsm.Fsm.ActiveState != state || !wasActive && fsm.isActiveAndEnabled) {
                Logger.Debug($"  FSM of entity ({Id}, {Type}) was turned on or off: {fsm.Fsm.Name}, {fsm.ActiveStateName}");
                continue;
            }

            // Another FSM already made it go on
            if (ReflectionHelper.GetField<HutongGames.PlayMaker.Fsm, bool>(fsm.Fsm, "activeStateEntered")) {
                Logger.Debug($"  FSM of entity ({Id}, {Type}) went on by itself: {fsm.Fsm.Name}, {fsm.ActiveStateName}");
                continue;
            }

            // Before setting the state, we replace the actions of the to-be state to only include the ones that
            // should be executed again (including actions with "everyFrame" on true or that continuously check
            // collisions for example).
            Logger.Debug($"  Setting FSM state of entity ({Id}, {Type}): {fsm.Fsm.Name}, {state.Name}");

            var oldActions = state.Actions;
            var newActions = oldActions.Where(ActionRegistry.IsActionContinuous).ToArray();

            Logger.Debug($"  Only using actions: {string.Join(", ", newActions.Select(a => a.GetType().ToString()))}");

            // Replace the actions, set the state and reset the actions again
            state.Actions = newActions;
            _restoringState = state;
            _restoringActions = oldActions;
            FsmActionHooks.AddTakenOver(fsm.Fsm);
            try {
                fsm.SetState(state.Name);
            } catch (Exception e) {
                // The other FSMs of the entity still have to go on
                Logger.Error($"Could not continue FSM '{fsm.Fsm.Name}' of entity ({Id}, {Type}) in state '{state.Name}':\n{e}");
            } finally {
                _restoringState = null;
                state.Actions = oldActions;
            }
        }

        if (Type == EntityType.HollowKnight) {
            RestoreHornetHold();
        }

        if (Type == EntityType.Hornet) {
            foreach (var fsm in _fsms.Host.Where(fsm => fsm.ActiveStateName is "Throw" or "Thrown")) {
                MonoBehaviourUtil.Instance.StartCoroutine(CatchNeedle(fsm));
            }
        }

        if (Type == EntityType.HollowKnight && !_isEnteringDream) {
            MonoBehaviourUtil.Instance.StartCoroutine(ContinueAfterDreamEntry());
        }

        if (Type == EntityType.Sly) {
            RestoreNail();
        }

        if (Type is EntityType.ColosseumCageSmall or EntityType.ColosseumCageLarge or EntityType.ColosseumCageZote) {
            JoinArena();
        }
    }

    /// <summary>
    /// When we take over a cage of the Colosseum, tells the arena about the enemy in it. The cage does that when the room
    /// loads, which it never did for us. The arena did not count the death of these enemies, so the wave never ended.
    /// </summary>
    private void JoinArena() {
        var arena = GameObject.FindGameObjectsWithTag("Colosseum Manager")
            .FirstOrDefault(manager => !IsClientObject(manager));
        if (!arena || Object.Host == null) {
            return;
        }

        var wave = arena.GetComponents<PlayMakerFSM>().FirstOrDefault(fsm => fsm.FsmName == "Battle Control");

        foreach (var fsm in _fsms.Host) {
            foreach (var variable in fsm.FsmVariables.GameObjectVariables) {
                if (variable.Value && GetHostObject(variable.Value) == arena) {
                    variable.Value = arena;
                }
            }

            // The bottles with a Grub Mimic only exist for the player who simulates the arena, so if the cage of this wave
            // already let go of one, it has to be there for us now
            var content = fsm.FsmVariables.FindFsmGameObject("Enemy")?.Value;
            if (content && content.name.StartsWith("Grub Mimic Bottle") && !content.activeSelf && wave &&
                Object.Host.transform.parent && Object.Host.transform.parent.name == wave.ActiveStateName &&
                fsm.ActiveStateName is ("Pause" or "End" or "End 2")) {
                content.SetActive(true);
            }

            foreach (var action in fsm.FsmStates.SelectMany(state => state.Actions)) {
                var target = action switch {
                    SetBattleScene { Enabled: true } setArena => fsm.Fsm.GetOwnerDefaultTarget(setArena.target),
                    SetGeoDrop { Enabled: true } setGeo => fsm.Fsm.GetOwnerDefaultTarget(setGeo.target),
                    _ => null
                };
                var enemy = target ? target.GetComponent<HealthManager>() : null;
                if (!enemy) {
                    continue;
                }

                if (action is SetBattleScene) {
                    enemy.SetBattleScene(arena);
                } else if (action is SetGeoDrop geo) {
                    enemy.SetGeoSmall(geo.smallGeo.Value);
                    enemy.SetGeoMedium(geo.mediumGeo.Value);
                    enemy.SetGeoLarge(geo.largeGeo.Value);
                }
            }
        }
    }

    /// <summary>
    /// The states of Sly from when he loses his nail in a stun until he goes to get it.
    /// </summary>
    private static readonly string[] StunNailStates = ["Launch Nail", "Stun Air", "Stun Wait", "Stun", "Stun Leave"];

    /// <summary>
    /// The states of Sly from when he loses his nail at the end of his first phase until it falls down again.
    /// </summary>
    private static readonly string[] DeathNailStates =
        ["Launch Nail 3", "Death Launch 2", "Death Air 2", "Death Land 2", "Death Away", "Catch Pause", "Nail Fall"];

    /// <summary>
    /// When we take over Sly while he is without his nail, throws it for him. It is an object of the room that only the
    /// previous player had. He waits for it, invisible and out of the room, so he never came back and the fight never ended.
    /// </summary>
    private void RestoreNail() {
        foreach (var fsm in _fsms.Host) {
            if (!fsm || fsm.FsmName != "Control") {
                continue;
            }

            var state = fsm.ActiveStateName;
            if (state == "Grabbing" || StunNailStates.Contains(state)) {
                MonoBehaviourUtil.Instance.StartCoroutine(Grab(fsm));
            }

            if (state is "Air Catch" or "Air Roar") {
                MonoBehaviourUtil.Instance.StartCoroutine(StayInAir(fsm));
                continue;
            }

            var isStunned = StunNailStates.Contains(state);
            if (!isStunned && !DeathNailStates.Contains(state)) {
                continue;
            }

            var nail = fsm.FsmVariables.FindFsmGameObject(isStunned ? "Stun Nail" : "Death Nail")?.Value;
            if (!nail) {
                Logger.Warn($"Could not find the nail of Sly in state '{state}'");
                continue;
            }

            Logger.Info($"Sly is without his nail in state '{state}', throwing '{nail.name}'");
            nail.SetActive(true);

            // The start of this state lets it fall
            var body = nail.GetComponent<Rigidbody2D>();
            if (state == "Nail Fall" && body) {
                nail.transform.position = new Vector3(46.95f, 55.8f, nail.transform.position.z);
                body.velocity = new Vector3(0f, -40f);
            }
        }

        return;

        // When he takes his nail, it tells him that he has it. It doesn't if it was not on the ground yet when he took it
        IEnumerator Grab(PlayMakerFSM fsm) {
            var grabbing = 0f;
            while (fsm && !_isControlled && (fsm.ActiveStateName == "Grabbing" || StunNailStates.Contains(fsm.ActiveStateName))) {
                grabbing = fsm.ActiveStateName == "Grabbing" ? grabbing + Time.deltaTime : 0f;
                if (grabbing > 1f) {
                    Logger.Info("Sly has his nail again");
                    var nail = fsm.FsmVariables.FindFsmGameObject("Stun Nail")?.Value;
                    if (nail) {
                        nail.SetActive(false);
                    }

                    fsm.SendEvent("GRABBED");
                    yield break;
                }

                yield return null;
            }
        }

        // He fell out of the room without his nail, and catches it in the air. Only the start of that stops him there
        IEnumerator StayInAir(PlayMakerFSM fsm) {
            var body = Object.Host.GetComponent<Rigidbody2D>();
            while (fsm && body && !_isControlled && fsm.ActiveStateName is "Air Catch" or "Air Roar") {
                body.gravityScale = 0f;
                body.velocity = Vector3.zero;
                body.transform.position = new Vector3(46.95f, 11.32f, body.transform.position.z);

                yield return null;
            }
        }
    }

    /// <summary>
    /// Whether this is Mato before he landed in the fight against him and Oro. Until then he has to stay kinematic: he only
    /// fights when he fell a bit into the floor, and otherwise he would stop on top of it.
    /// </summary>
    private bool IsMatoWaiting() {
        if (Type != EntityType.Mato) {
            return false;
        }

        var index = _fsms.Host.FindIndex(fsm => fsm.Fsm.Name == "nailmaster");
        if (index == -1) {
            return false;
        }

        return _fsmSnapshots[index].CurrentState is null or "" or "Init" or "Entry Wait" or "Entry Dir" or "Pos L" or "Pos R"
            or "Entry Fall";
    }

    /// <summary>
    /// Makes enemies that walk along walls and floors walk again. The game only starts this once, and it stops for good when
    /// the object is disabled, which is the case while another player simulates the enemy.
    /// </summary>
    private void RestartWalking() {
        MonoBehaviour walker = Object.Host.GetComponent<Crawler>();
        if (!walker) {
            walker = Object.Host.GetComponent<Climber>();
        }

        if (!walker) {
            return;
        }

        AlignClimber(walker as Climber);
        MonoBehaviourUtil.Instance.StartCoroutine(Restart());
        return;

        IEnumerator Restart() {
            // If the object was never enabled before, the game starts it in the next frame
            yield return null;
            yield return null;

            if (!walker || !walker.isActiveAndEnabled || _isControlled) {
                yield break;
            }

            // It can have started to turn at a corner in the meantime
            walker.StopAllCoroutines();
            AlignClimber(walker as Climber);
            walker.GetType()
                .GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)?
                .Invoke(walker, null);
        }
    }

    /// <summary>
    /// Turn an enemy that climbs around walls, such as a Tiktik, to the wall that it is on. It turns by 90 degrees at each
    /// corner, starting from the angle that it has. If we took it over in the middle of such a turn, it kept a crooked angle
    /// for good, came off the wall and circled on the spot.
    /// </summary>
    private static void AlignClimber(Climber climber) {
        if (!climber) {
            return;
        }

        var transform = climber.transform;
        var angle = transform.eulerAngles.z;
        var nearest = Mathf.Round(angle / 90f) * 90f;

        // In a turn there are two walls it can be on, and the wall it comes from can end right here
        var next = angle > nearest ? 90f : -90f;
        foreach (var turn in new[] { 0f, next, -next, 180f }) {
            var rotation = Quaternion.Euler(0f, 0f, nearest + turn);
            var up = rotation * Vector3.up;

            // Exactly at a corner there is only a wall on one side of it
            foreach (var side in new[] { 0f, 0.1f, -0.1f, 0.3f, -0.3f }) {
                var hit = Physics2D.Raycast(
                    transform.position + up * 0.5f + rotation * Vector3.right * side,
                    -up,
                    0.8f,
                    1 << 8
                );
                // Without a distance the ray started inside a wall
                if (!hit.collider || hit.distance < 0.05f) {
                    continue;
                }

                transform.rotation = rotation;
                transform.position = new Vector3(hit.point.x, hit.point.y, transform.position.z);
                return;
            }
        }

        transform.rotation = Quaternion.Euler(0f, 0f, nearest);
    }

    /// <summary>
    /// Updates the position of the client entity.
    /// </summary>
    /// <param name="position">The new position.</param>
    public void UpdatePosition(Vector2 position) {
        if (Object.Client == null || Object.Host == null) {
            Logger.Warn($"Cannot update position for entity ({Id}, {Type}), client or host object is null");
            return;
        }
        
        var unityPos = new Vector3(
            position.X, 
            position.Y,
            _hasParent ? Object.Host.transform.localPosition.z : Object.Host.transform.position.z
        );

        var positionInterpolation = Object.Client.GetComponent<PositionInterpolation>();
        if (positionInterpolation == null) {
            return;
        }

        positionInterpolation.SetNewPosition(unityPos);
    }

    /// <summary>
    /// Updates the scale of the client entity.
    /// </summary>
    /// <param name="scale">The new scale data.</param>
    public void UpdateScale(EntityUpdate.ScaleData scale) {
        if (Object.Client == null) {
            Logger.Warn($"Cannot update scale for entity ({Id}, {Type}), client object is null");
            return;
        }
        
        var transform = Object.Client.transform;
        var localScale = transform.localScale;
        
        if (scale.x) {
            if (scale.xFlipped) {
                var currentScaleX = localScale.x;

                if (currentScaleX > 0 != scale.xPos) {
                    currentScaleX *= -1;

                    localScale.x = currentScaleX;
                }
            } else {
                localScale.x = scale.xScale;
            }
        }
        
        if (scale.y) {
            if (scale.yFlipped) {
                var currentScaleY = localScale.y;

                if (currentScaleY > 0 != scale.yPos) {
                    currentScaleY *= -1;

                    localScale.y = currentScaleY;
                }
            } else {
                localScale.y = scale.yScale;
            }
        }

        if (scale.z) {
            if (scale.zFlipped) {
                var currentScaleZ = localScale.z;

                if (currentScaleZ > 0 != scale.zPos) {
                    currentScaleZ *= -1;

                    localScale.z = currentScaleZ;
                }
            } else {
                localScale.z = scale.zScale;
            }
        }

        transform.localScale = _clientScale = localScale;
    }

    /// <summary>
    /// Updates the animation of the client entity.
    /// </summary>
    /// <param name="animationId">The ID of the animation.</param>
    /// <param name="wrapModeAndFlags">The wrap mode of the animation clip, with flags for how it plays.</param>
    /// <param name="frame">The frame that the animation started or stopped on.</param>
    /// <param name="alreadyInSceneUpdate">Whether this update is when entering a new scene.</param>
    public void UpdateAnimation(
        byte animationId, 
        byte wrapModeAndFlags,
        byte frame,
        bool alreadyInSceneUpdate
    ) {
        var wrapMode = (tk2dSpriteAnimationClip.WrapMode) (wrapModeAndFlags & AnimationWrapModeMask);
        if (_animator.Client == null) {
            Logger.Warn($"Entity '{Object.Client.name}' received animation while client animator does not exist");
            return;
        }

        if (!_animationClipNameIds.TryGetValue(animationId, out var clipName)) {
            Logger.Warn($"Entity '{Object.Client.name}' received unknown animation ID: {animationId}");
            return;
        }

        Logger.Info($"Entity '{Object.Client.name}' received animation: {animationId}, {clipName}, {wrapMode}");

        // All paths lead to calling the Play method of the sprite animator that is hooked, so we allow the call
        // through the hook
        _allowClientAnimation = true;

        var clip = _animator.Client.GetClipByName(clipName);
        var lastFrame = clip != null && clip.frames != null ? System.Math.Max(clip.frames.Length - 1, 0) : 0;

        if ((wrapModeAndFlags & AnimationFrozenFlag) != 0) {
            // The game stopped the animation on this frame
            _animator.Client.PlayFromFrame(clipName, System.Math.Min(frame, lastFrame));
            _animator.Client.Stop();
            return;
        }

        if (alreadyInSceneUpdate) {
            // Since this is an animation update from an entity that was already present in a scene,
            // we need to determine where to start playing this specific animation
            LateUpdateAnimation(_animator.Client, clipName, wrapMode);

            // Clips with another wrap mode simply play
            if (_allowClientAnimation) {
                _animator.Client.Play(clipName);
            }

            return;
        }

        if ((wrapModeAndFlags & AnimationRestartFlag) != 0) {
            // Start again, and from the same frame, also if the clip was already playing
            _animator.Client.PlayFromFrame(clipName, System.Math.Min(frame, lastFrame));
            return;
        }

        // Otherwise, default to just playing the clip
        _animator.Client.Play(clipName);
    }

    /// <summary>
    /// Update the animation for the given animator with the given clip name and wrap mode. This assumes that we need
    /// to replicate animation behaviour for a late update.
    /// </summary>
    /// <param name="animator">The sprite animator to update.</param>
    /// <param name="clipName">The name of the animation clip.</param>
    /// <param name="wrapMode">The wrap mode for the animation.</param>
    private void LateUpdateAnimation(
        tk2dSpriteAnimator animator, 
        string clipName, 
        tk2dSpriteAnimationClip.WrapMode wrapMode
    ) {
        if (wrapMode == tk2dSpriteAnimationClip.WrapMode.Loop) {
            animator.Play(clipName);
            return;
        }

        var clip = animator.GetClipByName(clipName);
        
        Logger.Debug($"Entity ({Id}, {Type}) LateUpdateAnimation: {clip.name}, {wrapMode}");

        if (wrapMode == tk2dSpriteAnimationClip.WrapMode.LoopSection) {
            // The clip loops in a specific section in the frames, so we start playing
            // it from the start of that section
            animator.PlayFromFrame(clipName, clip.loopStart);
            return;
        }

        if (wrapMode == tk2dSpriteAnimationClip.WrapMode.Once ||
            wrapMode == tk2dSpriteAnimationClip.WrapMode.Single) {
            // Since the clip was played once, it stops on the last frame,
            // so we emulate that by only "playing" the last frame of the clip
            var clipLength = clip.frames.Length;
            animator.PlayFromFrame(clipName, clipLength - 1);

            // Logger.Info(
            // $"  Played animation: {clipName}, {clipLength - 1} on {_animator.Client.name}, {_animator.Client.GetHashCode()}");
        }
    }

    /// <summary>
    /// Updates whether the game object for the client entity is active.
    /// </summary>
    /// <param name="active">The new value for active.</param>
    public void UpdateIsActive(bool active) {
        if (Object.Client != null) {
            Logger.Info($"Entity '{Object.Client.name}' received active: {active}");
            Object.Client.SetActive(active);
        } else {
            Logger.Warn($"Entity ({Id}, {Type}) could not update active, because client object is null");
        }
    }

    /// <summary>
    /// Updates generic data for the client entity.
    /// </summary>
    /// <param name="entityNetworkData">A list of data to update the client entity with.</param>
    /// <param name="alreadyInSceneUpdate">Whether this data is from an already in scene update.</param>
    public void UpdateData(List<EntityNetworkData> entityNetworkData, bool alreadyInSceneUpdate) {
        foreach (var data in entityNetworkData) {
            // An action from before we entered the room: only its sound, if that is still playing, or what it changed
            // that is still to be seen
            var age = data.Type == EntityComponentType.RecentFsm && data.Packet.Length >= 4
                ? data.Packet.ReadUShort() / 1000f
                : -1f;

            if (data.Type == EntityComponentType.Fsm || age >= 0f) {
                PlayMakerFSM fsm;
                byte fsmIndex = 0;
                byte stateIndex;
                byte actionIndex;

                if (_fsms.Client.Count > 1) {
                    // Do a check on the length of the data
                    if (data.Packet.Length < 3) {
                        continue;
                    }

                    fsmIndex = data.Packet.ReadByte();
                    fsm = _fsms.Client[fsmIndex];

                    stateIndex = data.Packet.ReadByte();
                    actionIndex = data.Packet.ReadByte();
                } else {
                    // Do a check on the length of the data
                    if (data.Packet.Length < 2) {
                        continue;
                    }

                    fsm = _fsms.Client[0];

                    stateIndex = data.Packet.ReadByte();
                    actionIndex = data.Packet.ReadByte();
                }

                var state = fsm.FsmStates[stateIndex];
                var action = state.Actions[actionIndex];
                
                Logger.Info($"Received entity network data for FSM: {fsm.Fsm.Name}, {state.Name}, {actionIndex} ({action.GetType()})");

                if (age >= 0f && !EntityFsmActions.IsSoundStillPlaying(action, age) &&
                    !EntityFsmActions.IsStillShown(
                        action,
                        fsmIndex < _fsmSnapshots.Count && _fsmSnapshots[fsmIndex].CurrentState == state.Name
                    )) {
                    continue;
                }

                EntityFsmActions.ApplyNetworkDataFromAction(data, action);

                continue;
            }

            if (_components.TryGetValue(data.Type, out var component)) {
                component.Update(data, alreadyInSceneUpdate);
            }
        }
    }

    /// <summary>
    /// The event that the place where a boss is dream nailed sends when it takes the player into the dream (the Hollow
    /// Knight, held by Hornet, for the Radiance).
    /// </summary>
    private const string DreamEntryEvent = "START DREAM ENTRY";

    /// <summary>
    /// The event of the Hollow Knight's dream entry for a hit of the dream nail.
    /// </summary>
    private const string NailHitEvent = "NAIL HIT";

    /// <summary>
    /// The state of the Hollow Knight's FSM in which Hornet starts to hold him, which also turns on his dream entry, and
    /// the state in which he breaks free of her.
    /// </summary>
    private const string HornetHoldState = "H Collapse";
    private const string BreakFreeState = "H StunOut";

    /// <summary>
    /// The state of the Hollow Knight's FSM while Hornet holds him, after <see cref="HornetHoldState"/>.
    /// </summary>
    private const string HornetHeldState = "H Collapsed";

    /// <summary>
    /// The scene host dream nailed the Hollow Knight, so the other players in the room go into the dream with them. Each
    /// player's own copy of his dream entry does it, with their own player. A player who can't follow now stays, and gets
    /// the knight back as their own game would have him when they take him over (see <see cref="ContinueAfterDreamEntry"/>).
    /// </summary>
    private void FollowIntoDream() {
        if (Type != EntityType.HollowKnight || !_isControlled || Object.Client == null) {
            return;
        }

        if (!CanFollowIntoDream()) {
            Logger.Info("The scene host entered the dream, but our player can't follow now");
            return;
        }

        foreach (Transform part in Object.Client.transform) {
            if (!ChildVisibilityComponent.TakesPlayerAway(part)) {
                continue;
            }

            foreach (var fsm in part.GetComponents<PlayMakerFSM>()) {
                if (IsDreamEntry(fsm)) {
                    MonoBehaviourUtil.Instance.StartCoroutine(Follow(fsm));
                }
            }
        }

        return;

        IEnumerator Follow(PlayMakerFSM fsm) {
            Logger.Info($"The scene host entered the dream from '{Object.Client.name}', following");

            // Our copy can still be off if we came in just now: the scene host's was on, or it could not have taken them.
            // Its FSM only starts in a later frame, so the hit waits until the FSM waits for it
            fsm.gameObject.SetActive(true);
            var end = Time.realtimeSinceStartup + 2f;
            while (fsm && Time.realtimeSinceStartup < end) {
                if (fsm.isActiveAndEnabled && fsm.Fsm.ActiveState != null &&
                    fsm.Fsm.ActiveState.Transitions.Any(t => t.EventName == NailHitEvent)) {
                    if (CanFollowIntoDream()) {
                        Logger.Info($"Dream nailing our own '{fsm.gameObject.name}' to follow the scene host");
                        fsm.SendEvent(NailHitEvent);
                    } else {
                        Logger.Info("Our player can't follow the scene host into the dream anymore");
                    }

                    yield break;
                }

                yield return null;
            }

            Logger.Warn($"Our '{(fsm ? fsm.gameObject.name : "dream entry")}' never waited for the dream nail, not following");
        }
    }

    /// <summary>
    /// Whether our own player can go into the dream now: alive, not respawning or changing scene already, and with Void
    /// Heart. Without it their own game never has Hornet hold the Hollow Knight, so it would not allow the dream.
    /// </summary>
    private static bool CanFollowIntoDream() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.instance;
        return hero && gameManager && gameManager.gameState == GlobalEnums.GameState.PLAYING &&
               !gameManager.IsInSceneTransition && !hero.cState.dead && !hero.cState.hazardDeath &&
               !hero.cState.hazardRespawning && !hero.cState.transitioning && HasVoidHeart();
    }

    /// <summary>
    /// Whether our own player has Void Heart, which the game checks before Hornet holds the Hollow Knight.
    /// </summary>
    private static bool HasVoidHeart() => global::PlayerData.instance.GetBool("gotShadeCharm");

    /// <summary>
    /// Whether the given state of the boss's FSM is the one that its dream entry sends it to when it takes the player into
    /// the dream ("Entering Dream" of the Hollow Knight, which waits for nothing while the player leaves).
    /// </summary>
    private static bool IsDreamEntryState(PlayMakerFSM fsm, string stateName) =>
        fsm.FsmGlobalTransitions.Any(t => t.EventName == DreamEntryEvent && t.ToState == stateName);

    /// <summary>
    /// Whether the given FSM of a part is a dream entry: it waits for a hit of the dream nail and then changes the scene.
    /// The body of the Hollow Knight changes the scene too, but is never hit like that.
    /// </summary>
    private static bool IsDreamEntry(PlayMakerFSM fsm) =>
        fsm.FsmStates.Any(state => state.Transitions.Any(t => t.EventName == NailHitEvent)) &&
        ChildVisibilityComponent.ChangesScene(fsm);

    /// <summary>
    /// Whether the given FSM of a part is the dream entry and was hit, so that it is taking our own player into the dream:
    /// it has left the state that waits for the dream nail.
    /// </summary>
    private static bool IsEnteringDream(PlayMakerFSM fsm) {
        var state = fsm.Fsm.ActiveState;
        return fsm.isActiveAndEnabled && state != null && state.Name != fsm.Fsm.StartState &&
               !state.Transitions.Any(t => t.EventName == NailHitEvent) && IsDreamEntry(fsm);
    }

    /// <summary>
    /// Takes the parts of our copy that are taking our own player to another scene right now out of it, so that they go on
    /// when the copy is turned off because we take over the entity. Otherwise our player would be left in the middle of it
    /// without control: the Hollow Knight's dream entry, once hit (or told to follow the scene host), waits a moment before
    /// the dream starts, and the scene host can leave in that time.
    /// </summary>
    /// <returns>Whether such a part was kept, so that our player is on the way into the dream.</returns>
    private bool KeepPartsTakingPlayerAway() {
        var kept = false;
        foreach (var part in Object.Client.transform.Cast<Transform>().ToList()) {
            if (!ChildVisibilityComponent.TakesPlayerAway(part) ||
                !part.GetComponents<PlayMakerFSM>().Any(IsEnteringDream)) {
                continue;
            }

            Logger.Info($"Part '{part.name}' of the client object takes our player into the dream, keeping it");
            part.SetParent(null, true);
            kept = true;
        }

        return kept;
    }

    /// <summary>
    /// When we take over the Hollow Knight while Hornet holds him, turns on the parts of our host object that the start of
    /// the hold turned on (see <see cref="HornetHoldState"/>), such as the collider that he lies on. The state that is
    /// restored does not do it again, and our host object was off when it happened. Without that collider he fell out of
    /// the room, out of reach of the dream nail, after the scene host left during the hold.
    /// </summary>
    private void RestoreHornetHold() {
        foreach (var fsm in _fsms.Host) {
            var start = fsm != null && fsm.ActiveStateName == HornetHeldState ? fsm.GetState(HornetHoldState) : null;
            if (start == null) {
                continue;
            }

            foreach (var action in start.Actions) {
                if (action is not HutongGames.PlayMaker.Actions.ActivateGameObject { Enabled: true } activate) {
                    continue;
                }

                var target = fsm.Fsm.GetOwnerDefaultTarget(activate.gameObject);
                var active = activate.activate.Value;
                if (target != null && target != Object.Host && target.activeSelf != active) {
                    Logger.Info($"Entity ({Id}, {Type}) is held by Hornet, turning '{target.name}' {(active ? "on" : "off")}");
                    target.SetActive(active);
                }
            }
        }
    }

    /// <summary>
    /// After the scene host went into the Radiance's dream, the Hollow Knight that we take over waits for nothing: he would
    /// stay in Hornet's hold forever, and our player, who did not follow (dead, changing scene, or without Void Heart), could
    /// not end the game. He goes on as he would in our own game without that dream nail. With Void Heart, Hornet holds him
    /// again: there is time to dream nail him, and otherwise he breaks free and the fight ends with his body (ending B).
    /// Without Void Heart he breaks free at once and the fight ends with his body (ending A). This waits until the FSMs have
    /// started, so that the one that counts his phases is in its state when he breaks free and tells it so.
    /// </summary>
    private IEnumerator ContinueAfterDreamEntry() {
        yield return null;
        yield return null;

        if (_isControlled || Object.Host == null) {
            yield break;
        }

        foreach (var fsm in _fsms.Host) {
            if (fsm == null || !IsDreamEntryState(fsm, fsm.ActiveStateName)) {
                continue;
            }

            var next = HasVoidHeart() ? HornetHoldState : BreakFreeState;
            if (fsm.GetState(next) == null) {
                Logger.Warn($"Entity ({Id}, {Type}) waits in '{fsm.ActiveStateName}' and has no state '{next}'");
                continue;
            }

            Logger.Info($"Entity ({Id}, {Type}) was left in '{fsm.ActiveStateName}', going on with '{next}'");
            fsm.SetState(next);
        }
    }

    /// <summary>
    /// Update the FSMs of the host entity to prepare for host transfer or disconnects.
    /// </summary>
    /// <param name="hostFsmData">Dictionary mapping FSM index to data.</param>
    public void UpdateHostFsmData(Dictionary<byte, EntityHostFsmData> hostFsmData) {
        foreach (var fsmPair in hostFsmData) {
            var fsmIndex = fsmPair.Key;
            var data = fsmPair.Value;

            if (_fsms.Host.Count <= fsmIndex) {
                Logger.Warn($"Tried to update host FSM data for unknown FSM index: {fsmIndex}");
                continue;
            }

            var hostFsm = _fsms.Host[fsmIndex];
            var snapshot = _fsmSnapshots[fsmIndex];

            if (data.Types.Contains(EntityHostFsmData.Type.State)) {
                var states = hostFsm.FsmStates;
                if (states.Length <= data.CurrentState) {
                    Logger.Warn($"Tried to update host FSM state for unknown state index: {data.CurrentState}");
                } else {
                    var stateName = states[data.CurrentState].Name;
                    
                    snapshot.CurrentState = stateName;
                    
                    // Also propagate this state change to the EntityFsmActions class with the client FSM for the
                    // same index
                    EntityFsmActions.RegisterStateChange(_fsms.Client[fsmIndex].Fsm, stateName);

                    if (IsDreamEntryState(hostFsm, stateName)) {
                        FollowIntoDream();
                    }
                }
            }

            var fsms = new[] { hostFsm, _fsms.Client[fsmIndex] };

            void CondUpdateVars<TFsm, TBase>(
                EntityHostFsmData.Type type,
                Dictionary<byte, TBase> dataDict,
                TFsm[] fsmVarArray,
                Action<byte, TFsm, TBase> setValueAction
            ) {
                if (data.Types.Contains(type)) {
                    foreach (var pair in dataDict) {
                        if (fsmVarArray.Length <= pair.Key) {
                            Logger.Warn($"Tried to update host FSM var ({typeof(TBase)}) for unknown index: {pair.Key}");
                        } else {
                            setValueAction.Invoke(pair.Key, fsmVarArray[pair.Key], pair.Value);
                        }
                    }
                }
            }

            foreach (var fsm in fsms) {
                CondUpdateVars(
                    EntityHostFsmData.Type.Floats,
                    data.Floats,
                    fsm.FsmVariables.FloatVariables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = value;
                        snapshot.Floats[index] = value;
                    }
                );
                CondUpdateVars(
                    EntityHostFsmData.Type.Ints,
                    data.Ints,
                    fsm.FsmVariables.IntVariables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = value;
                        snapshot.Ints[index] = value;
                    }
                );
                CondUpdateVars(
                    EntityHostFsmData.Type.Bools,
                    data.Bools,
                    fsm.FsmVariables.BoolVariables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = value;
                        snapshot.Bools[index] = value;
                    }
                );
                CondUpdateVars(
                    EntityHostFsmData.Type.Strings,
                    data.Strings,
                    fsm.FsmVariables.StringVariables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = value;
                        snapshot.Strings[index] = value;
                    }
                );
                CondUpdateVars(
                    EntityHostFsmData.Type.Vector2s,
                    data.Vec2s,
                    fsm.FsmVariables.Vector2Variables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = (UnityEngine.Vector2) value;
                        snapshot.Vector2s[index] = (UnityEngine.Vector2) value;
                    }
                );
                CondUpdateVars(
                    EntityHostFsmData.Type.Vector3s,
                    data.Vec3s,
                    fsm.FsmVariables.Vector3Variables,
                    (index, fsmVar, value) => {
                        fsmVar.Value = (Vector3) value;
                        snapshot.Vector3s[index] = (Vector3) value;
                    }
                );
            }
        }
    }

    /// <summary>
    /// Destroys the entity.
    /// </summary>
    public void Destroy() {
        MonoBehaviourUtil.Instance.OnLateUpdateEvent -= OnUpdate;
        if ((object) _animator.Host != null && AnimatorEntities.TryGetValue(_animator.Host, out var entity) && entity == this) {
            AnimatorEntities.Remove(_animator.Host);
        }

        if ((object) _animator.Client != null && AnimatorEntities.TryGetValue(_animator.Client, out entity) && entity == this) {
            AnimatorEntities.Remove(_animator.Client);
        }

        ClientObjects.Remove(Object.Client);
        StopWatchingActivation();
        MissedEvents.Remove(this);

        StopActionsInState();

        foreach (var component in _components.Values.Distinct()) {
            component.Destroy();
        }
    }

    /// <summary>
    /// Stop everything that the FSMs of the client object do for as long as they are in their current state.
    /// </summary>
    private void StopActionsInState() {
        foreach (var fsm in _fsms.Client) {
            EntityFsmActions.StopActionsInState(fsm.Fsm);
        }
    }

    /// <summary>
    /// Get the list of client FSMs.
    /// </summary>
    /// <returns>A list containing the client FSM instances.</returns>
    public List<PlayMakerFSM> GetClientFsms() {
        return _fsms.Client;
    }

    /// <summary>
    /// Get the list of host FSMs.
    /// </summary>
    /// <returns>A list containing the host FSM instances.</returns>
    public List<PlayMakerFSM> GetHostFsms() {
        return _fsms.Host;
    }
}
