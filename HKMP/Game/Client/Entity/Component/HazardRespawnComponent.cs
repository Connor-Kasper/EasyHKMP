// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Collections.Generic;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using GlobalEnums;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component manages the hazard respawn changes within certain bossfights. Currently only Radiance and Absolute
/// Radiance.
internal class HazardRespawnComponent : EntityComponent {
    /// <summary>
    /// The offset of the climb hazard respawn indices.
    /// </summary>
    private const int ClimbRespawnOffset = 1;

    /// <summary>
    /// The number that is sent as long as no respawn has been reached.
    /// </summary>
    private const byte NoRespawn = byte.MaxValue;

    /// <summary>
    /// How far from the respawn a player who entered during the fight can be without being brought there.
    /// </summary>
    private const float MaxEntryDistance = 3f;

    /// <summary>
    /// How long in seconds a player who entered during the fight can take until they can move.
    /// </summary>
    private const float MaxEntryTime = 15f;

    /// <summary>
    /// The Control FSM of the host entity.
    /// </summary>
    private readonly PlayMakerFSM _hostControlFsm;
    /// <summary>
    /// The game object that holds the Ascend Respawn objects.
    /// </summary>
    private readonly GameObject _ascendRespawnsObject;
    /// <summary>
    /// List of hazard respawn trigger behaviours.
    /// </summary>
    private readonly List<HazardRespawnTrigger> _hazardRespawnTriggers;

    /// <summary>
    /// The last state of 'active' of the Ascend Respawn object.
    /// </summary>
    private bool _lastActiveAscendsRespawns;

    /// <summary>
    /// The index of the highest respawn that has been triggered locally or received from the server.
    /// </summary>
    private int _highestRespawn = -1;

    /// <summary>
    /// The position to bring the local player to, because the fight moved on from where they entered, or null.
    /// </summary>
    private Vector3? _entryRespawn;

    /// <summary>
    /// The time after which the local player is not brought to the respawn anymore.
    /// </summary>
    private float _entryRespawnEnd;

