// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using Hkmp.Animation;
using Hkmp.Api.Client;
using Hkmp.Eventing;
using Hkmp.Fsm;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Room;
using Hkmp.Game.Client.Save;
using Hkmp.Menu;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.Command.Client;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;
using Hkmp.Ui;
using Hkmp.Util;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;
using Vector2 = Hkmp.Math.Vector2;

namespace Hkmp.Game.Client;

/// <summary>
/// Class that manages the client state (similar to ServerManager).
/// </summary>
internal class ClientManager : IClientManager {
    #region Internal client manager variables and properties

    /// <summary>
    /// The net client instance.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The packet manager instance for registering packet handler when we connect to a server.
    /// </summary>
    private readonly PacketManager _packetManager;

    /// <summary>
    /// The UI manager instance.
    /// </summary>
    private readonly UiManager _uiManager;

    /// <summary>
    /// The current server settings.
    /// </summary>
    private readonly ServerSettings _serverSettings;

    /// <summary>
    /// The loaded mod settings.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// The player manager instance.
    /// </summary>
    private readonly PlayerManager _playerManager;

    /// <summary>
    /// The animation manager instance.
    /// </summary>
    private readonly AnimationManager _animationManager;

    /// <summary>
    /// The map manager instance.
    /// </summary>
    private readonly MapManager _mapManager;

    /// <summary>
    /// The entity manager instance.
    /// </summary>
    private readonly EntityManager _entityManager;

    /// <summary>
    /// The pause manager instance.
    /// </summary>
    private readonly PauseManager _pauseManager;

    /// <summary>
    /// The save manager instance.
    /// </summary>
    private readonly SaveManager _saveManager;

    /// <summary>
    /// Shows what happens in a room because of one player to the others.
    /// </summary>
    private readonly RoomManager _roomManager;

    /// <summary>
    /// Keeps players together in a pantheon.
    /// </summary>
    private readonly PantheonSync _pantheonSync;

    /// <summary>
    /// Brings our player back after dying in Godhome outside of a fight.
    /// </summary>
    private readonly GodhomeDeath _godhomeDeath;

    /// <summary>
    /// Brings our player back if the game does not do it after a death.
    /// </summary>
    private readonly DeathRecovery _deathRecovery;

    /// <summary>
    /// Shows the health of the other players.
    /// </summary>
    private readonly FriendHealth _friendHealth;

    /// <summary>
    /// Keeps the names and masks above the heads of players readable.
    /// </summary>
    private readonly HeadLabels _headLabels;

    /// <summary>
    /// Shows the emotes of all players.
    /// </summary>
    private readonly EmoteManager _emoteManager;

    /// <summary>
    /// The game patcher instance.
    /// </summary>
    private readonly GamePatcher _gamePatcher;

    /// <summary>
    /// The FSM patcher instance.
    /// </summary>
    private readonly FsmPatcher _fsmPatcher;

    /// <summary>
    /// The client addon manager instance.
    /// </summary>
    private readonly ClientAddonManager _addonManager;

    /// <summary>
    /// The client command manager instance.
    /// </summary>
    private readonly ClientCommandManager _commandManager;

    /// <summary>
    /// Dictionary containing a mapping from user IDs to the client player data.
    /// </summary>
    private readonly Dictionary<ushort, ClientPlayerData> _playerData;

    /// <summary>
    /// Whether we are automatically connected to an in-game hosted server.
    /// This is used to determine whether to apply save data from the server to the client and warp them to a bench.
    /// </summary>
    private bool _autoConnect;

    /// <summary>
    /// The username that was last used to connect with.
    /// </summary>
    private string _username;

    /// <summary>
    /// Keeps track of the last updated location of the local player object.
    /// </summary>
    private Vector3 _lastPosition;

    /// <summary>
    /// Keeps track of the last updated scale of the local player object.
    /// </summary>
    private Vector3 _lastScale;
    
    /// <summary>
    /// The last scene that the player was in, to check whether we should be sending that we left a certain scene.
    /// </summary>
    private string _lastScene;

    /// <summary>
    /// The number of our visit to the current scene. Others send it back, so we know whether something is about this visit.
    /// </summary>
    private ushort _sceneVisit;

    /// <summary>
    /// The handle of the scene that <see cref="ChangeScene"/> was last run for.
    /// </summary>
    private int _sceneHandle;

    /// <summary>
    /// The handle of the scene that we last told the server about.
    /// </summary>
    private int _enteredSceneHandle;

    /// <summary>
    /// Since when we are in a scene that we did not tell the server about, or null.
    /// </summary>
    private float? _notEnteredStart;

    /// <summary>
    /// Whether full synchronisation is enabled for the server we are connected to.
    /// </summary>
    private bool _fullSynchronisation;

    /// <summary>
    /// Whether we play in the world of the server, instead of on our own save file.
    /// </summary>
    private bool _shareSaves;

    /// <summary>
    /// Protects our own save files while we play in the world of a host.
    /// </summary>
    private readonly HostWorldManager _hostWorldManager = new();

    /// <inheritdoc cref="_hostWorldManager" />
    public HostWorldManager HostWorldManager => _hostWorldManager;

    /// <summary>
    /// Whether our copy of the game moves the enemies in this room.
    /// </summary>
    public bool IsSceneHost => _entityManager.IsSceneHostDetermined && _entityManager.IsSceneHost;

    /// <summary>
    /// Whether we have already determined whether we are scene host or not for the entity system.
    /// </summary>
    private bool _sceneHostDetermined;

    /// <summary>
    /// Event for when the server settings change after being received from the server.
    /// The parameter for the action is a copy of the last received server settings.
    /// </summary>
    public event Action<ServerSettings> ServerSettingsChangedEvent;

    /// <summary>
    /// Event for when the player's team changes after being received from the server.
    /// </summary>
    public event Action<Team> TeamChangedEvent;

    /// <summary>
    /// Event for when the server says whether the local player may change the Game Rules.
    /// </summary>
    public event Action<bool> RulePermissionEvent {
        add => _roomManager.RulePermissionEvent += value;
        remove => _roomManager.RulePermissionEvent -= value;
    }
    
    /// <summary>
    /// Sends the skin of the player and gets those of others.
    /// </summary>
    public SkinClient SkinClient { get; }

    /// <summary>
    /// The panel for choosing a skin during the game.
    /// </summary>
    public SkinPicker SkinPicker { get; }

    /// <summary>
    /// The skin manager instance.
    /// </summary>
    public SkinManager SkinManager => _playerManager.SkinManager;

    /// <summary>
    /// Event for when the player's skin changes after being received from the server.
    /// </summary>
    public event Action<byte> SkinChangedEvent;
    
    #endregion

    #region IClientManager properties

    /// <inheritdoc />
    public IMapManager MapManager => _mapManager;

    /// <inheritdoc />
    public IPauseManager PauseManager => _pauseManager;

