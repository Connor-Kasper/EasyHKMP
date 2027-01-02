// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Save;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Hkmp.Logging.Logger;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Shows the things that happen in a room because of one player to the other players in that room.
/// </summary>
internal class RoomManager {
    /// <summary>
    /// The net client for sending events.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// Get the object of another player, or null if they are not in the same room.
    /// </summary>
    private readonly Func<ushort, GameObject> _getPlayerObject;

    private readonly RoomObjects _roomObjects;
    private readonly MovementEffects _movementEffects;
    private readonly ScuttlerSync _scuttlerSync;
    private readonly ShadeSync _shadeSync;
    private readonly BattleGates _battleGates = new();
    private readonly VineBlocks _vineBlocks = new();
    private readonly HelperHits _helperHits;

    /// <summary>
    /// Lets Grimmkin appear for players that don't simulate the room.
    /// </summary>
    private readonly GrimmkinSync _grimmkinSync;

    /// <summary>
    /// Keeps the kill counter of the Eternal Ordeal the same for everyone.
    /// </summary>
    private readonly OrdealSync _ordealSync;
    private readonly TrialSync _trialSync;
    private readonly TrialEntrance _trialEntrance;
    private readonly TramRide _tramRide = new();
    private readonly ShamanGate _shamanGate = new();

    /// <summary>
    /// Handles the rule Shared Geo.
    /// </summary>
    public GeoSync GeoSync { get; }

    /// <summary>
    /// Handles the mode Shared Health.
    /// </summary>
    public HealthSync HealthSync { get; }

    /// <summary>
    /// Shares the items that players find, if that is on.
    /// </summary>
    public ItemSync ItemSync { get; }

    /// <summary>
    /// Event for when the server says whether the local player may change the Game Rules.
    /// </summary>
    public event Action<bool> RulePermissionEvent;

    /// <summary>
    /// Whether everyone plays in the world of the host, so that its progress is the same for everyone.
    /// </summary>
    public Func<bool> IsWorldShared { get; set; } = () => false;

    /// <summary>
    /// Whether bosses are shared entities: full synchronisation without own bosses.
    /// </summary>
    public Func<bool> AreBossesShared { get; set; } = () => false;

    public RoomManager(
        NetClient netClient,
        SaveManager saveManager,
        EntityManager entityManager,
        Func<ushort, GameObject> getPlayerObject,
        Func<IEnumerable<ushort>> getPlayersInRoom,
        Func<ushort, string> getName,
        Action<GameObject, string> addLabel
    ) {
        _netClient = netClient;
        _getPlayerObject = getPlayerObject;

        _roomObjects = new RoomObjects(Send, getPlayerObject, () => AreBossesShared());
        _movementEffects = new MovementEffects(Send, getPlayerObject);
        _scuttlerSync = new ScuttlerSync(Send, _roomObjects);
        GeoSync = new GeoSync(Send, getPlayersInRoom);
        HealthSync = new HealthSync(Send);
        ItemSync = new ItemSync(Send, saveManager.SendPlayerData, saveManager.SendTaken, saveManager.SetTaken);
        _shadeSync = new ShadeSync(Send, getPlayerObject, getPlayersInRoom, getName, addLabel);
        _helperHits = new HelperHits(Send, entityManager, getPlayerObject);
        _grimmkinSync = new GrimmkinSync(Send, entityManager, () => IsWorldShared());
        _ordealSync = new OrdealSync(Send, entityManager, () => AreBossesShared());
        _trialSync = new TrialSync(Send, entityManager, () => AreBossesShared());
        _trialEntrance = new TrialEntrance(Send, () => AreBossesShared());
    }