    public HazardRespawnComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject
    ) : base(netClient, entityId, gameObject) {
        var host = gameObject.Host;
        _hostControlFsm = host.LocateMyFSM("Control");
        if (!_hostControlFsm) {
            Logger.Error("Could not find 'Control' FSM on Radiance host object");
            return;
        }
        
        _hostControlFsm.InsertMethod("Climb Plats1", 7, () => {
            Logger.Debug("Climb Plats1 state reached, sending hazard respawn data");

            _highestRespawn = 0;
            
            var data = new EntityNetworkData {
                Type = EntityComponentType.HazardRespawn
            };
            
            data.Packet.Write((byte) 0);
            data.Packet.Write(_lastActiveAscendsRespawns);

            SendData(data);
        });

        _hazardRespawnTriggers = [];

        // Find the Ascend Respawns objects and add all HazardRespawnTrigger behaviours to the list
        var hostParent = host.transform.parent;
        if (hostParent) {
            _ascendRespawnsObject = hostParent.gameObject.FindGameObjectInChildren("Ascend Respawns");
            if (_ascendRespawnsObject) {
                var children = _ascendRespawnsObject.GetChildren();
                foreach (var child in children) {
                    var hazardRespawnTrigger = child.GetComponent<HazardRespawnTrigger>();
                    if (hazardRespawnTrigger) {
                        _hazardRespawnTriggers.Add(hazardRespawnTrigger);
                        
                        Logger.Debug($"Added '{hazardRespawnTrigger.gameObject.name}' to list of hazard respawn triggers");
                    }
                }
            }
        }
        
        // The number of a trigger is in its name, which is not always the order of the objects
        _hazardRespawnTriggers.Sort((a, b) => GetRespawnNumber(a).CompareTo(GetRespawnNumber(b)));
        
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        On.HazardRespawnTrigger.OnTriggerEnter2D += HazardRespawnTriggerOnTriggerEnter2D;
        On.HeroController.FinishedEnteringScene += HeroControllerOnFinishedEnteringScene;
    }

    /// <summary>
    /// Get the respawn number of a hazard respawn trigger, which comes from the number in the name of its object.
    /// </summary>
    private static int GetRespawnNumber(HazardRespawnTrigger trigger) {
        var name = trigger.gameObject.name;
        return name.Contains("(") && name.Contains(")") && int.TryParse(name.Split('(')[1].Split(')')[0], out var result)
            ? ClimbRespawnOffset + result
            : ClimbRespawnOffset;
    }

    /// <summary>
    /// Hook for the "OnTriggerEnter2D" method of HazardRespawnTrigger to network that a certain hazard respawn trigger
    /// has been reached.
    /// </summary>
    private void HazardRespawnTriggerOnTriggerEnter2D(
        On.HazardRespawnTrigger.orig_OnTriggerEnter2D orig, 
        HazardRespawnTrigger self, 
        Collider2D otherCollider
    ) {
        var inactive = ReflectionHelper.GetField<HazardRespawnTrigger, bool>(self, "inactive"); 
        if (inactive || otherCollider.gameObject.layer != 9) {
            orig(self, otherCollider);
            return;
        }
        
        orig(self, otherCollider);
        
        Logger.Debug($"Player triggered hazard respawn: {self.gameObject.name}");

        var numRespawn = GetRespawnNumber(self);
        
        Logger.Debug($"Num respawn: {numRespawn}");

        if (numRespawn > _highestRespawn) {
            _highestRespawn = numRespawn;
            
            var data = new EntityNetworkData {
                Type = EntityComponentType.HazardRespawn
            };
            
            data.Packet.Write((byte) numRespawn);
            data.Packet.Write(_lastActiveAscendsRespawns);

            SendData(data);
            
            Logger.Debug("Num respawn exceeds highest respawn, sending to server");
        } else {
            Logger.Debug("Num respawn is less than or equal to highest respawn");
        }
    }
    
    /// <summary>
    /// Update hook to check for changes in the active state of the Ascend Respawns object and network them.
    /// </summary>
    private void OnUpdate() {
        UpdateEntryRespawn();
        
        if (IsControlled || !_ascendRespawnsObject) {
            return;
        }
        
        var active = _ascendRespawnsObject.activeSelf;
        if (active != _lastActiveAscendsRespawns) {
            _lastActiveAscendsRespawns = active;
            
            Logger.Debug($"Ascends Respawns object changed active: {active}, sending to server");
            
            var data = new EntityNetworkData {
                Type = EntityComponentType.HazardRespawn
            };
            
            data.Packet.Write((byte) _highestRespawn);
            data.Packet.Write(active);

            SendData(data);
        }
    }

    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        var numRespawn = data.Packet.ReadByte();
        var ascendsRespawnsActive = data.Packet.ReadBool();

        if (IsControlled && _ascendRespawnsObject) {
            _lastActiveAscendsRespawns = ascendsRespawnsActive;
            _ascendRespawnsObject.SetActive(ascendsRespawnsActive);
        }

        if (numRespawn == NoRespawn) {
            return;
        }

        if (numRespawn <= _highestRespawn) {
            Logger.Debug("Num respawn received is less than or equal to already registered highest respawn");
            return;
        }

        if (numRespawn == 0) {
            var p2AHazard = GetPlatsRespawn();
            if (!p2AHazard) {
                Logger.Error("Could not find the plats hazard respawn");
                return;
            }
            
            Logger.Debug("Setting hazard respawn to plats hazard respawn");
            HeroController.instance.SetHazardRespawn(p2AHazard.position, true);
        } else {
            if (numRespawn > _hazardRespawnTriggers.Count) {
                Logger.Error($"Received numRespawn = {numRespawn}, but there is no matching hazard respawn trigger");
                return;
            }

            // Loop over all earlier triggers and set them to inactive
            HazardRespawnTrigger hazardRespawnTrigger;
            for (var i = numRespawn; i > 0; i--) {
                hazardRespawnTrigger = _hazardRespawnTriggers[i - 1];
                ReflectionHelper.SetField(hazardRespawnTrigger, "inactive", true);
            }
            
            hazardRespawnTrigger = _hazardRespawnTriggers[numRespawn - 1];
            PlayerData.instance.SetHazardRespawn(hazardRespawnTrigger.respawnMarker);
            
            Logger.Debug($"Setting hazard respawn to climb phase respawn: {hazardRespawnTrigger.gameObject.name}");
        }
        
        _highestRespawn = numRespawn;

        // Entering the scene makes the entrance the respawn, also if this arrives while that is still going on
        var hero = HeroController.instance;
        if (alreadyInSceneUpdate || hero.cState.transitioning || !hero.isHeroInPosition) {
            _entryRespawn = PlayerData.instance.hazardRespawnLocation;
            _entryRespawnEnd = Time.time + MaxEntryTime;
        }
    }

    /// <summary>
    /// Get the respawn of the phase with the platforms. The FSM only knows it if it ran on this side.
    /// </summary>
    private Transform GetPlatsRespawn() {
        var marker = _hostControlFsm.FsmVariables.GetFsmGameObject("P2A Hazard")?.Value;
        if (marker) {
            return marker.transform;
        }

        var parent = _hostControlFsm.transform.parent;
        return parent ? parent.Find("Plat Sets/Hazard Plat/Hazard Respawn Marker") : null;
    }

    /// <summary>
    /// Hook for when the local player has entered the scene. The game makes the entrance the respawn at that moment, and
    /// the pit can already be there, so this can't wait for the next update.
    /// </summary>
    private void HeroControllerOnFinishedEnteringScene(
        On.HeroController.orig_FinishedEnteringScene orig,
        HeroController self,
        bool setHazardMarker,
        bool preventRunBob
    ) {
        orig(self, setHazardMarker, preventRunBob);

        UpdateEntryRespawn();
    }

    /// <summary>
    /// Bring the local player to the respawn of the current phase if they entered during the fight. The entrance is on
    /// the floor of the first phase, and there is no way from there to the platforms where the others are.
    /// </summary>
    private void UpdateEntryRespawn() {
        if (_entryRespawn is not { } position) {
            return;
        }

        var hero = HeroController.instance;
        if (Time.time > _entryRespawnEnd || !hero) {
            _entryRespawn = null;
            return;
        }

        // If somebody got higher in the meantime, that counts
        if (_highestRespawn > 0) {
            PlayerData.instance.SetHazardRespawn(_hazardRespawnTriggers[_highestRespawn - 1].respawnMarker);
            position = PlayerData.instance.hazardRespawnLocation;
        } else {
            hero.SetHazardRespawn(position, true);
        }

        var gameManager = global::GameManager.instance;
        if (!gameManager || gameManager.gameState != GameState.PLAYING || !hero.isHeroInPosition ||
            !hero.acceptingInput || hero.cState.transitioning || hero.cState.dead || hero.cState.hazardDeath ||
            hero.cState.hazardRespawning) {
            return;
        }

        _entryRespawn = null;
        if (Vector2.Distance(hero.transform.position, position) <= MaxEntryDistance) {
            return;
        }

        Logger.Debug($"Bringing local player from the entrance to the respawn of the current phase: {position}");
        
        // The game's own way back from a pit, without damage
        hero.StartCoroutine(ReflectionHelper.CallMethod<HeroController, IEnumerator>(
            hero, "DieFromHazard", HazardType.PIT, 0f
        ));
    }

    /// <inheritdoc />
    public override void RestoreAfterTakeOver() {
        if (_ascendRespawnsObject) {
            _ascendRespawnsObject.SetActive(_lastActiveAscendsRespawns);
        }
    }

    /// <inheritdoc />
    public override void Destroy() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        On.HazardRespawnTrigger.OnTriggerEnter2D -= HazardRespawnTriggerOnTriggerEnter2D;
        On.HeroController.FinishedEnteringScene -= HeroControllerOnFinishedEnteringScene;
    }
}