    /// <inheritdoc />
    public string Username {
        get {
            if (!_netClient.IsConnected) {
                throw new Exception("Client is not connected, username is undefined");
            }

            return _username;
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<IClientPlayer> Players => _playerData.Values;

    /// <inheritdoc />
    public event Action ConnectEvent;

    /// <inheritdoc />
    public event Action DisconnectEvent;

    /// <inheritdoc />
    public event Action<IClientPlayer> PlayerConnectEvent;

    /// <inheritdoc />
    public event Action<IClientPlayer> PlayerDisconnectEvent;

    /// <inheritdoc />
    public event Action<IClientPlayer> PlayerEnterSceneEvent;

    /// <inheritdoc />
    public event Action<IClientPlayer> PlayerLeaveSceneEvent;

    /// <inheritdoc />
    public Team Team => _playerManager.LocalPlayerTeam;

    #endregion

    public ClientManager(
        NetClient netClient,
        PacketManager packetManager,
        UiManager uiManager,
        ServerSettings serverSettings,
        ModSettings modSettings
    ) {
        _netClient = netClient;
        _packetManager = packetManager;
        _uiManager = uiManager;
        _serverSettings = serverSettings;
        _modSettings = modSettings;

        _playerData = new Dictionary<ushort, ClientPlayerData>();

        _playerManager = new PlayerManager(serverSettings, modSettings, _playerData);
        _animationManager = new AnimationManager(netClient, _playerManager);
        _mapManager = new MapManager(netClient, serverSettings);

        _entityManager = new EntityManager(netClient, () => _playerData.Values
            .Where(player => player.IsInLocalScene)
            .Select(player => player.PlayerObject)
        );
        _entityManager.BossHealth.GetHealthPerPlayer = () => _serverSettings.GetBossHealthPerPlayer();
        
        _saveManager = new SaveManager(netClient, _entityManager);

        _roomManager = new RoomManager(
            netClient,
            _saveManager,
            _entityManager,
            id => _playerData.TryGetValue(id, out var player) && player.IsInLocalScene ? player.PlayerObject : null,
            () => _playerData.Values.Where(player => player.IsInLocalScene).Select(player => player.Id),
            id => _playerData.TryGetValue(id, out var player) ? player.Username : "",
            _playerManager.AddLabel
        );
        _roomManager.GeoSync.KeepsGeoOnDeath = () => _serverSettings.KeepGeoOnDeath;
        _roomManager.GeoSync.IsOwnEnemy = enemy => !_fullSynchronisation || OwnBosses.IsOwnBoss(enemy);
        _roomManager.ItemSync.AreItemsOn = () => _shareSaves && _serverSettings.AreItemsShared;
        _roomManager.ItemSync.IsEssenceOn = () => _shareSaves && _serverSettings.IsEssenceShared;
        _roomManager.IsWorldShared = () => _shareSaves;
        _roomManager.AreBossesShared = () => _fullSynchronisation && !OwnBosses.IsOn;

        _godhomeDeath = new GodhomeDeath();
        _deathRecovery = new DeathRecovery();
        _pantheonSync = new PantheonSync(
            netClient,
            () => _fullSynchronisation && !OwnBosses.IsOn,
            id => _playerData.TryGetValue(id, out var player) ? player.Username : ""
        );

        _friendHealth = new FriendHealth(netClient, serverSettings, modSettings, _playerData);
        _headLabels = new HeadLabels(_playerData);
        _emoteManager = new EmoteManager(
            netClient, serverSettings, modSettings, _playerData, _animationManager, () => SkinPicker.IsOpen
        );

        SkinClient = new SkinClient(
            netClient,
            SkinManager,
            modSettings,
            () => _serverSettings.AllowSkins,
            () => _playerData.Values.Select(player => player.SkinHash)
        );
        SkinPicker = new SkinPicker(
            UiManager.InGameGroup,
            netClient,
            SkinManager,
            SkinClient,
            modSettings,
            () => _serverSettings.AllowSkins
        );

        _pauseManager = new PauseManager(netClient);
        _gamePatcher = new GamePatcher(netClient);
        _fsmPatcher = new FsmPatcher();

        _commandManager = new ClientCommandManager();
        var eventAggregator = new EventAggregator();

        var clientApi = new ClientApi(this, _commandManager, uiManager, netClient, eventAggregator);
        _addonManager = new ClientAddonManager(clientApi, _modSettings);
    }

    #region Internal client-manager methods

    /// <summary>
    /// Initialize the client manager by initializing other classes and setting, hooking, or otherwise handling things
    /// that only need to be done once.
    /// </summary>
    public void Initialize(ServerManager serverManager) {
        _playerManager.Initialize();
        SkinClient.Initialize();
        _animationManager.Initialize(_serverSettings);
        _mapManager.Initialize();
        
        _entityManager.Initialize();
        
        _saveManager.Initialize();
        
        CustomHooks.Initialize();
        
        RegisterCommands();
        
        ModHooks.FinishedLoadingModsHook += _addonManager.LoadAddons;
        
        // Check if there is a valid authentication key and if not, generate a new one
        if (!AuthUtil.IsValidAuthKey(_modSettings.AuthKey)) {
            _modSettings.AuthKey = AuthUtil.GenerateAuthKey();
        }
        
        // Then authorize the key on the locally hosted server
        serverManager.AuthorizeKey(_modSettings.AuthKey);

        _hostWorldManager.Initialize();

        // Register handlers for events from UI
        _uiManager.RequestClientConnectEvent += (address, port, username, autoConnect) => {
            _autoConnect = autoConnect;
            Connect(address, port, username);
        };
        _uiManager.RequestClientDisconnectEvent += Disconnect;
        _uiManager.RequestClientCancelConnectEvent += _netClient.CancelConnect;
        _uiManager.RequestServerStartHostEvent += (_, _, _) => {
            _saveManager.IsHostingServer = true;
        };
        _uiManager.RequestServerStopHostEvent += () => {
            _saveManager.IsHostingServer = false;
        };

        UiManager.InternalChatBox.ChatInputEvent += OnChatInput;

        _netClient.ConnectEvent += _ => _uiManager.OnSuccessfulConnect();
        _netClient.ConnectFailedEvent += OnConnectFailed;

        // Register client connect and timeout handler
        _netClient.ConnectEvent += OnClientConnect;
        _netClient.TimeoutEvent += OnTimeout;
    }

    /// <summary>
    /// Register the hooks of the client manager and the internal instances.
    /// </summary>
    /// <param name="localId">The ID of the local player.</param>
    private void RegisterHooks(ushort localId) {
        // Have internal components register their hooks
        _playerManager.RegisterHooks();
        _animationManager.RegisterHooks();
        _mapManager.RegisterHooks();
        _pauseManager.RegisterHooks();
        _friendHealth.RegisterHooks();
        _headLabels.RegisterHooks();
        _emoteManager.RegisterHooks();
        _gamePatcher.RegisterHooks();
        _fsmPatcher.RegisterHooks();
        _godhomeDeath.RegisterHooks();
        _deathRecovery.RegisterHooks();

        if (_fullSynchronisation) {
            _entityManager.RegisterHooks();
            _pantheonSync.RegisterHooks();
        } else {
            OwnBosses.RegisterHooks();
        }

        RemoteNail.RegisterHooks();
        _roomManager.RegisterHooks(localId);

        if (_shareSaves) {
            _saveManager.RegisterHooks();
            RandomPickups.TakeInSharedWorld = _roomManager.ItemSync.TakeRandomized;
        }
        
        // Register handlers for various things
        _sceneHandle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        _enteredSceneHandle = 0;
        _notEnteredStart = null;
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChange;
        CustomHooks.HeroControllerStartAction += OnHeroControllerStart;
        On.HeroController.Update += OnPlayerUpdate;
        
        CustomHooks.AfterEnterSceneHeroTransformed += OnEnterScene;
        
        // Register application quit handler
        ModHooks.ApplicationQuitHook += OnApplicationQuit;
    }

    /// <summary>
    /// Deregister the hooks of the client manager and the internal instances.
    /// </summary>
    private void DeregisterHooks() {
        // Have internal components deregister their hooks
        _playerManager.DeregisterHooks();
        _animationManager.DeregisterHooks();
        _mapManager.DeregisterHooks();
        _pauseManager.DeregisterHooks();
        _friendHealth.DeregisterHooks();
        _headLabels.DeregisterHooks();
        _emoteManager.DeregisterHooks();
        _gamePatcher.DeregisterHooks();
        _fsmPatcher.DeregisterHooks();
        _godhomeDeath.DeregisterHooks();
        _deathRecovery.DeregisterHooks();

        if (_fullSynchronisation) {
            _entityManager.DeregisterHooks();
            _pantheonSync.DeregisterHooks();
        } else {
            OwnBosses.DeregisterHooks();
        }

        RemoteNail.DeregisterHooks();
        _roomManager.DeregisterHooks();

        if (_shareSaves) {
            _saveManager.DeregisterHooks();
            RandomPickups.TakeInSharedWorld = null;
        }
        
        // Deregister handlers for various things
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnSceneChange;
        CustomHooks.HeroControllerStartAction -= OnHeroControllerStart;
        On.HeroController.Update -= OnPlayerUpdate;
        
        CustomHooks.AfterEnterSceneHeroTransformed -= OnEnterScene;
        
        // Deregister application quit handler
        ModHooks.ApplicationQuitHook -= OnApplicationQuit;
    }

    /// <summary>
    /// Register the default client commands.
    /// </summary>
    private void RegisterCommands() {
        _commandManager.RegisterCommand(new AddonCommand(_addonManager, _netClient));
        _commandManager.RegisterCommand(new StuckCommand());
    }

    /// <summary>
    /// Register the packet handlers.
    /// </summary>
    private void RegisterPacketHandlers() {
        _packetManager.RegisterClientUpdatePacketHandler<ServerClientDisconnect>(
            ClientUpdatePacketId.ServerClientDisconnect,
            OnDisconnect
        );
        _packetManager.RegisterClientUpdatePacketHandler<PlayerConnect>(
            ClientUpdatePacketId.PlayerConnect,
            OnPlayerConnect
        );
        _packetManager.RegisterClientUpdatePacketHandler<ClientPlayerDisconnect>(
            ClientUpdatePacketId.PlayerDisconnect,
            OnPlayerDisconnect
        );
        _packetManager.RegisterClientUpdatePacketHandler<ClientPlayerEnterScene>(
            ClientUpdatePacketId.PlayerEnterScene,
            OnPlayerEnterScene
        );
        _packetManager.RegisterClientUpdatePacketHandler<ClientPlayerAlreadyInScene>(
            ClientUpdatePacketId.PlayerAlreadyInScene,
            OnPlayerAlreadyInScene
        );
        _packetManager.RegisterClientUpdatePacketHandler<ClientPlayerLeaveScene>(
            ClientUpdatePacketId.PlayerLeaveScene,
            OnPlayerLeaveScene
        );
        _packetManager.RegisterClientUpdatePacketHandler<PlayerUpdate>(
            ClientUpdatePacketId.PlayerUpdate,
            OnPlayerUpdate
        );
        _packetManager.RegisterClientUpdatePacketHandler<PlayerMapUpdate>(
            ClientUpdatePacketId.PlayerMapUpdate,
            OnPlayerMapUpdate
        );
        _packetManager.RegisterClientUpdatePacketHandler<ServerSettingsUpdate>(
            ClientUpdatePacketId.ServerSettingsUpdated,
            OnServerSettingsUpdated
        );
        _packetManager.RegisterClientUpdatePacketHandler<ChatMessage>(
            ClientUpdatePacketId.ChatMessage,
            OnChatMessage
        );
        _packetManager.RegisterClientUpdatePacketHandler<ClientPlayerSettingUpdate>(
            ClientUpdatePacketId.PlayerSetting,
            OnPlayerSettingUpdate
        );
        _packetManager.RegisterClientUpdatePacketHandler<GenericClientData>(
            ClientUpdatePacketId.PlayerDeath,
            OnPlayerDeath
        );
        _packetManager.RegisterClientUpdatePacketHandler<RoomEvent>(
            ClientUpdatePacketId.RoomEvent,
            _roomManager.OnRoomEvent
        );
        _packetManager.RegisterClientUpdatePacketHandler<PlayerHealth>(
            ClientUpdatePacketId.PlayerHealth,
            _friendHealth.OnHealth
        );
        _packetManager.RegisterClientUpdatePacketHandler<PlayerEmote>(
            ClientUpdatePacketId.PlayerEmote,
            _emoteManager.OnEmote
        );

        _packetManager.RegisterClientUpdatePacketHandler<SkinRequest>(
            ClientUpdatePacketId.SkinRequest,
            SkinClient.OnRequest
        );
        _packetManager.RegisterClientUpdatePacketHandler<SkinChunk>(
            ClientUpdatePacketId.SkinChunk,
            SkinClient.OnChunk
        );

        // Register packet handlers related to full synchronisation
        if (_fullSynchronisation) {
            _packetManager.RegisterClientUpdatePacketHandler<EntitySpawn>(
                ClientUpdatePacketId.EntitySpawn,
                OnEntitySpawn
            );
            _packetManager.RegisterClientUpdatePacketHandler<EntityUpdate>(
                ClientUpdatePacketId.EntityUpdate,
                OnEntityUpdate
            );
            _packetManager.RegisterClientUpdatePacketHandler<ReliableEntityUpdate>(
                ClientUpdatePacketId.ReliableEntityUpdate,
                OnReliableEntityUpdate
            );
            _packetManager.RegisterClientUpdatePacketHandler<HostTransfer>(
                ClientUpdatePacketId.SceneHostTransfer,
                OnSceneHostTransfer
            );
            _packetManager.RegisterClientUpdatePacketHandler<PantheonProgress>(
                ClientUpdatePacketId.PantheonProgress,
                _pantheonSync.OnProgress
            );
        }

        if (_shareSaves) {
            _packetManager.RegisterClientUpdatePacketHandler<SaveUpdate>(
                ClientUpdatePacketId.SaveUpdate,
                OnSaveUpdate
            );
        }
    }

    /// <summary>
    /// De-register packet handlers.
    /// </summary>
    private void DeregisterPacketHandlers() {
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.ServerClientDisconnect);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerConnect);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerDisconnect);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerEnterScene);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerAlreadyInScene);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerLeaveScene);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerUpdate);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerMapUpdate);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.ServerSettingsUpdated);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.ChatMessage);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerSetting);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerDeath);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.RoomEvent);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerHealth);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PlayerEmote);

        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.SkinRequest);
        _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.SkinChunk);

        if (_fullSynchronisation) {
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.EntitySpawn);
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.EntityUpdate);
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.ReliableEntityUpdate);
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.SceneHostTransfer);
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.PantheonProgress);
        }

        if (_shareSaves) {
            _packetManager.DeregisterClientUpdatePacketHandler(ClientUpdatePacketId.SaveUpdate);
        }
    }

    /// <summary>
    /// Connect the client to the server with the given address, port and username.
    /// </summary>
    /// <param name="address">The address of the server.</param>
    /// <param name="port">The port of the server.</param>
    /// <param name="username">The username of the client.</param>
    private void Connect(string address, int port, string username) {
        Logger.Info($"Connecting client to server: {address}:{port} as {username}");

        // Stop existing client
        if (_netClient.IsConnected) {
            Logger.Info("Client was already connected, disconnecting first");
            Disconnect();
        }

        // Store username, so we know what to send the server if we are connected
        _username = username;

        // Connect the network client
        _netClient.Connect(
            address,
            port,
            username,
            _modSettings.AuthKey,
            _addonManager.GetNetworkedAddonData()
        );
    }

    /// <inheritdoc />
    public void Disconnect() {
        if (_netClient.IsConnected) {
            // Send the server that we are disconnecting
            Logger.Info("Sending PlayerDisconnect packet");
            _netClient.UpdateManager.SetPlayerDisconnect();

            InternalDisconnect();
        }
    }

    /// <summary>
    /// Internal logic for disconnecting from the server.
    /// </summary>
    private void InternalDisconnect() {
        Logger.Info("Disconnecting from server");

        _autoConnect = false;
        
        _netClient.Disconnect();

        // Let the player manager know we disconnected
        _playerManager.OnDisconnect();
        SkinClient.Clear();
        SkinClient.UseChosenSkin();

        // Clear the player data dictionary
        _playerData.Clear();

        _uiManager.OnClientDisconnect();

        _addonManager.ClearNetworkedAddonIds();

        // Check whether the game is in the pause menu and reset timescale to 0 in that case
        if (UIManager.instance.uiState.Equals(UIState.PAUSED)) {
            _pauseManager.SetTimeScale(0);
        }
        
        // Deregister the hooks and handlers
        DeregisterHooks();
        DeregisterPacketHandlers();

        try {
            DisconnectEvent?.Invoke();
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking Disconnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when the connection to the server fails with a given result.
    /// </summary>
    /// <param name="result">The result of the failed connection.</param>
    private void OnConnectFailed(ConnectionFailedResult result) {
        _uiManager.OnFailedConnect(result);

        if (result.Reason == ConnectionFailedReason.InvalidAddons) {
            // Inform the user of the correct addons that the server needs
            UiManager.InternalChatBox.AddMessage("Server requires the following addons:");

            // Keep track of addons that the client has that the server does not, by removing all addons
            // that the server reports to have
            var clientAddonData = _addonManager.GetNetworkedAddonData();
            var serverAddonData = ((ConnectionInvalidAddonsResult) result).AddonData;

            // First check for each of the addons that the server has, whether the client has them or not
            foreach (var addonData in serverAddonData) {
                var addonName = addonData.Identifier;
                var addonVersion = addonData.Version;
                var message = $"  {addonName} v{addonVersion}";

                if (_addonManager.TryGetNetworkedAddon(addonName, addonVersion, out var addon)) {
                    if (addon is TogglableClientAddon { Disabled: true }) {
                        message += " (disabled)";
                    } else {
                        message += " (installed)";
                    }
                } else {
                    message += " (missing)";
                }

                UiManager.InternalChatBox.AddMessage(message);

                clientAddonData.Remove(addonData);
            }

            // If the client has additional addons that the server does not, we list these as well
            if (clientAddonData.Count > 0) {
                UiManager.InternalChatBox.AddMessage("Incompatible client addons:");

                foreach (var addonData in clientAddonData) {
                    UiManager.InternalChatBox.AddMessage($"  {addonData.Identifier} v{addonData.Version}");
                }
            }
        }
    }

    /// <summary>
    /// Callback method for when chat is input by the local user.
    /// </summary>
    /// <param name="message">The message that was submitted by the user.</param>
    private void OnChatInput(string message) {
        if (_commandManager.ProcessCommand(message)) {
            Logger.Debug("Chat input was processed as command");
            return;
        }

        if (!_netClient.IsConnected) {
            return;
        }

        _netClient.UpdateManager.SetChatMessage(message);
    }

    /// <summary>
    /// Tell the local player whether the items in this world are mixed up, also if they may expect that and it is not so.
    /// </summary>
    private void ShowRandomizer() {
        if (_shareSaves && RandomPickups.Data != null) {
            UiManager.InternalChatBox.AddMessage(
                $"Randomizer: {RandomPickups.Data.Placements.Count} items are mixed up in this world"
            );
        } else if (_serverSettings.IsRandomized) {
            UiManager.InternalChatBox.AddMessage(_shareSaves
                ? "Randomizer: only new saves get mixed up, this world stays as it is"
                : "Randomizer: only works with Saves: Host's World"
            );
        }
    }

    /// <summary>
    /// Callback method for when the net client establishes a connection with a server.
    /// </summary>
    /// <param name="serverInfo">The server info received from the server.</param>
    private void OnClientConnect(ServerInfo serverInfo) {
        Logger.Info("Received server info from server");

        // Update the locally stored server settings
        _serverSettings.SetAllProperties(serverInfo.ServerSettingsUpdate.ServerSettings);
        // Call the event that the settings were updated
        ServerSettingsChangedEvent?.Invoke(serverInfo.ServerSettingsUpdate.ServerSettings);

        // Note whether full synchronisation is enabled
        _fullSynchronisation = serverInfo.FullSynchronisation;
        _shareSaves = serverInfo.ShareSaves;
        _saveManager.HasOwnEnemies = !_fullSynchronisation;
        OwnBosses.IsOn = _fullSynchronisation && serverInfo.OwnBosses;
        OwnBosses.IsEverythingOwn = !_fullSynchronisation;
        RemoteNail.IgnoreHits = !_fullSynchronisation;
        _saveManager.IsAlone = () => _playerData.Count == 0;
        _saveManager.GeoShares.IsGeoShared = () => _roomManager.GeoSync.IsShared;
        _saveManager.GeoShares.SetStates(serverInfo.CurrentSave?.GeoShares ?? []);

        // On their own files, players keep what is in those
        if (_shareSaves) {
            RandomPickups.Set(serverInfo.CurrentSave?.Randomizer);
        }

        ShowRandomizer();

        // Register hooks and packet handlers before we load into the game
        RegisterHooks(serverInfo.PlayerId);
        RegisterPacketHandlers();

        // Relay the addon order from the server info to the addon manager
        var missingAddons = _addonManager.UpdateNetworkedAddonOrder(serverInfo.AddonOrder);
        if (missingAddons.Count > 0) {
            Logger.Info($"The host does not have these addons: {string.Join(", ", missingAddons)}");
            UiManager.InternalChatBox.AddMessage(
                $"Off in this game, because the host doesn't have it in your version: {string.Join(", ", missingAddons)}"
            );
        }

        if (!_autoConnect) {
            if (_shareSaves) {
                // This was not an auto-connect and saves are shared, so we set save data.
                // Otherwise, with hosting we already have the save data, or without shared saves, we don't need it.
                _saveManager.SetSaveWithData(serverInfo.CurrentSave);
                _hostWorldManager.Enter(serverInfo.CurrentSave.Location);
                _uiManager.EnterGameFromMultiplayerMenu(serverInfo.CurrentSave.NewForPlayer);
            } else {
                // This was not an auto-connect and saves are not shared, so we need to prompt the user
                // with a local save file that they want to use
                UiManager.InternalChatBox.AddMessage("Everyone plays on their own file. Choose the one you want to use.");
                _uiManager.OpenSaveSlotSelection(saveSelected => {
                    // If this callback executes, but we have not selected a save (by pressing the back button on the
                    // save selection screen, we need to disconnect from the server again, because we are not entering
                    // the world
                    if (saveSelected) {
                        return;
                    }

                    Disconnect();
                });
            }
        }

        // Fill the player data dictionary with the info from the packet
        foreach (var (id, username) in serverInfo.PlayerInfo) {
            _playerData[id] = new ClientPlayerData(id, username);
        }

        SkinClient.UseChosenSkin();
        
        // Add the username to the player if we are in-game already
        if (HeroController.instance && HeroController.instance.gameObject) {
            _playerManager.AddNameToPlayer(
                HeroController.instance.gameObject,
                _username,
                _playerManager.LocalPlayerTeam
            );
        }

        try {
            ConnectEvent?.Invoke();
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking Connect event:\n{e}");
        }
    }
    
    /// <summary>
    /// Callback method for when the HeroController is started so we can add the username to the player object.
    /// </summary>
    private void OnHeroControllerStart() {
        Logger.Debug($"OnHeroControllerStart called, netclient connected: {_netClient.IsConnected}");
        
        if (_netClient.IsConnected) {
            _playerManager.AddNameToPlayer(
                HeroController.instance.gameObject, 
                _username,
                _playerManager.LocalPlayerTeam
            );
        }
    }

    /// <summary>
    /// Callback method for when we receive a server disconnect.
    /// </summary>
    private void OnDisconnect(ServerClientDisconnect disconnect) {
        Logger.Info($"Received ServerClientDisconnect, reason: {disconnect.Reason}");

        var message = disconnect.Reason switch {
            DisconnectReason.Banned => "You are banned from the server",
            DisconnectReason.Kicked => "You are kicked from the server",
            DisconnectReason.Shutdown => "You are disconnected from the server (server is shutting down)",
            _ => null
        };

        if (_uiManager.IsSelectingSaveSlot) {
            // Disconnect without sending the server that we disconnect, because the server knows that already
            InternalDisconnect();
            _uiManager.ReturnToMultiplayerMenuFromSaveSelection(message ?? "You are disconnected from the server");
            return;
        }

        if (message != null) {
            UiManager.InternalChatBox.AddMessage(message);
        }
        
        _uiManager.ReturnToMainMenuFromGame();

        // Disconnect without sending the server that we disconnect, because the server knows that already
        InternalDisconnect();
    }

    /// <summary>
    /// Callback method for when a player connects to the server.
    /// </summary>
    /// <param name="playerConnect">The PlayerConnect packet data.</param>
    private void OnPlayerConnect(PlayerConnect playerConnect) {
        Logger.Info($"Received PlayerConnect data for ID: {playerConnect.Id}");

        var playerData = new ClientPlayerData(playerConnect.Id, playerConnect.Username);
        _playerData[playerConnect.Id] = playerData;

        UiManager.InternalChatBox.AddMessage($"Player '{playerConnect.Username}' connected to the server");

        try {
            PlayerConnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking PlayerConnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a player disconnects from the server.
    /// </summary>
    /// <param name="playerDisconnect">The ClientPlayerDisconnect packet data.</param>
    private void OnPlayerDisconnect(ClientPlayerDisconnect playerDisconnect) {
        var id = playerDisconnect.Id;
        var username = playerDisconnect.Username;

        Logger.Info($"Received PlayerDisconnect data for ID: {id}, timed out: {playerDisconnect.TimedOut}");

        _roomManager.OnPlayerDisconnect(id);
        _pantheonSync.OnPlayerDisconnect(id);
        _friendHealth.OnPlayerDisconnect(id);

        // Instruct the player manager to recycle the player object
        _playerManager.RecyclePlayer(id);

        // Destroy map icon
        _mapManager.RemoveEntryForPlayer(id);

        // Store a reference of the player data before removing it to pass to the API event
        _playerData.TryGetValue(id, out var playerData);

        // Clear the player from the player data mapping
        _playerData.Remove(id);
        SkinClient.OnOthersChanged();

        if (playerDisconnect.TimedOut) {
            UiManager.InternalChatBox.AddMessage($"Player '{username}' timed out");
        } else {
            UiManager.InternalChatBox.AddMessage($"Player '{username}' disconnected from the server");
        }

        try {
            PlayerDisconnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking PlayerDisconnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when we receive that a player is already in the scene we are entering.
    /// </summary>
    /// <param name="alreadyInScene">The ClientPlayerAlreadyInScene packet data.</param>
    private void OnPlayerAlreadyInScene(ClientPlayerAlreadyInScene alreadyInScene) {
        Logger.Info("Received AlreadyInScene packet");

        // After a fast change of scenes, this can still be about the scene before it. Another one follows for this scene
        if (!EntityManager.IsForCurrentScene(alreadyInScene.Scene, "who and what is in a scene")) {
            return;
        }

        if (alreadyInScene.Visit != _sceneVisit) {
            Logger.Info("  This is about our last visit to the scene, ignoring");
            return;
        }

        foreach (var playerEnterScene in alreadyInScene.PlayerEnterSceneList) {
            Logger.Info($"Updating already in scene player with ID: {playerEnterScene.Id}");
            OnPlayerEnterScene(playerEnterScene);
        }

        _roomManager.OnEnterRoom();

        if (_fullSynchronisation) {
            if (alreadyInScene.SceneHost) {
                // Notify the entity manager that we are scene host
                _entityManager.InitializeSceneHost();
            } else {
                // Notify the entity manager that we are scene client (non-host)
                _entityManager.InitializeSceneClient();
            }

            foreach (var entitySpawn in alreadyInScene.EntitySpawnList) {
                Logger.Info(
                    $"Updating already in scene spawned entity with ID: {entitySpawn.Id}, types: {entitySpawn.SpawningType}, {entitySpawn.SpawnedType}");
                _entityManager.SpawnEntity(entitySpawn);
            }

            foreach (var entityUpdate in alreadyInScene.EntityUpdateList) {
                Logger.Info($"Updating already in scene entity with ID: {entityUpdate.Id}");
                _entityManager.HandleEntityUpdate(entityUpdate, true);
            }

            foreach (var entityUpdate in alreadyInScene.ReliableEntityUpdateList) {
                Logger.Info($"Updating already in scene reliable entity data with ID: {entityUpdate.Id}");
                _entityManager.HandleReliableEntityUpdate(entityUpdate, true);
            }

            _entityManager.OnSceneInitialized();

            // Whether there were players in the scene or not, we have now determined whether
            // we are the scene host
            _sceneHostDetermined = true;
        }
    }

    /// <summary>
    /// Callback method for when another player enters our scene.
    /// </summary>
    /// <param name="enterSceneData">The ClientPlayerEnterScene packet data.</param>
    private void OnPlayerEnterScene(ClientPlayerEnterScene enterSceneData) {
        // Read ID from player data
        var id = enterSceneData.Id;

        Logger.Info($"Player {id} entered scene");

        if (!_playerData.TryGetValue(id, out var playerData)) {
            playerData = new ClientPlayerData(id, enterSceneData.Username);
            _playerData[id] = playerData;
        }

        // If both players enter at about the same time, this can still be about the visit before. Going back to that one made
        // the message that they left it remove them, although they are here again
        if (playerData.IsOldVisit(enterSceneData.Visit)) {
            Logger.Info($"  Player has entered again since then ({enterSceneData.Visit}, {playerData.SceneVisit}), ignoring");
            return;
        }

        playerData.IsInLocalScene = true;
        playerData.SceneVisit = enterSceneData.Visit;

        _playerManager.SpawnPlayer(
            playerData,
            enterSceneData.Username,
            enterSceneData.Position,
            enterSceneData.Scale,
            enterSceneData.Team,
            enterSceneData.SkinId,
            enterSceneData.SkinHash
        );
        _animationManager.UpdatePlayerAnimation(id, enterSceneData.AnimationClipId, 0);
        _roomManager.OnPlayerEnter(id);

        try {
            PlayerEnterSceneEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking PlayerEnterScene event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a player leaves our scene.
    /// </summary>
    /// <param name="data">The client player leave scene packet data.</param>
    private void OnPlayerLeaveScene(ClientPlayerLeaveScene data) {
        var id = data.Id;

        Logger.Info($"Player {id} left scene");

        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Info($"Could not find player data for player with ID {id}");
            return;
        }

        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != data.SceneName) {
            Logger.Info($"Player is leaving other scene than we are currently in ({data.SceneName}), ignoring");
            return;
        }

        // If a player enters the scene again right away, this can arrive after they are back
        if (playerData.IsInLocalScene && playerData.SceneVisit != data.Visit) {
            Logger.Info("Player has entered the scene again since then, ignoring");
            return;
        }

        _roomManager.OnPlayerLeave(id);

        // Recycle corresponding player
        _playerManager.RecyclePlayer(id);

        playerData.IsInLocalScene = false;
        foreach (Transform child in playerData.PlayerObject.transform) {
            foreach (Transform grandChild in child) {
                Object.Destroy(grandChild.gameObject);
            }
        }

        try {
            PlayerLeaveSceneEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Warn(
                $"Exception thrown while invoking PlayerLeaveScene event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a player update is received.
    /// </summary>
    /// <param name="playerUpdate">The PlayerUpdate packet data.</param>
    private void OnPlayerUpdate(PlayerUpdate playerUpdate) {
        // Update the values of the player objects in the packet
        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Position)) {
            _playerManager.UpdatePosition(playerUpdate.Id, playerUpdate.Position);
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Scale)) {
            _playerManager.UpdateScale(playerUpdate.Id, playerUpdate.Scale);
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.MapPosition)) {
            _mapManager.UpdatePlayerIcon(playerUpdate.Id, playerUpdate.MapPosition);
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Animation)) {
            foreach (var animationInfo in playerUpdate.AnimationInfos) {
                _animationManager.OnPlayerAnimationUpdate(
                    playerUpdate.Id,
                    animationInfo.ClipId,
                    animationInfo.Frame,
                    animationInfo.EffectInfo
                );
            }
        }
    }

    /// <summary>
    /// Callback method for when a player's map icon updates.
    /// </summary>
    /// <param name="playerMapUpdate">The PlayerMapUpdate packet data.</param>
    private void OnPlayerMapUpdate(PlayerMapUpdate playerMapUpdate) {
        _mapManager.UpdatePlayerHasIcon(playerMapUpdate.Id, playerMapUpdate.HasIcon);
    }
    
    /// <summary>
    /// Callback method for when an entity spawn is received.
    /// </summary>
    /// <param name="entitySpawn">The EntitySpawn packet data.</param>
    private void OnEntitySpawn(EntitySpawn entitySpawn) {
        if (!_fullSynchronisation) {
            return;
        }

        _entityManager.SpawnEntity(entitySpawn);
    }

    /// <summary>
    /// Callback method for when an entity update is received.
    /// </summary>
    /// <param name="entityUpdate">The EntityUpdate packet data.</param>
    private void OnEntityUpdate(EntityUpdate entityUpdate) {
        if (!_fullSynchronisation) {
            return;
        }

        // We only propagate entity updates to the entity manager if we have determined the scene host
        if (!_sceneHostDetermined) {
            return;
        }

        _entityManager.HandleEntityUpdate(entityUpdate);
    }

    /// <summary>
    /// Callback method for when a reliable entity update is received.
    /// </summary>
    /// <param name="entityUpdate">The ReliableEntityUpdate packet data.</param>
    private void OnReliableEntityUpdate(ReliableEntityUpdate entityUpdate) {
        if (!_fullSynchronisation) {
            return;
        }

        // We only propagate entity updates to the entity manager if we have determined the scene host
        if (!_sceneHostDetermined) {
            return;
        }

        _entityManager.HandleReliableEntityUpdate(entityUpdate);
    }
    
    /// <summary>
    /// Callback method for when a host transfer is received.
    /// </summary>
    /// <param name="hostTransfer">The HostTransfer packet data.</param>
    private void OnSceneHostTransfer(HostTransfer hostTransfer) {
        if (!_fullSynchronisation) {
            return;
        }

        Logger.Info($"Received scene host transfer for scene: {hostTransfer.SceneName}");

        var currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (currentScene != hostTransfer.SceneName) {
            Logger.Info($"  Current scene ({currentScene}) does not match scene for host transfer, ignoring");
            return;
        }

        // If everyone loads the same scene again, someone else may already be the scene host of the new visit
        if (hostTransfer.Visit != _sceneVisit) {
            Logger.Info("  The host transfer is for our last visit to the scene, ignoring");
            return;
        }
        
        _entityManager.BecomeSceneHost();
        _roomManager.OnBecomeSceneHost();
    }

    /// <summary>
    /// Callback method for when the server settings are updated by the server.
    /// </summary>
    /// <param name="update">The <see cref="ServerSettingsUpdate"/> packet data.</param>
    private void OnServerSettingsUpdated(ServerSettingsUpdate update) {
        var pvpChanged = false;
        var bodyDamageChanged = false;
        var displayNamesChanged = false;
        var alwaysShowMapChanged = false;
        var onlyCompassChanged = false;
        var teamsChanged = false;
        var allowSkinsChanged = false;

        var newServerSettings = update.ServerSettings;

        // Check whether the PvP state changed
        if (_serverSettings.IsPvpEnabled != newServerSettings.IsPvpEnabled) {
            pvpChanged = true;

            var message = $"PvP is now {(newServerSettings.IsPvpEnabled ? "enabled" : "disabled")}";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether the body damage state changed
        if (_serverSettings.IsBodyDamageEnabled != newServerSettings.IsBodyDamageEnabled) {
            bodyDamageChanged = true;

            var message =
                $"Body damage is now {(newServerSettings.IsBodyDamageEnabled ? "enabled" : "disabled")}";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether the always show map icons state changed
        if (_serverSettings.AlwaysShowMapIcons != newServerSettings.AlwaysShowMapIcons) {
            alwaysShowMapChanged = true;

            var message =
                $"Map icons are now{(newServerSettings.AlwaysShowMapIcons ? "" : " not")} always visible";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether the wayward compass broadcast state changed
        if (_serverSettings.OnlyBroadcastMapIconWithWaywardCompass !=
            newServerSettings.OnlyBroadcastMapIconWithWaywardCompass) {
            onlyCompassChanged = true;

            var message =
                $"Map icons are {(newServerSettings.OnlyBroadcastMapIconWithWaywardCompass ? "now only" : "not")} broadcast when wearing the Wayward Compass charm";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether the display names setting changed
        if (_serverSettings.DisplayNames != newServerSettings.DisplayNames) {
            displayNamesChanged = true;

            var message = $"Names are {(newServerSettings.DisplayNames ? "now" : "no longer")} displayed";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether the teams enabled setting changed
        if (_serverSettings.TeamsEnabled != newServerSettings.TeamsEnabled) {
            teamsChanged = true;

            var message = $"Teams are {(newServerSettings.TeamsEnabled ? "now" : "no longer")} enabled";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Check whether allow skins setting changed
        if (_serverSettings.AllowSkins != newServerSettings.AllowSkins) {
            allowSkinsChanged = true;

            var message = $"Skins are {(newServerSettings.AllowSkins ? "now" : "no longer")} enabled";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.IsGeoShared != newServerSettings.IsGeoShared) {
            var message = newServerSettings.IsGeoShared
                ? "Geo is now shared: everyone uses the same Geo"
                : "Geo is no longer shared: everyone has their own Geo again";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.KeepGeoOnDeath != newServerSettings.KeepGeoOnDeath && newServerSettings.IsGeoShared) {
            var message = newServerSettings.KeepGeoOnDeath
                ? "No Geo is lost when someone dies"
                : "When someone dies, the shared Geo goes in their shade";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.AreItemsShared != newServerSettings.AreItemsShared && _shareSaves) {
            var message = newServerSettings.AreItemsShared
                ? "Items are now shared: when one player finds something, everyone gets it"
                : "Items are no longer shared: everyone finds their own again";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // The kinds of shared items changed while the rule stayed on
        if (_serverSettings.AreItemsShared && newServerSettings.AreItemsShared && _shareSaves) {
            var oldKinds = _serverSettings.GetSharedItemKinds();
            var newKinds = newServerSettings.GetSharedItemKinds();
            var added = newKinds.Except(oldKinds).Select(GetRuleName).ToList();
            var removed = oldKinds.Except(newKinds).Select(GetRuleName).ToList();
            if (added.Count + removed.Count > 0) {
                var message = "Shared items:" +
                              (added.Count > 0 ? " now also " + string.Join(", ", added) + "." : "") +
                              (removed.Count > 0 ? " No longer " + string.Join(", ", removed) + "." : "");

                UiManager.InternalChatBox.AddMessage(message);
                Logger.Info(message);
            }

            string GetRuleName(string kind) =>
                typeof(ServerSettings).GetProperty(kind)?.GetCustomAttribute<ModMenuSettingAttribute>()?.Name ?? kind;
        }

        if (_serverSettings.IsEssenceShared != newServerSettings.IsEssenceShared && _shareSaves) {
            var message = newServerSettings.IsEssenceShared
                ? "Essence is now shared: everyone gets what one player collects"
                : "Essence is no longer shared: everyone collects their own again";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.ShowHealth != newServerSettings.ShowHealth) {
            var message = $"The health of other players is {(newServerSettings.ShowHealth ? "now" : "no longer")} shown";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.IsHealthShared != newServerSettings.IsHealthShared) {
            var message = newServerSettings.IsHealthShared
                ? "Health is now shared: everyone shares one pool of masks"
                : "Health is no longer shared: everyone has their own masks again";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.IsRandomized != newServerSettings.IsRandomized) {
            var message = $"Randomizer is {(newServerSettings.IsRandomized ? "on" : "off")} for the next new save. " +
                          "This world stays as it is.";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        if (_serverSettings.AllowEmotes != newServerSettings.AllowEmotes) {
            var message = $"Emotes are now {(newServerSettings.AllowEmotes ? "on" : "off")}";

            UiManager.InternalChatBox.AddMessage(message);
            Logger.Info(message);
        }

        // Update the settings so callbacks can read updated values
        _serverSettings.SetAllProperties(newServerSettings);
        // Call the event that the settings were updated
        ServerSettingsChangedEvent?.Invoke(newServerSettings);

        // Only update the player manager if the either PvP or body damage have been changed
        if (pvpChanged || bodyDamageChanged || displayNamesChanged) {
            _playerManager.OnServerSettingsUpdated(pvpChanged || bodyDamageChanged, displayNamesChanged);
        }

        if (alwaysShowMapChanged || onlyCompassChanged) {
            if (!_serverSettings.AlwaysShowMapIcons && !_serverSettings.OnlyBroadcastMapIconWithWaywardCompass) {
                _mapManager.RemoveAllIcons();
            }
        }

        // If the teams setting changed, we invoke the registered event handler if they exist
        if (teamsChanged) {
            // If the team setting was disabled, we reset all teams and call the event
            if (!_serverSettings.TeamsEnabled) {
                _playerManager.ResetAllTeams();
                
                TeamChangedEvent?.Invoke(Team.None);
            }

            // _uiManager.OnTeamSettingChange();
        }

        // If the allow skins setting changed, and it is no longer allowed, we reset all existing skins and call the
        // event
        if (allowSkinsChanged && !_serverSettings.AllowSkins) {
            _playerManager.ResetAllPlayerSkins();
            SkinClient.Clear();
            
            SkinChangedEvent?.Invoke(0);
        } else if (allowSkinsChanged) {
            SkinClient.UseChosenSkin();
            UpdateShownSkins();
        }
    }

    /// <summary>
    /// Show the skins of the other players again after the player changed whose they want to see.
    /// </summary>
    public void UpdateShownSkins() => _playerManager.UpdateShownSkins();

    /// <summary>
    /// Wear the skin with the given name.
    /// </summary>
    /// <param name="name">The name, or nothing for the default skin.</param>
    /// <returns>Whether there is such a skin. If not, the player keeps the one they have.</returns>
    public bool ChooseSkin(string name) {
        var skin = SkinManager.Skins.FirstOrDefault(installed => installed.Name == name);
        if (skin == null && name != "") {
            return false;
        }

        SkinClient.Choose(skin);
        return true;
    }

    /// <summary>
    /// Move the player with the given name in this room to a position right away.
    /// </summary>
    public void MovePlayer(string username, float x, float y) {
        foreach (var data in _playerData.Values) {
            if (data.Username == username && data.IsInLocalScene && data.PlayerContainer) {
                var transform = data.PlayerContainer.transform;
                transform.position = new Vector3(x, y, transform.position.z);
            }
        }
    }

    /// <summary>
    /// Whether anyone plays with us except the player with the given name.
    /// </summary>
    public bool HasPlayersExcept(string username) => _playerData.Values.Any(data => data.Username != username);

    /// <summary>
    /// Get the object of the player with the given name in this room, or null.
    /// </summary>
    public GameObject GetPlayerObject(string username) {
        foreach (var data in _playerData.Values) {
            if (data.Username == username) {
                return data.IsInLocalScene ? _playerManager.GetPlayerObject(data.Id) : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Callback method for when the Unity scene changes.
    /// </summary>
    /// <param name="oldScene">The old scene instance.</param>
    /// <param name="newScene">The new scene instance.</param>
    private void OnSceneChange(Scene oldScene, Scene newScene) {
        Logger.Info($"Scene changed from {oldScene.name} to {newScene.name}");
        Logger.Debug($"  Current scene: {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");

        if (newScene.handle == _sceneHandle) {
            Logger.Info("  The player was already put into this scene, so this was already handled");
            return;
        }

        ChangeScene(oldScene.name, newScene.handle);
    }

    /// <summary>
    /// Forget who was in the last scene and start a new visit. This has to happen before we tell the server that we entered.
    /// </summary>
    /// <param name="oldSceneName">The name of the last scene, or null if it is not known.</param>
    /// <param name="newSceneHandle">The handle of the new scene.</param>
    private void ChangeScene(string oldSceneName, int newSceneHandle) {
        _sceneHandle = newSceneHandle;
        _enteredSceneHandle = 0;
        _notEnteredStart = null;

        // Always recycle existing players, because we changed scenes
        _playerManager.RecycleAllPlayers();

        // For each known player set that they are not in our scene anymore
        foreach (var playerData in _playerData.Values) {
            playerData.IsInLocalScene = false;
        }

        var lastVisit = _sceneVisit;
        unchecked {
            _sceneVisit++;
        }

        // If we are not connected, there is nothing to send to
        if (!_netClient.IsConnected) {
            return;
        }

        // Reset the status of whether we determined the scene host or not
        _sceneHostDetermined = false;

        // If the old scene is a gameplay scene, we need to notify the server that we left
        if (!string.IsNullOrEmpty(oldSceneName) && !SceneUtil.IsNonGameplayScene(oldSceneName) && oldSceneName == _lastScene) {
            Logger.Debug("Left scene, sending to server");
            _netClient.UpdateManager.SetLeftScene(oldSceneName, lastVisit);
        }
    }

    /// <summary>
    /// Callback method on the HeroController#Update method.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The HeroController instance.</param>
    private void OnPlayerUpdate(On.HeroController.orig_Update orig, HeroController self) {
        // An error of another mod in here must not keep the position from being sent. The animations would still arrive, so
        // the others would see this player standing still at the start while they do everything
        try {
            orig(self);
        } finally {
            SendPosition();
            CheckEnteredScene();
        }
    }

    /// <summary>
    /// Tell the server which scene we are in if none of the usual ways to enter a scene did. The others would not see us there,
    /// and we would not see them.
    /// </summary>
    private void CheckEnteredScene() {
        var gameManager = global::GameManager.instance;
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.handle == _enteredSceneHandle || !_netClient.IsConnected || !HeroController.SilentInstance ||
            gameManager.gameState != GameState.PLAYING || gameManager.IsInSceneTransition ||
            SceneUtil.IsNonGameplayScene(scene.name)) {
            _notEnteredStart = null;
            return;
        }

        _notEnteredStart ??= Time.unscaledTime;
        if (Time.unscaledTime - _notEnteredStart < 1f) {
            return;
        }

        Logger.Warn($"The server was not told that we are in {scene.name}, telling it now");
        OnEnterScene();
    }

    /// <summary>
    /// Send the position and the scale of the local player if they changed.
    /// </summary>
    private void SendPosition() {
        // Ignore player position updates on non-gameplay scenes
        var currentSceneName = SceneUtil.GetCurrentSceneName();
        if (SceneUtil.IsNonGameplayScene(currentSceneName)) {
            return;
        }

        // If we are not connected, there is nothing to send to
        if (!_netClient.IsConnected) {
            return;
        }

        if (!HeroController.instance) {
            return;
        }

        var heroTransform = HeroController.instance.transform;

        var newPosition = heroTransform.position;
        // If the position changed since last check
        if (newPosition != _lastPosition) {
            // Update the last position, since it changed
            _lastPosition = newPosition;

            _netClient.UpdateManager.UpdatePlayerPosition(new Vector2(newPosition.x, newPosition.y));
        }

        var newScale = heroTransform.localScale;
        // If the scale changed since last check
        if (newScale != _lastScale) {
            _netClient.UpdateManager.UpdatePlayerScale(newScale.x > 0);

            // Update the last scale, since it changed
            _lastScale = newScale;
        }
    }

    /// <summary>
    /// Callback method for the local player enters a scene. Used to network to the server that a scene is entered.
    /// </summary>
    private void OnEnterScene() {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var sceneName = scene.name;

        Logger.Debug($"OnEnterScene, scene: {sceneName}");

        // After some cutscenes, such as the one after taking the King's Brand, the game puts the player into the scene before we
        // hear that the scene changed. The number of our visit would then only go up after it was sent, so the answer about who
        // else is in the scene was ignored, and the other players stayed invisible until entering another room
        if (scene.handle != _sceneHandle) {
            Logger.Info($"Entered scene {sceneName} before the scene change was noticed");
            ChangeScene(null, scene.handle);
        }

        // Entering twice would make the server and us disagree about who controls the enemies
        if (scene.handle == _enteredSceneHandle) {
            Logger.Info($"Already entered scene {sceneName}");
            return;
        }

        _lastScene = sceneName;
        _enteredSceneHandle = scene.handle;
        _notEnteredStart = null;

        // Set some default values for the packet variables in case we don't have a HeroController instance
        // This might happen when we are in a non-gameplay scene without the knight
        var position = Vector2.Zero;
        var scale = Vector3.zero;
        ushort animationClipId = 0;

        // If we do have a HeroController instance, use its values
        if (HeroController.instance) {
            var transform = HeroController.instance.transform;
            var transformPos = transform.position;

            position = new Vector2(transformPos.x, transformPos.y);
            scale = transform.localScale;
            animationClipId = (ushort) AnimationManager.GetCurrentAnimationClip();
        }

        Logger.Debug($"Sending EnterScene packet");

        _netClient.UpdateManager.SetEnterSceneData(
            SceneUtil.GetCurrentSceneName(),
            _sceneVisit,
            position,
            scale.x > 0,
            animationClipId
        );
    }

    /// <summary>
    /// Callback method for when a chat message is received.
    /// </summary>
    /// <param name="chatMessage">The ChatMessage packet data.</param>
    private void OnChatMessage(ChatMessage chatMessage) {
        UiManager.InternalChatBox.AddMessage(chatMessage.Message);
    }

    /// <summary>
    /// Callback method for when a player setting update is received.
    /// </summary>
    /// <param name="settingUpdate">The <see cref="ClientPlayerSettingUpdate"/> packet data.</param>
    private void OnPlayerSettingUpdate(ClientPlayerSettingUpdate settingUpdate) {
        if (settingUpdate.UpdateTypes.Contains(PlayerSettingUpdateType.Team)) {
            if (settingUpdate.Self) {
                _playerManager.OnPlayerTeamUpdate(true, settingUpdate.Team);
                
                TeamChangedEvent?.Invoke(settingUpdate.Team);
            } else {
                _playerManager.OnPlayerTeamUpdate(false, settingUpdate.Team, settingUpdate.Id);
            }
        }

        if (settingUpdate.UpdateTypes.Contains(PlayerSettingUpdateType.Skin)) {
            if (settingUpdate.Self) {
                _playerManager.OnPlayerSkinUpdate(true, settingUpdate.SkinId, settingUpdate.SkinHash);
                SkinClient.OnOwnSkinUpdate(settingUpdate.SkinId, settingUpdate.SkinHash);
                
                SkinChangedEvent?.Invoke(settingUpdate.SkinId);
            } else {
                _playerManager.OnPlayerSkinUpdate(
                    false,
                    settingUpdate.SkinId,
                    settingUpdate.SkinHash,
                    settingUpdate.Id
                );
                SkinClient.OnOthersChanged();
            }
        }
    }
    
    /// <summary>
    /// Callback method for when a player death packet is received.
    /// </summary>
    /// <param name="deathData">The GenericClientData packet data.</param>
    private void OnPlayerDeath(GenericClientData deathData) {
        _animationManager.OnPlayerDeath(deathData);
    }

    /// <summary>
    /// Callback method for when a save update is received.
    /// </summary>
    /// <param name="saveUpdate">The SaveUpdate packet data.</param>
    private void OnSaveUpdate(SaveUpdate saveUpdate) {
        if (!_shareSaves) {
            return;
        }

        _saveManager.UpdateSaveWithData(saveUpdate);
    }

    /// <summary>
    /// Callback method for when the net client is timed out.
    /// </summary>
    private void OnTimeout() {
        if (!_netClient.IsConnected) {
            return;
        }

        Logger.Info("Connection to server timed out, moving to main menu");

        const string message = "You are disconnected from the server (server timed out)";
        if (_uiManager.IsSelectingSaveSlot) {
            Disconnect();
            _uiManager.ReturnToMultiplayerMenuFromSaveSelection(message);
            return;
        }
        
        _uiManager.ReturnToMainMenuFromGame();
        
        UiManager.InternalChatBox.AddMessage(message);

        Disconnect();
    }

    /// <summary>
    /// Callback method for when the local user quits the application.
    /// </summary>
    private void OnApplicationQuit() {
        if (!_netClient.IsConnected) {
            return;
        }

        // Send a disconnect packet before exiting the application
        Logger.Debug("Sending PlayerDisconnect packet");
        _netClient.UpdateManager.SetPlayerDisconnect();
        _netClient.Disconnect();
    }

    #endregion

    #region IClientManager methods

    /// <inheritdoc />
    public IClientPlayer GetPlayer(ushort id) {
        return TryGetPlayer(id, out var player) ? player : null;
    }

    /// <inheritdoc />
    public bool TryGetPlayer(ushort id, out IClientPlayer player) {
        var found = _playerData.TryGetValue(id, out var playerData);
        player = playerData;

        return found;
    }

    /// <inheritdoc />
    public void ChangeTeam(Team team) {
    }

    /// <inheritdoc />
    public void ChangeSkin(byte skinId) {
    }

    #endregion
}