    /// <summary>
    /// Register all hooks, when connecting to a server.
    /// </summary>
    /// <param name="localId">The ID of the local player.</param>
    public void RegisterHooks(ushort localId) {
        UnitySceneManager.activeSceneChanged += OnSceneChange;
        UnitySceneManager.sceneLoaded += OnSceneLoaded;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;

        _roomObjects.RegisterHooks();
        _movementEffects.RegisterHooks();
        _scuttlerSync.RegisterHooks();
        _helperHits.RegisterHooks();

        GeoSync.LocalId = localId;
        GeoSync.RegisterHooks();
        HealthSync.LocalId = localId;
        HealthSync.RegisterHooks();
        ItemSync.RegisterHooks();

        _shadeSync.LocalId = localId;
        _shadeSync.Start();

        // The host can already be in a room
        _tramRide.OnEnterRoom(UnitySceneManager.GetActiveScene().name);
        _shamanGate.OnEnterRoom(UnitySceneManager.GetActiveScene().name);
        for (var i = 0; i < UnitySceneManager.sceneCount; i++) {
            _roomObjects.FindObjects(UnitySceneManager.GetSceneAt(i));
        }
    }

    /// <summary>
    /// Deregister all hooks, when disconnecting from the server.
    /// </summary>
    public void DeregisterHooks() {
        UnitySceneManager.activeSceneChanged -= OnSceneChange;
        UnitySceneManager.sceneLoaded -= OnSceneLoaded;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;

        _roomObjects.DeregisterHooks();
        _movementEffects.DeregisterHooks();
        _scuttlerSync.DeregisterHooks();
        _helperHits.DeregisterHooks();
        _shadeSync.Stop();
        _battleGates.Stop();
        _vineBlocks.Stop();
        _grimmkinSync.Clear();
        _ordealSync.Clear();
        _trialSync.Clear();
        _trialEntrance.Clear();
        _tramRide.Clear();
        _shamanGate.Clear();
        GeoSync.DeregisterHooks();
        HealthSync.DeregisterHooks();
        ItemSync.DeregisterHooks();
    }

    private void OnSceneChange(Scene oldScene, Scene newScene) {
        _scuttlerSync.Clear();
        _shadeSync.OnLeaveRoom();
        _battleGates.Clear();
        _vineBlocks.Clear();
        _grimmkinSync.Clear();
        _ordealSync.Clear();
        _trialSync.Clear();
        _trialEntrance.Clear();
        _tramRide.OnEnterRoom(newScene.name);
        _shamanGate.OnEnterRoom(newScene.name);
        GeoSync.OnLeaveRoom();
        HealthSync.OnLeaveRoom();
        _roomObjects.ForgetOtherRooms(newScene);
        _roomObjects.FindObjects(newScene);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        _roomObjects.FindObjects(scene);

        // Bosses and their arenas can be in a separate scene
        _battleGates.OnSceneLoaded();
        _vineBlocks.Clear();
    }

    private void OnUpdate() {
        _scuttlerSync.Update();
        _shadeSync.Update();
        _battleGates.Update();
        _vineBlocks.Update();
        _grimmkinSync.Update();
        _ordealSync.Update();
        _trialSync.Update();
        _trialEntrance.Update();
        _tramRide.Update();
        _shamanGate.Update();
        GeoSync.Update();
        HealthSync.Update();
    }

    /// <summary>
    /// Send an event to the other players.
    /// </summary>
    private void Send(RoomEvent roomEvent) {
        if (_netClient.IsConnected) {
            _netClient.UpdateManager.AddRoomEvent(roomEvent);
        }
    }

    /// <summary>
    /// The local player entered a room and it is known who else is there.
    /// </summary>
    public void OnEnterRoom() {
        _shadeSync.OnEnterRoom();
        _battleGates.SearchAgain();
        GeoSync.OnEnterRoom();
    }

    /// <summary>
    /// The local player simulates the enemies from now on, because the player who did left the room.
    /// </summary>
    public void OnBecomeSceneHost() => _battleGates.SearchAgain();

    /// <summary>
    /// Another player entered the room.
    /// </summary>
    public void OnPlayerEnter(ushort id) {
        _shadeSync.OnPlayerEnter(id);
        _ordealSync.OnPlayerEnter();
        _trialSync.OnPlayerEnter();
    }

    /// <summary>
    /// Another player left the room or the server.
    /// </summary>
    public void OnPlayerLeave(ushort id) => _scuttlerSync.OnPlayerLeave(id);

    /// <summary>
    /// Another player left the server.
    /// </summary>
    public void OnPlayerDisconnect(ushort id) {
        OnPlayerLeave(id);
        _shadeSync.OnPlayerDisconnect(id);
    }

    /// <summary>
    /// Handle an event of another player.
    /// </summary>
    public void OnRoomEvent(RoomEvent roomEvent) {
        // While one of the players changes rooms, events of the previous room can still arrive
        if (!roomEvent.IsForEveryone && !roomEvent.IsGeo && !roomEvent.IsItem && !roomEvent.IsHealth && !roomEvent.IsFromServer &&
            roomEvent.Type is not (RoomEventType.Unlock or RoomEventType.OrdealKills or RoomEventType.TrialWon) &&
            !_getPlayerObject.Invoke(roomEvent.PlayerId)) {
            return;
        }

        if (roomEvent.IsReliable && roomEvent.Type != RoomEventType.Effect) {
            Logger.Debug($"Received room event {roomEvent.Type}, {roomEvent.Key} {roomEvent.Text}");
        }

        try {
            switch (roomEvent.Type) {
                case RoomEventType.Object:
                    _roomObjects.Apply(roomEvent);
                    break;
                case RoomEventType.Effect:
                    _movementEffects.Apply(roomEvent);
                    break;
                case RoomEventType.CocoonOpen:
                    _scuttlerSync.ApplyOpen(roomEvent);
                    break;
                case RoomEventType.ScuttlerMove:
                    _scuttlerSync.ApplyMove(roomEvent);
                    break;
                case RoomEventType.ScuttlerPop:
                    _scuttlerSync.ApplyPop(roomEvent);
                    break;
                case RoomEventType.ShadeInfo:
                    _shadeSync.ApplyInfo(roomEvent);
                    break;
                case RoomEventType.ShadeRequest:
                    _shadeSync.ApplyRequest();
                    break;
                case RoomEventType.ShadeMove:
                case RoomEventType.ShadeState:
                    _shadeSync.ApplyState(roomEvent);
                    break;
                case RoomEventType.ShadeHandover:
                    _shadeSync.ApplyHandover(roomEvent);
                    break;
                case RoomEventType.ShadeKilled:
                    _shadeSync.ApplyKilled(roomEvent);
                    break;
                case RoomEventType.GeoTotal:
                    GeoSync.ApplyTotal(roomEvent);
                    break;
                case RoomEventType.GeoSpawn:
                    GeoSync.ApplySpawn(roomEvent);
                    break;
                case RoomEventType.GeoRest:
                    GeoSync.ApplyRest(roomEvent);
                    break;
                case RoomEventType.GeoGone:
                    GeoSync.ApplyGone(roomEvent);
                    break;
                case RoomEventType.HelperHit:
                    _helperHits.Apply(roomEvent);
                    break;
                case RoomEventType.GrimmchildWorn:
                    _grimmkinSync.Apply(roomEvent);
                    break;
                case RoomEventType.OrdealKills:
                    _ordealSync.Apply(roomEvent);
                    break;
                case RoomEventType.TrialWon:
                    _trialSync.Apply(roomEvent);
                    break;
                case RoomEventType.TrialOpen:
                    _trialEntrance.ApplyOpen(roomEvent);
                    break;
                case RoomEventType.TrialRequest:
                    _trialEntrance.ApplyRequest();
                    break;
                case RoomEventType.ItemGrant:
                    ItemSync.ApplyGrant(roomEvent);
                    break;
                case RoomEventType.ItemsGone:
                    ItemSync.ApplyGone(roomEvent);
                    break;
                case RoomEventType.Unlock:
                    ItemSync.ApplyUnlock(roomEvent);
                    break;
                case RoomEventType.RulePermission:
                    RulePermissionEvent?.Invoke(roomEvent.Key == 1);
                    break;
                case RoomEventType.HealthState:
                    HealthSync.ApplyState(roomEvent);
                    break;
            }
        } catch (Exception e) {
            Logger.Error($"Could not handle room event {roomEvent.Type}:\n{e}");
        }
    }
}
