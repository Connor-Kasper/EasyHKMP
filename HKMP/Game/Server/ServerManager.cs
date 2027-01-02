// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Hkmp.Animation;
using Hkmp.Api.Command;
using Hkmp.Api.Command.Server;
using Hkmp.Api.Eventing.ServerEvents;
using Hkmp.Api.Server;
using Hkmp.Eventing;
using Hkmp.Eventing.ServerEvents;
using Hkmp.Game.Client.Entity.Component;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Command.Server;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Server.Auth;
using Hkmp.Game.Server.Save;
using Hkmp.Game.Settings;
using Hkmp.Logging;
using Hkmp.Networking;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;
using Hkmp.Networking.Server;
using Hkmp.Util;

namespace Hkmp.Game.Server;

/// <summary>
/// Class that manages the server state (similar to ClientManager). For example the current scene of
/// each player, to prevent sending redundant traffic.
/// </summary>
internal abstract class ServerManager : IServerManager {
    #region Internal server manager variables and properties

    /// <summary>
    /// The maximum length of a username, for validation purposes in multiple places.
    /// </summary>
    public const int UsernameMaxLength = 20;
    
    /// <summary>
    /// The reply to players that use a command that is only for the host.
    /// </summary>
    public const string HostOnlyMessage = "Only the host can do that";

    /// <summary>
    /// The name of the authorized file.
    /// </summary>
    private const string AuthorizedFileName = "authorized.json";

    /// <summary>
    /// The maximum length of a username, for validation purposes in multiple places.
    /// </summary>
    public const int MaxUsernameLength = 20;

    /// <summary>
    /// The net server instance.
    /// </summary>
    private readonly NetServer _netServer;

    /// <summary>
    /// The packet manager instance for register and deregistering packet handlers.
    /// </summary>
    private readonly PacketManager _packetManager;

    /// <summary>
    /// Dictionary mapping player IDs to their server player data instances.
    /// </summary>
    private readonly ConcurrentDictionary<ushort, ServerPlayerData> _playerData;

    private readonly ConcurrentDictionary<ServerEntityKey, ServerEntityData> _entityData;
    
    /// <summary>
    /// The white-list for managing player logins.
    /// </summary>
    private readonly WhiteList _whiteList;

    /// <summary>
    /// Authorized list for managing player permission.
    /// </summary>
    private readonly AuthKeyList _authorizedList;

    /// <summary>
    /// The name of the variable for the number of defeated dreamers.
    /// </summary>
    private const string GuardiansDefeatedName = "guardiansDefeated";

    /// <summary>
    /// The names of the variables for each defeated dreamer.
    /// </summary>
    private static readonly string[] GuardianNames = ["lurienDefeated", "hegemolDefeated", "monomonDefeated"];

    /// <summary>
    /// The authentication key of the player that hosts the server from their game, or null if there is none.
    /// </summary>
    private string _hostKey;

    /// <summary>
    /// The list of banned users.
    /// </summary>
    private readonly BanList _banList;

    /// <summary>
    /// The server settings.
    /// </summary>
    public readonly ServerSettings InternalServerSettings;

    /// <summary>
    /// The server command manager instance.
    /// </summary>
    protected readonly ServerCommandManager CommandManager;

    /// <summary>
    /// The addon manager instance.
    /// </summary>
    protected readonly ServerAddonManager AddonManager;

    /// <summary>
    /// Whether full synchronisation is enabled for the server.
    /// </summary>
    protected bool FullSynchronisation;

    /// <summary>
    /// Whether every player has their own bosses, while normal enemies are shared with <see cref="FullSynchronisation"/>.
    /// </summary>
    protected bool OwnBosses;

    /// <summary>
    /// Whether full synchronisation includes save data. If not, players keep to their own save files. Can only change
    /// while the server is not running.
    /// </summary>
    protected bool ShareSaves = true;

    /// <summary>
    /// What players were already told about since the server started, so they are told once. See <see cref="OnUnlock"/>.
    /// </summary>
    private readonly HashSet<string> _announced = [];

    /// <summary>
    /// Lock for the save data, which changes on the networking thread while it can be saved on another.
    /// </summary>
    protected readonly object SaveDataLock = new object();

    /// <summary>
    /// The save data for the server. The instance will be created in the constructor and is passed around to other
    /// objects. Therefore, it should not change instances.
    /// </summary>
    protected ServerSaveData ServerSaveData;

    /// <summary>
    /// Handles the rule Shared Geo.
    /// </summary>
    protected readonly SharedGeo SharedGeo;

    /// <summary>
    /// Handles the mode Shared Health.
    /// </summary>
    protected readonly SharedHealth SharedHealth;

    /// <summary>
    /// Keeps track of the items that players find if those are shared.
    /// </summary>
    protected readonly SharedItems SharedItems;

    #endregion
    
    #region Internal server manager commands

    /// <summary>
    /// The list command.
    /// </summary>
    private readonly IServerCommand _listCommand;
    /// <summary>
    /// The whitelist command.
    /// </summary>
    private readonly IServerCommand _whiteListCommand;
    /// <summary>
    /// The authorize command.
    /// </summary>
    private readonly IServerCommand _authorizeCommand;
    /// <summary>
    /// The announce command.
    /// </summary>
    private readonly IServerCommand _announceCommand;
    /// <summary>
    /// The ban command.
    /// </summary>
    private readonly IServerCommand _banCommand;
    /// <summary>
    /// The kick command.
    /// </summary>
    private readonly IServerCommand _kickCommand;
    /// <summary>
    /// The team command.
    /// </summary>
    private readonly IServerCommand _teamCommand;
    /// <summary>
    /// The skin command.
    /// </summary>
    private readonly IServerCommand _skinCommand;

    /// <summary>
    /// Gives players the skins of others.
    /// </summary>
    private readonly SkinRelay _skinRelay;
    /// <summary>
    /// The copy save command.
    /// </summary>
    private readonly IServerCommand _copySaveCommand;
    
    #endregion

    #region IServerManager properties

    /// <inheritdoc />
    public IReadOnlyCollection<IServerPlayer> Players => new List<IServerPlayer>(_playerData.Values);

    /// <inheritdoc />
    public IServerSettings ServerSettings => InternalServerSettings;

    /// <inheritdoc />
    public event Action<IServerPlayer> PlayerConnectEvent;

    /// <inheritdoc />
    public event Action<IServerPlayer> PlayerDisconnectEvent;

    /// <inheritdoc />
    public event Action<IServerPlayer> PlayerEnterSceneEvent;

    /// <inheritdoc />
    public event Action<IServerPlayer> PlayerLeaveSceneEvent;

    /// <inheritdoc />
    public event Action<IPlayerChatEvent> PlayerChatEvent;

    #endregion

    /// <summary>
    /// Constructs the server manager.
    /// </summary>
    /// <param name="netServer">The net server instance.</param>
    /// <param name="packetManager">The packet manager instance.</param>
    /// <param name="serverSettings">The server settings.</param>
    protected ServerManager(
        NetServer netServer,
        PacketManager packetManager,
        ServerSettings serverSettings
    ) {
        _netServer = netServer;
        _packetManager = packetManager;
        InternalServerSettings = serverSettings;
        _playerData = new ConcurrentDictionary<ushort, ServerPlayerData>();
        _entityData = new ConcurrentDictionary<ServerEntityKey, ServerEntityData>();

        CommandManager = new ServerCommandManager();
        var eventAggregator = new EventAggregator();

        var serverApi = new ServerApi(this, CommandManager, _netServer, eventAggregator);
        AddonManager = new ServerAddonManager(serverApi);

        ServerSaveData = new ServerSaveData();
        SharedHealth = new SharedHealth(
            () => _playerData.Values,
            (id, roomEvent) => _netServer.GetUpdateManagerForClient(id)?.AddRoomEvent(roomEvent)
        );
        SharedGeo = new SharedGeo(
            () => _playerData.Values,
            (id, roomEvent) => _netServer.GetUpdateManagerForClient(id)?.AddRoomEvent(roomEvent),
            () => ServerSaveData
        );
        SharedItems = new SharedItems(
            () => _playerData.Values,
            (id, roomEvent) => _netServer.GetUpdateManagerForClient(id)?.AddRoomEvent(roomEvent),
            () => ServerSaveData,
            isBoss => !FullSynchronisation || OwnBosses && isBoss
        );

        _skinRelay = new SkinRelay(
            id => _netServer.GetUpdateManagerForClient(id),
            hash => _playerData.Values.Where(player => player.SkinHash == hash).Select(player => player.Id),
            () => ServerSettings.AllowSkins
        );

        // Load the lists
        _whiteList = WhiteList.LoadFromFile();
        _authorizedList = AuthKeyList.LoadFromFile(AuthorizedFileName);
        _banList = BanList.LoadFromFile();
        
        _listCommand = new ListCommand(this);
        _whiteListCommand = new WhiteListCommand(_whiteList, this);
        _authorizeCommand = new AuthorizeCommand(_authorizedList, this);
        _announceCommand = new AnnounceCommand(_playerData, _netServer);
        _banCommand = new BanCommand(_banList, this);
        _kickCommand = new KickCommand(this);
        _teamCommand = new TeamCommand(this);
        _skinCommand = new SkinCommand(this);
        _copySaveCommand = new CopySaveCommand(this, ServerSaveData);
    }

    #region Internal server manager methods

    /// <summary>
    /// Initializes the server manager.
    /// </summary>
    public virtual void Initialize() {
        // Register a timeout handler
        _netServer.ClientTimeoutEvent += OnClientTimeout;

        // Register server shutdown handler
        _netServer.ShutdownEvent += OnServerShutdown;

        // Register a handler for when a client wants to connect
        _netServer.ConnectionRequestEvent += OnConnectionRequest;
    }

    /// <summary>
    /// Register the default server commands.
    /// </summary>
    protected virtual void RegisterCommands() {
        CommandManager.RegisterCommand(_listCommand);
        CommandManager.RegisterCommand(_whiteListCommand);
        CommandManager.RegisterCommand(_authorizeCommand);
        CommandManager.RegisterCommand(_announceCommand);
        CommandManager.RegisterCommand(_banCommand);
        CommandManager.RegisterCommand(_kickCommand);
        CommandManager.RegisterCommand(_teamCommand);
        CommandManager.RegisterCommand(_skinCommand);

        if (ShareSaves) {
            CommandManager.RegisterCommand(_copySaveCommand);
        }
    }

    /// <summary>
    /// Deregister the default server commands.
    /// </summary>
    protected virtual void DeregisterCommands() {
        CommandManager.DeregisterCommand(_listCommand);
        CommandManager.DeregisterCommand(_whiteListCommand);
        CommandManager.DeregisterCommand(_authorizeCommand);
        CommandManager.DeregisterCommand(_announceCommand);
        CommandManager.DeregisterCommand(_banCommand);
        CommandManager.DeregisterCommand(_kickCommand);
        CommandManager.DeregisterCommand(_teamCommand);
        CommandManager.DeregisterCommand(_skinCommand);

        if (ShareSaves) {
            CommandManager.DeregisterCommand(_copySaveCommand);
        }
    }

    /// <summary>
    /// Register the packet handlers for handling incoming packet data.
    /// </summary>
    private void RegisterPacketHandlers() {
        Logger.Debug("Registering packet handlers");
        
        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerEnterScene>(
            ServerUpdatePacketId.PlayerEnterScene,
            OnClientEnterScene
        );
        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerLeaveScene>(
            ServerUpdatePacketId.PlayerLeaveScene,
            OnClientLeaveScene
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerUpdate>(
            ServerUpdatePacketId.PlayerUpdate,
            OnPlayerUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerMapUpdate>(
            ServerUpdatePacketId.PlayerMapUpdate,
            OnPlayerMapUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler(
            ServerUpdatePacketId.PlayerDisconnect,
            OnPlayerDisconnect
        );
        _packetManager.RegisterServerUpdatePacketHandler(
            ServerUpdatePacketId.PlayerDeath,
            OnPlayerDeath
        );
        _packetManager.RegisterServerUpdatePacketHandler<ChatMessage>(
            ServerUpdatePacketId.ChatMessage,
            OnChatMessage
        );
        _packetManager.RegisterServerUpdatePacketHandler<ServerSettingsUpdate>(
            ServerUpdatePacketId.ServerSettings,
            OnServerSettingsUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<ServerPlayerSettingUpdate>(
            ServerUpdatePacketId.PlayerSetting,
            OnPlayerSettingUpdate
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerHealth>(
            ServerUpdatePacketId.PlayerHealth,
            OnPlayerHealth
        );
        _packetManager.RegisterServerUpdatePacketHandler<PlayerEmote>(
            ServerUpdatePacketId.PlayerEmote,
            OnPlayerEmote
        );
        _packetManager.RegisterServerUpdatePacketHandler<RoomEvent>(
            ServerUpdatePacketId.RoomEvent,
            OnRoomEvent
        );

        _packetManager.RegisterServerUpdatePacketHandler<SkinRequest>(
            ServerUpdatePacketId.SkinRequest,
            _skinRelay.OnRequest
        );
        _packetManager.RegisterServerUpdatePacketHandler<SkinChunk>(
            ServerUpdatePacketId.SkinChunk,
            _skinRelay.OnChunk
        );

        if (FullSynchronisation) {
            _packetManager.RegisterServerUpdatePacketHandler<EntitySpawn>(
                ServerUpdatePacketId.EntitySpawn,
                OnEntitySpawn
            );
            _packetManager.RegisterServerUpdatePacketHandler<EntityUpdate>(
                ServerUpdatePacketId.EntityUpdate,
                OnEntityUpdate
            );
            _packetManager.RegisterServerUpdatePacketHandler<ReliableEntityUpdate>(
                ServerUpdatePacketId.ReliableEntityUpdate,
                OnReliableEntityUpdate
            );
            _packetManager.RegisterServerUpdatePacketHandler<PantheonProgress>(
                ServerUpdatePacketId.PantheonProgress,
                OnPantheonProgress
            );
        }

        if (ShareSaves) {
            _packetManager.RegisterServerUpdatePacketHandler<SaveUpdate>(
                ServerUpdatePacketId.SaveUpdate,
                OnSaveUpdate
            );
        }
    }

    /// <summary>
    /// Deregister the packet handlers for handling incoming packet data.
    /// </summary>
    private void DeregisterPacketHandlers() {
        Logger.Debug("Deregistering packet handlers");
        
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerEnterScene);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerLeaveScene);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerMapUpdate);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerDisconnect);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerDeath);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.ChatMessage);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.ServerSettings);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerSetting);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.RoomEvent);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerHealth);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PlayerEmote);

        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.SkinRequest);
        _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.SkinChunk);

        if (FullSynchronisation) {
            _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.EntitySpawn);
            _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.EntityUpdate);
            _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.ReliableEntityUpdate);
            _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.PantheonProgress);
        }

        if (ShareSaves) {
            _packetManager.DeregisterServerUpdatePacketHandler(ServerUpdatePacketId.SaveUpdate);
        }
    }

    /// <summary>
    /// Starts a server with the given port.
    /// </summary>
    /// <param name="port">The port the server should run on.</param>
    /// <param name="fullSynchronisation">Whether full synchronisation should be enabled.</param>
    public virtual void Start(int port, bool fullSynchronisation) {
        // Stop existing server
        if (_netServer.IsStarted) {
            Logger.Info("Server was running, shutting it down before starting");
            Stop();
        }

        _kickedPlayers.Clear();
        _sessionKeys.Clear();

        FullSynchronisation = fullSynchronisation;
        lock (SaveDataLock) {
            _announced.Clear();
        }

        SharedGeo.Start(ShareSaves && InternalServerSettings.IsGeoShared);
        SharedHealth.Start(InternalServerSettings.IsHealthShared);
        SharedItems.Start(
            ShareSaves ? InternalServerSettings.GetSharedItemKinds() : [],
            ShareSaves && InternalServerSettings.IsEssenceShared
        );
        
        RegisterCommands();
        RegisterPacketHandlers();

        // Nothing of an earlier session, also not what came in while it stopped
        _entityData.Clear();

        try {
            // Start server again with given port
            _netServer.Start(port);
        } catch {
            DeregisterCommands();
            DeregisterPacketHandlers();
            throw;
        }
    }

    /// <summary>
    /// Stops the currently running server.
    /// </summary>
    public void Stop() {
        if (_netServer.IsStarted) {
            // Before shutting down, send TCP packets to all clients indicating
            // that the server is shutting down
            _netServer.SetDataForAllClients(updateManager => {
                updateManager.SetDisconnect(DisconnectReason.Shutdown);
            });

            _netServer.Stop();
            
            DeregisterCommands();
            DeregisterPacketHandlers();
        }
    }

    /// <summary>
    /// Authorizes the authentication key of the player that hosts the server.
    /// </summary>
    /// <param name="authKey">The authentication key to authorize.</param>
    public void AuthorizeKey(string authKey) {
        _hostKey = authKey;
        _authorizedList.Add(authKey);
    }

    /// <summary>
    /// Allow or disallow a player to change rules and use commands, and tell them about it.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="isAllowed">Whether the player is allowed to.</param>
    protected void SetPermission(ushort id, bool isAllowed) {
        if (!_playerData.TryGetValue(id, out var playerData) || playerData.AuthKey == _hostKey) {
            return;
        }

        if (isAllowed) {
            _authorizedList.Add(playerData.AuthKey);
            SendMessage(id, "The host allowed you to change Game Rules and use commands.");
        } else {
            _authorizedList.Remove(playerData.AuthKey);
            SendMessage(id, "The host no longer allows you to change Game Rules.");
        }

        SendRulePermission(playerData);
    }

    /// <summary>
    /// Tell a player whether they may change the Game Rules, so their menu only lets them change what the server accepts.
    /// </summary>
    private void SendRulePermission(ServerPlayerData playerData) =>
        _netServer.GetUpdateManagerForClient(playerData.Id)?.AddRoomEvent(new RoomEvent {
            Type = RoomEventType.RulePermission,
            Key = playerData.IsAuthorized ? 1 : 0
        });

    /// <summary>
    /// Tell the connected players with the given auth key whether they may change the Game Rules, after a command
    /// changed it.
    /// </summary>
    internal void SendRulePermission(string authKey) {
        foreach (var playerData in _playerData.Values.Where(playerData => playerData.AuthKey == authKey)) {
            SendRulePermission(playerData);
        }
    }

    /// <summary>
    /// Whether the given chat message is a command that only the host itself can use: giving permissions, or removing the
    /// host.
    /// </summary>
    private bool IsHostOnlyCommand(string message) {
        // This has to see the same words as the command itself
        var words = CommandManager.GetArguments(message);
        if (words.Length == 0) {
            return false;
        }

        switch (words[0]) {
            case "/auth" or "/deauth" or "/authorize" or "/deauthorize":
                return true;
            case "/kick" or "/ban" or "/banip" or "/copysave":
                var host = _playerData.Values.FirstOrDefault(player => player.AuthKey == _hostKey);
                return host != null && words.Skip(1).Any(word =>
                    word == _hostKey ||
                    word == host.IpAddressString ||
                    word.Equals(host.Username, StringComparison.OrdinalIgnoreCase)
                );
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether this game hosts the server.
    /// </summary>
    public bool IsRunning => _netServer.IsStarted;

    /// <summary>
    /// Whether the given key is the key of the player that hosts. A standalone server does not have a host.
    /// </summary>
    public bool IsHostKey(string authKey) => _hostKey != null && authKey == _hostKey;

    /// <summary>
    /// The addresses and keys of the players that were kicked since the server started.
    /// </summary>
    private readonly ConcurrentDictionary<string, bool> _kickedPlayers = new();

    /// <summary>
    /// The keys of all players that joined since the server started.
    /// </summary>
    private readonly ConcurrentDictionary<string, bool> _sessionKeys = new();

    /// <summary>
    /// Whether the given address is the one that the host itself connects from.
    /// </summary>
    public bool IsHostAddress(string address) => _hostKey != null && address != null && (
        IPAddress.TryParse(address, out var ipAddress) && IPAddress.IsLoopback(ipAddress) ||
        _playerData.Values.Any(player => player.AuthKey == _hostKey && player.IpAddressString == address)
    );

    /// <summary>
    /// Whether the sender of a command may do what is only for the host. On a standalone server, that is everyone who may
    /// use the command.
    /// </summary>
    public bool IsHost(ICommandSender commandSender) =>
        _hostKey == null || commandSender is not IPlayerCommandSender player ||
        _playerData.TryGetValue(player.Id, out var playerData) && playerData.AuthKey == _hostKey;

    /// <summary>
    /// Called when the server settings are updated, and need to be broadcast.
    /// </summary>
    public void OnUpdateServerSettings() {
        if (!_netServer.IsStarted) {
            return;
        }

        _netServer.SetDataForAllClients(updateManager => { updateManager.UpdateServerSettings(InternalServerSettings); });

        if (!InternalServerSettings.AllowSkins) {
            // Players send their skin again when skins are allowed again
            foreach (var playerData in _playerData.Values) {
                playerData.SkinId = 0;
                playerData.SkinHash = null;
            }

            _skinRelay.RemoveUnused();
        }

        lock (SaveDataLock) {
            SharedGeo.SetOn(ShareSaves && InternalServerSettings.IsGeoShared);
            SharedItems.SetOn(
                ShareSaves ? InternalServerSettings.GetSharedItemKinds() : [],
                ShareSaves && InternalServerSettings.IsEssenceShared
            );
        }

        SharedHealth.SetOn(InternalServerSettings.IsHealthShared);
    }

    /// <summary>
    /// Callback method for when a player enters a scene.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerEnterScene">The ServerPlayerEnterScene packet data.</param>
    private void OnClientEnterScene(ushort id, ServerPlayerEnterScene playerEnterScene) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received EnterScene data from {id}, but player is not in mapping");
            return;
        }

        var newSceneName = playerEnterScene.NewSceneName;

        Logger.Info($"Received EnterScene data from ({id}, {playerData.Username}), new scene: {newSceneName}");

        // Otherwise, the player would be in the wrong scene for everyone, and not be seen until they enter another one
        if (playerData.IsOldVisit(playerEnterScene.Visit)) {
            Logger.Info("  Player has entered another scene since then, ignoring");
            return;
        }

        // The leave scene data may arrive later, and is not sent for some scenes. If the player is still the scene host of
        // the old scene, the status would otherwise be mixed up with the new scene. That scene can also be the same one, entered again
        if (playerData.CurrentScene.Length > 0 &&
            (playerData.CurrentScene != newSceneName || playerData.SceneVisit != playerEnterScene.Visit)) {
            OnClientLeaveScene(id, new ServerPlayerLeaveScene {
                SceneName = playerData.CurrentScene,
                Visit = playerData.SceneVisit
            });
        }

        // Store it in their PlayerData object
        // The position goes first, so the old position can't be stored as a location in the new scene
        playerData.Position = playerEnterScene.Position;
        playerData.CurrentScene = newSceneName;
        playerData.SceneVisit = playerEnterScene.Visit;
        playerData.Scale = playerEnterScene.Scale;
        playerData.AnimationId = playerEnterScene.AnimationClipId;

        OnClientEnterScene(playerData);
        SendSkins(playerData);
        SendMapIcons(playerData);
        SendRulePermission(playerData);

        lock (SaveDataLock) {
            SharedGeo.OnEnterScene(playerData);
            if (ShareSaves) {
                SharedItems.OnEnterScene(playerData);
            }
        }

        try {
            PlayerEnterSceneEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerEnterScene event:\n{e}");
        }
    }

    /// <summary>
    /// Tell a player who enters a scene who has a map icon and where it is. The others only send it when it changes, so a
    /// player who just joined would not see the icons that were already there.
    /// </summary>
    /// <param name="playerData">The data of the player who entered a scene.</param>
    private void SendMapIcons(ServerPlayerData playerData) {
        var updateManager = _netServer.GetUpdateManagerForClient(playerData.Id);
        if (updateManager == null) {
            return;
        }

        foreach (var other in _playerData.Values.Where(other => other.Id != playerData.Id && other.HasMapIcon)) {
            updateManager.UpdatePlayerMapIcon(other.Id, true);
            if (other.MapPosition != null) {
                updateManager.UpdatePlayerMapPosition(other.Id, other.MapPosition);
            }
        }
    }

    /// <summary>
    /// Tell a player who just joined which skins the others use, so they can get them before they meet.
    /// </summary>
    /// <param name="playerData">The data of the player who joined.</param>
    private void SendSkins(ServerPlayerData playerData) {
        if (playerData.KnowsSkins) {
            return;
        }

        playerData.KnowsSkins = true;

        foreach (var other in _playerData.Values.Where(other => other.Id != playerData.Id && other.SkinId != 0)) {
            _netServer.GetUpdateManagerForClient(playerData.Id)?.AddOtherPlayerSettingUpdateData(
                other.Id,
                skinId: other.SkinId,
                skinHash: other.SkinHash
            );
        }
    }

    /// <summary>
    /// Method that handles a player entering a scene.
    /// </summary>
    /// <param name="playerData">The ServerPlayerData corresponding to the player.</param>
    private void OnClientEnterScene(ServerPlayerData playerData) {
        var enterSceneList = new List<ClientPlayerEnterScene>();
        var sceneTag = SceneTag.Get(playerData.CurrentScene);
        var alreadyPlayersInScene = false;

        // Edge case where the scene of the player is empty (uninitialized) and we don't want to match with other
        // uninitialized players. Otherwise, it causes issues where other parts of the player data for other players
        // could be null and result in NREs further down the line
        if (string.IsNullOrEmpty(playerData.CurrentScene)) {
            _netServer.GetUpdateManagerForClient(playerData.Id)?.AddPlayerAlreadyInSceneData(
                sceneTag,
                playerData.SceneVisit,
                enterSceneList
            );
        }

        foreach (var idPlayerDataPair in _playerData) {
            // Skip source player
            if (idPlayerDataPair.Key == playerData.Id) {
                continue;
            }

            var otherPlayerData = idPlayerDataPair.Value;

            // Send the packet to all clients on the new scene
            // to indicate that this client has entered their scene
            if (otherPlayerData.CurrentScene.Equals(playerData.CurrentScene)) {
                Logger.Debug($"Sending EnterScene data to {idPlayerDataPair.Key}");

                _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?.AddPlayerEnterSceneData(
                    playerData.Id,
                    playerData.Username,
                    playerData.Position,
                    playerData.Scale,
                    playerData.Team,
                    playerData.SkinId,
                    playerData.SkinHash,
                    playerData.AnimationId,
                    playerData.SceneVisit
                );

                Logger.Debug($"Sending that {idPlayerDataPair.Key} is already in scene to {playerData.Id}");

                alreadyPlayersInScene = true;

                // Also send a packet to the client that switched scenes,
                // notifying that these players are already in this new scene.
                enterSceneList.Add(new ClientPlayerEnterScene {
                    Id = idPlayerDataPair.Key,
                    Username = otherPlayerData.Username,
                    Position = otherPlayerData.Position,
                    Scale = otherPlayerData.Scale,
                    Team = otherPlayerData.Team,
                    SkinId = otherPlayerData.SkinId,
                    SkinHash = otherPlayerData.SkinHash,
                    AnimationClipId = otherPlayerData.AnimationId,
                    Visit = otherPlayerData.SceneVisit
                });
            }
        }

        var entitySpawnList = new List<EntitySpawn>();
        var entityUpdateList = new List<EntityUpdate>();
        var reliableEntityUpdateList = new List<ReliableEntityUpdate>();

        if (FullSynchronisation) {
            foreach (var keyDataPair in _entityData) {
                var entityKey = keyDataPair.Key;

                // Check which entities are actually in the scene that the player is entering
                if (!entityKey.Scene.Equals(playerData.CurrentScene)) {
                    continue;
                }

                var entityData = keyDataPair.Value;
                if (entityData.Spawned) {
                    Logger.Info(
                        $"Sending that entity '{entityKey.EntityId}' has spawned in the scene to '{playerData.Id}'");

                    var entitySpawn = new EntitySpawn {
                        Id = entityKey.EntityId,
                        Scene = sceneTag,
                        SpawningType = entityData.SpawningType,
                        SpawnedType = entityData.SpawnedType
                    };

                    entitySpawnList.Add(entitySpawn);
                }

                Logger.Info($"Sending that entity '{entityKey.EntityId}' is already in scene to '{playerData.Id}'");

                var entityUpdate = new EntityUpdate {
                    Id = entityKey.EntityId,
                    Scene = sceneTag
                };

                if (entityData.Position != null) {
                    entityUpdate.UpdateTypes.Add(EntityUpdateType.Position);
                    entityUpdate.Position = entityData.Position;
                }

                if (!entityData.Scale.IsEmpty) {
                    entityUpdate.UpdateTypes.Add(EntityUpdateType.Scale);
                    entityUpdate.Scale = entityData.Scale;
                }

                if (entityData.AnimationId.HasValue) {
                    entityUpdate.UpdateTypes.Add(EntityUpdateType.Animation);

                    entityUpdate.AnimationId = entityData.AnimationId.Value;
                    entityUpdate.AnimationWrapMode = entityData.AnimationWrapMode;
                    entityUpdate.AnimationFrame = entityData.AnimationFrame;
                }

                var reliableEntityUpdate = new ReliableEntityUpdate {
                    Id = entityKey.EntityId,
                    Scene = sceneTag
                };

                if (entityData.IsActive.HasValue) {
                    reliableEntityUpdate.UpdateTypes.Add(EntityUpdateType.Active);
                    reliableEntityUpdate.IsActive = entityData.IsActive.Value;
                }

                // What the entity did just before, such as the roar of a boss that is still to be heard. These go before
                // the stored state below, which is newer: a child that an old action turned on and the game turned off
                // again since then (without an action that is sent) must end up off
                AddRecentAction(entityData, null);
                foreach (var (time, data) in entityData.RecentActions) {
                    var recentAction = new EntityNetworkData { Type = EntityComponentType.RecentFsm };
                    recentAction.Packet.Write((ushort) (RecentActionClock.ElapsedMilliseconds - time));
                    recentAction.Packet.Write(data);

                    reliableEntityUpdate.UpdateTypes.Add(EntityUpdateType.Data);
                    reliableEntityUpdate.GenericData.Add(recentAction);
                }

                if (entityData.GenericData.Count > 0) {
                    reliableEntityUpdate.UpdateTypes.Add(EntityUpdateType.Data);
                    reliableEntityUpdate.GenericData.AddRange(entityData.GenericData);
                }

                if (entityData.HostFsmData.Count > 0) {
                    reliableEntityUpdate.UpdateTypes.Add(EntityUpdateType.HostFsm);

                    foreach (var pair in entityData.HostFsmData) {
                        reliableEntityUpdate.HostFsmData[pair.Key] = pair.Value;
                    }
                }

                entityUpdateList.Add(entityUpdate);
                reliableEntityUpdateList.Add(reliableEntityUpdate);
            }

            if (!alreadyPlayersInScene) {
                Logger.Debug($"No players already in scene, making {playerData.Id} the scene host");
                playerData.IsSceneHost = true;
            }
        }

        // Entities need to spawn in the order in which they were made, because they can be spawned by each other
        entitySpawnList.Sort((first, second) => first.Id.CompareTo(second.Id));

        _netServer.GetUpdateManagerForClient(playerData.Id)?.AddPlayerAlreadyInSceneData(
            sceneTag,
            playerData.SceneVisit,
            enterSceneList,
            entitySpawnList,
            entityUpdateList,
            reliableEntityUpdateList,
            FullSynchronisation && !alreadyPlayersInScene
        );
    }

    /// <summary>
    /// The clock for the times of <see cref="ServerEntityData.RecentActions"/>.
    /// </summary>
    private static readonly System.Diagnostics.Stopwatch RecentActionClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// Whether a health of an enemy is older than the one that is stored: from an earlier life of the enemy (the byte after
    /// the health), or sent while it was alive but arriving late or resent after its death. Players that enter the room
    /// later would see the enemy alive again.
    /// </summary>
    private static bool IsOlderHealth(ServerEntityData entityData, Packet data) {
        var stored = entityData.GenericData.Find(d => d.Type == EntityComponentType.Health)?.Packet.ToArray();
        var received = data.ToArray();
        if (stored == null || stored.Length < 5 || received.Length < 5) {
            return false;
        }

        var lifeDiff = (sbyte) (received[4] - stored[4]);
        if (lifeDiff != 0) {
            return lifeDiff < 0;
        }

        const int deadHealth = -1000;
        return BitConverter.ToInt32(stored, 0) == deadHealth && BitConverter.ToInt32(received, 0) != deadHealth;
    }

    /// <summary>
    /// Remember an FSM action of an entity for a few seconds, and forget older ones.
    /// </summary>
    /// <param name="entityData">The data of the entity.</param>
    /// <param name="data">The data of the action, or null to only forget older ones.</param>
    private static void AddRecentAction(ServerEntityData entityData, byte[] data) {
        var now = RecentActionClock.ElapsedMilliseconds;
        entityData.RecentActions.RemoveAll(action => now - action.Time > 5000);

        if (data != null) {
            // At most 50, and the newest are kept: those are what a player who enters now should still see and hear
            if (entityData.RecentActions.Count >= 50) {
                entityData.RecentActions.RemoveAt(0);
            }

            entityData.RecentActions.Add((now, data));
        }
    }

    /// <summary>
    /// Callback method for when a player leaves a scene.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerLeaveScene">The leave scene data for the player.</param>
    private void OnClientLeaveScene(ushort id, ServerPlayerLeaveScene playerLeaveScene) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received LeaveScene data from {id}, but player is not in mapping");
            return;
        }

        // This was already handled when the player entered their current scene
        if (playerData.CurrentScene.Length > 0 &&
            (playerData.CurrentScene != playerLeaveScene.SceneName || playerData.SceneVisit != playerLeaveScene.Visit)) {
            Logger.Info($"Received LeaveScene data from {id} for '{playerLeaveScene.SceneName}', but player has left it already");
            return;
        }

        HandlePlayerLeaveScene(id, false, playerLeaveScene.SceneName);

        try {
            PlayerLeaveSceneEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerLeaveScene event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a player update is received.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerUpdate">The PlayerUpdate packet data.</param>
    private void OnPlayerUpdate(ushort id, PlayerUpdate playerUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Position)) {
            // Before moving away, the old position may have been a safe place
            RecordLocation(playerData);
            playerData.Position = playerUpdate.Position;

            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.UpdatePlayerPosition(id, playerUpdate.Position);
                }
            );
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Scale)) {
            playerData.Scale = playerUpdate.Scale;

            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => { _netServer.GetUpdateManagerForClient(otherId)?.UpdatePlayerScale(id, playerUpdate.Scale); }
            );
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.MapPosition)) {
            playerData.MapPosition = playerUpdate.MapPosition;

            // If the player does not have an active map icon, we do not send the map position update
            if (!playerData.HasMapIcon) {
                return;
            }

            // If the map icons need to be broadcast, we add the data to the next packet
            if (InternalServerSettings.AlwaysShowMapIcons || InternalServerSettings.OnlyBroadcastMapIconWithWaywardCompass) {
                foreach (var idPlayerDataPair in _playerData) {
                    if (idPlayerDataPair.Key == id) {
                        continue;
                    }

                    _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?
                        .UpdatePlayerMapPosition(id, playerUpdate.MapPosition);
                }
            }
        }

        if (playerUpdate.UpdateTypes.Contains(PlayerUpdateType.Animation)) {
            var animationInfos = playerUpdate.AnimationInfos;

            // Check whether there is any animation info to be stored
            if (animationInfos.Count != 0) {
                // Find the last animation clip that is not a custom clip to set as the players animation ID
                // Since that is the last clip that the player updated
                for (var i = animationInfos.Count - 1; i >= 0; i--) {
                    var clipId = animationInfos[i].ClipId;
                    if (clipId < (ushort) AnimationClip.DashEnd) {
                        playerData.AnimationId = clipId;
                        break;
                    }
                }

                // Set the animation data for each player in the same scene
                SendDataInSameScene(
                    id,
                    playerData.CurrentScene,
                    otherId => {
                        foreach (var animationInfo in animationInfos) {
                            _netServer.GetUpdateManagerForClient(otherId)?.UpdatePlayerAnimation(
                                id,
                                animationInfo.ClipId,
                                animationInfo.Frame,
                                animationInfo.EffectInfo
                            );
                        }
                    }
                );
            }
        }
    }

    /// <summary>
    /// Callback method for when a player map update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerMapUpdate">The PlayerMapUpdate packet data.</param>
    private void OnPlayerMapUpdate(ushort id, PlayerMapUpdate playerMapUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerMapUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        playerData.HasMapIcon = playerMapUpdate.HasIcon;

        foreach (var idPlayerDataPair in _playerData) {
            if (idPlayerDataPair.Key == id) {
                continue;
            }

            _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?
                .UpdatePlayerMapIcon(id, playerData.HasMapIcon);

            if (playerData.HasMapIcon && playerData.MapPosition != null) {
                // If the player now has a map icon, we also send the map position
                _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?
                    .UpdatePlayerMapPosition(id, playerData.MapPosition);
            }
        }
    }
    
    /// <summary>
    /// Callback method for when an entity spawn is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="entitySpawn">The EntitySpawn packet data.</param>
    private void OnEntitySpawn(ushort id, EntitySpawn entitySpawn) {
        if (!FullSynchronisation) {
            return;
        }

        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Info($"Received EntitySpawn data, but player with ID {id} is not in mapping");
            return;
        }

        // If the player is not the scene host, ignore this data
        if (!playerData.IsSceneHost) {
            return;
        }

        // Data that arrives late can be about an entity with the same ID in the scene that the player was in before
        if (entitySpawn.Scene != SceneTag.Get(playerData.CurrentScene)) {
            Logger.Info($"Ignoring {entitySpawn.GetType().Name} of entity {entitySpawn.Id} from {id}, because it is not for scene '{playerData.CurrentScene}'");
            return;
        }

        // Create the key for the entity data
        var serverEntityKey = new ServerEntityKey(
            playerData.CurrentScene,
            entitySpawn.Id
        );
        
        // Check with the created key whether we have an existing entry
        if (!_entityData.TryGetValue(serverEntityKey, out var entityData)) {
            // If the entry for this entity did not yet exist, we insert a new one
            entityData = new ServerEntityData();
            _entityData[serverEntityKey] = entityData;
        }
        
        Logger.Info($"Received EntitySpawn from {id}, with entity {entitySpawn.Id}, {entitySpawn.SpawningType}, {entitySpawn.SpawnedType}");

        entityData.Spawned = true;
        entityData.SpawningType = entitySpawn.SpawningType;
        entityData.SpawnedType = entitySpawn.SpawnedType;
        
        SendDataInSameScene(
            id,
            playerData.CurrentScene,
            otherId => {
                _netServer.GetUpdateManagerForClient(otherId)?.SetEntitySpawn(
                    entitySpawn.Id,
                    entitySpawn.Scene,
                    entitySpawn.SpawningType,
                    entitySpawn.SpawnedType
                );
            }
        );
    }

    /// <summary>
    /// Callback method for when an entity update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="entityUpdate">The EntityUpdate packet data.</param>
    private void OnEntityUpdate(ushort id, EntityUpdate entityUpdate) {
        if (!FullSynchronisation) {
            return;
        }

        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received EntityUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        // Only the scene host decides where entities are. Others can still send this shortly after they left
        if (!playerData.IsSceneHost || playerData.CurrentScene.Length == 0) {
            return;
        }

        // Data that arrives late can be about an entity with the same ID in the scene that the player was in before
        if (entityUpdate.Scene != SceneTag.Get(playerData.CurrentScene)) {
            Logger.Info($"Ignoring {entityUpdate.GetType().Name} of entity {entityUpdate.Id} from {id}, because it is not for scene '{playerData.CurrentScene}'");
            return;
        }

        // Create the key for the entity data
        var serverEntityKey = new ServerEntityKey(
            playerData.CurrentScene,
            entityUpdate.Id
        );
        
        // Check with the created key whether we have an existing entry
        if (!_entityData.TryGetValue(serverEntityKey, out var entityData)) {
            // If the entry for this entity did not yet exist, we insert a new one
            entityData = new ServerEntityData();
            _entityData[serverEntityKey] = entityData;
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Position)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.UpdateEntityPosition(
                        entityUpdate.Id,
                        entityUpdate.Scene,
                        entityUpdate.Position
                    );
                }
            );

            entityData.Position = entityUpdate.Position;
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Scale)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.UpdateEntityScale(
                        entityUpdate.Id,
                        entityUpdate.Scene,
                        entityUpdate.Scale
                    );
                }
            );

            entityData.Scale.Merge(entityUpdate.Scale);
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Animation)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.UpdateEntityAnimation(
                        entityUpdate.Id,
                        entityUpdate.Scene,
                        entityUpdate.AnimationId,
                        entityUpdate.AnimationWrapMode,
                        entityUpdate.AnimationFrame
                    );
                }
            );

            entityData.AnimationId = entityUpdate.AnimationId;
            entityData.AnimationWrapMode = entityUpdate.AnimationWrapMode;
            entityData.AnimationFrame = entityUpdate.AnimationFrame;
        }
    }

    /// <summary>
    /// Callback method for when a reliable entity update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="entityUpdate">The ReliableEntityUpdate packet data.</param>
    private void OnReliableEntityUpdate(ushort id, ReliableEntityUpdate entityUpdate) {
        if (!FullSynchronisation) {
            return;
        }

        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received ReliableEntityUpdate data, but player with ID {id} is not in mapping");
            return;
        }

        if (playerData.CurrentScene.Length == 0) {
            return;
        }

        // Data that arrives late can be about an entity with the same ID in the scene that the player was in before
        if (entityUpdate.Scene != SceneTag.Get(playerData.CurrentScene)) {
            Logger.Info($"Ignoring {entityUpdate.GetType().Name} of entity {entityUpdate.Id} from {id}, because it is not for scene '{playerData.CurrentScene}'");
            return;
        }

        // Everyone can send data, for example when flipping a platform, but only the scene host decides about the rest
        if (!playerData.IsSceneHost) {
            entityUpdate.UpdateTypes.Remove(EntityUpdateType.Active);
            entityUpdate.UpdateTypes.Remove(EntityUpdateType.HostFsm);
        }

        // Create the key for the entity data
        var serverEntityKey = new ServerEntityKey(
            playerData.CurrentScene,
            entityUpdate.Id
        );

        // Check with the created key whether we have an existing entry
        if (!_entityData.TryGetValue(serverEntityKey, out var entityData)) {
            // If the entry for this entity did not yet exist, we insert a new one
            entityData = new ServerEntityData();
            _entityData[serverEntityKey] = entityData;
        }
        
        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Active)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.UpdateEntityIsActive(
                        entityUpdate.Id,
                        entityUpdate.Scene,
                        entityUpdate.IsActive
                    );
                }
            );

            entityData.IsActive = entityUpdate.IsActive;
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Data)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => {
                    _netServer.GetUpdateManagerForClient(otherId)?.AddEntityData(
                        entityUpdate.Id,
                        entityUpdate.Scene,
                        entityUpdate.GenericData
                    );
                }
            );

            void ReplaceExistingDataWithSameType(EntityComponentType type, Packet data) {
                var existingData = entityData.GenericData.Find(
                    d => d.Type == type
                );
                if (existingData == null) {
                    entityData.GenericData.Add(new EntityNetworkData {
                        Type = type,
                        Packet = data
                    });
                } else {
                    existingData.Packet = data;
                }
            }

            foreach (var updateData in entityUpdate.GenericData) {
                if (updateData.Type == EntityComponentType.Health && IsOlderHealth(entityData, updateData.Packet)) {
                    continue;
                }

                if (updateData.Type > EntityComponentType.Death) {
                    ReplaceExistingDataWithSameType(updateData.Type, updateData.Packet);
                } else if (updateData.Type == EntityComponentType.Fsm) {
                    AddRecentAction(entityData, updateData.Packet.ToArray());
                }
            }
        }

        if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.HostFsm)) {
            foreach (var pair in entityUpdate.HostFsmData) {
                var fsmIndex = pair.Key;
                var data = pair.Value;

                if (!entityData.HostFsmData.TryGetValue(fsmIndex, out var existingData)) {
                    existingData = new EntityHostFsmData();
                    entityData.HostFsmData[fsmIndex] = existingData;
                }

                existingData.MergeData(data);
                
                SendDataInSameScene(
                    id,
                    playerData.CurrentScene,
                    otherId => {
                        _netServer.GetUpdateManagerForClient(otherId)?.AddEntityHostFsmData(
                            entityUpdate.Id,
                            entityUpdate.Scene,
                            fsmIndex,
                            data
                        );
                    }
                );
            }
        }
    }

    /// <summary>
    /// Callback method for when a player disconnect is received.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnPlayerDisconnect(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerDisconnect data, but player with ID {id} is not in mapping");
            return;
        }

        Logger.Info($"Received PlayerDisconnect data from ({id}, {playerData.Username})");

        ProcessPlayerDisconnect(id);
    }

    /// <summary>
    /// Internal method for disconnecting a player with the given ID for the given reason.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="reason">The reason for the disconnect.</param>
    public void InternalDisconnectPlayer(ushort id, DisconnectReason reason) {
        _netServer.GetUpdateManagerForClient(id)?.SetDisconnect(reason);

        ProcessPlayerDisconnect(id);
    }

    /// <summary>
    /// Remove a player because the host wants them gone. If there is a join code, they can't join again until the host
    /// hosts again, otherwise they could come back with the same code right away.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    public void KickPlayer(ushort id) {
        if (_playerData.TryGetValue(id, out var playerData) && IsRemoteAddress(playerData.IpAddressString)) {
            _kickedPlayers[playerData.IpAddressString] = true;
            // The same player can have another address, for example with Steam and without it
            _kickedPlayers[playerData.AuthKey] = true;
        }

        InternalDisconnectPlayer(id, DisconnectReason.Kicked);
    }

    /// <summary>
    /// Handle a player leaving a scene by transition, disconnect or timeout.
    /// </summary>
    /// <param name="id">The ID of the player that left the scene.</param>
    /// <param name="disconnected">Whether the player disconnected from the server.</param>
    /// <param name="sceneName">The name of the scene that the player left (if known from a received packet), or null
    /// if no such name is known.</param>
    private void HandlePlayerLeaveScene(ushort id, bool disconnected, string sceneName = null) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Handling player leave scene (dc: {disconnected}) for ID {id}, but player is not in mapping");
            return;
        }

        sceneName ??= playerData.CurrentScene;

        if (!disconnected && sceneName.Length == 0) {
            Logger.Warn($"Handling player leave scene for ID {id}, but there was no last scene registered");
            return;
        }
        
        Logger.Info($"Handling player leave scene (dc: {disconnected}) for ID {id}, left scene: {sceneName}");

        RecordLocation(playerData);

        // If the current scene of the player is the one being left, we can set it to an empty string
        // It can happen that enter scene data arrives earlier than the leave scene packet, in which case this will
        // not be true, and we don't want to set the current scene (which is now already something else) to empty
        if (playerData.CurrentScene == sceneName) {
            playerData.CurrentScene = "";
        }

        // Keep track of whether the scene that the player has left is now empty
        var isSceneNowEmpty = true;

        foreach (var idPlayerDataPair in _playerData) {
            if (idPlayerDataPair.Key == id) {
                continue;
            }

            var otherPlayerData = idPlayerDataPair.Value;
            
            // Send a packet to all clients in the scene that the player has left their scene
            if (otherPlayerData.CurrentScene == sceneName) {
                Logger.Info($"Sending leave scene packet to {idPlayerDataPair.Key}");

                // We have now found at least one player that is still in this scene
                isSceneNowEmpty = false;

                var updateManager = _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key);

                // We check if the player is the scene host, which will never be the case if FullSync is disabled
                if (playerData.IsSceneHost) {
                    // If the leaving player was the scene host, we can make this player the new scene host
                    updateManager?.SetSceneHostTransfer(sceneName, otherPlayerData.SceneVisit);

                    // Reset the scene host variable in the leaving player, so only a single other player
                    // becomes the scene host
                    playerData.IsSceneHost = false;
                    
                    // Also set the player data of the new scene host
                    otherPlayerData.IsSceneHost = true;
                    
                    Logger.Info($"  {idPlayerDataPair.Key} has become scene host");
                }

                // All players are already told about a disconnect in ProcessPlayerDisconnect
                if (!disconnected) {
                    updateManager?.AddPlayerLeaveSceneData(id, sceneName, playerData.SceneVisit);
                }
            }
        }

        if (isSceneNowEmpty) {
            SharedGeo.OnSceneEmpty(sceneName);
        }

        if (FullSynchronisation) {
            // In case there were no other players to make scene host, we still need to reset the leaving
            // player's status of scene host
            playerData.IsSceneHost = false;

            // If the scene is now empty, we can remove all data from stored entities in that scene
            if (isSceneNowEmpty) {
                foreach (var keyDataPair in _entityData) {
                    if (keyDataPair.Key.Scene == sceneName) {
                        _entityData.TryRemove(keyDataPair.Key, out _);
                    }
                }
            }
        }

        if (disconnected) {
            // Now remove the client from the player data mapping
            _playerData.TryRemove(id, out _);
            SharedGeo.OnDisconnect(id);
            SharedHealth.OnDisconnect(id);
            lock (SaveDataLock) {
                SharedItems.OnDisconnect(id);
            }
        }
    }

    /// <summary>
    /// Process a disconnect for the player with the given ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="timeout">Whether this player timed out or disconnected normally.</param>
    private void ProcessPlayerDisconnect(ushort id, bool timeout = false) {
        if (!timeout) {
            // If this isn't a timeout, then we need to propagate this packet to the NetServer
            _netServer.OnClientDisconnect(id);
        }

        if (!_playerData.TryGetValue(id, out var playerData)) {
            return;
        }

        var username = playerData.Username;

        foreach (var idPlayerDataPair in _playerData) {
            if (idPlayerDataPair.Key == id) {
                continue;
            }

            _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?.AddPlayerDisconnectData(
                id,
                username,
                timeout
            );
        }

        // This also removes the client from the player data mapping. That should not happen earlier, otherwise no other
        // player becomes the host of the scene
        HandlePlayerLeaveScene(id, true);
        _skinRelay.OnDisconnect(id);

        try {
            PlayerDisconnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerDisconnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a player dies. 
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    private void OnPlayerDeath(ushort id) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerDeath data, but player with ID {id} is not in mapping");
            return;
        }

        Logger.Info($"Received PlayerDeath data from ({id}, {playerData.Username})");

        if (ShareSaves && ServerSaveData.IsSteelSoul()) {
            // We are running a Steel Soul save file, so we wipe the player-specific data for the player
            lock (SaveDataLock) {
                ServerSaveData.PlayerSaveData.Remove(playerData.AuthKey);
            }

            ServerSaveData.PlayerLocations.TryRemove(playerData.AuthKey, out _);
            
            Logger.Info("  Wiped player save data (Steel Soul)");
        }

        SendDataInSameScene(
            id,
            playerData.CurrentScene,
            otherId => { _netServer.GetUpdateManagerForClient(otherId)?.AddPlayerDeathData(id); }
        );
    }

    /// <summary>
    /// Try to update the team for the player with the given ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="team">The team to change the player to.</param>
    /// <param name="reason">The reason if the team could not be updated, otherwise null.</param>
    /// <returns>True if the player's team was updated, false otherwise.</returns>
    public bool TryUpdatePlayerTeam(ushort id, Team team, out string reason) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerTeamUpdate data, but player with ID {id} is not in mapping");

            reason = "Could not find player";
            return false;
        }

        Logger.Info($"Received PlayerTeamUpdate data from ({id}, {playerData.Username}) for team: {team}");

        if (!ServerSettings.TeamsEnabled) {
            Logger.Info("  Teams are not enabled, won't update team");

            reason = "Unable to change team";
            return false;
        }

        // Update the team in the player data
        playerData.Team = team;

        // Broadcast the packet to all players except the player we received the update from
        foreach (var playerId in _playerData.Keys) {
            if (id == playerId) {
                _netServer.GetUpdateManagerForClient(playerId)?.AddPlayerSettingUpdateData(team: team);
                continue;
            }

            _netServer.GetUpdateManagerForClient(playerId)?.AddOtherPlayerSettingUpdateData(
                id,
                team: team
            );
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Try to update the skin for the player with the given ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="skinId">The ID of the skin to change the player to.</param>
    /// <param name="reason">The reason if the skin could not be updated, otherwise null.</param>
    /// <returns>True if the player's skin was updated, false otherwise.</returns>
    public bool TryUpdatePlayerSkin(ushort id, byte skinId, out string reason) {
        if (_playerData.TryGetValue(id, out var playerData) && ServerSettings.AllowSkins && playerData.SkinId == skinId) {
            reason = "Skin is already in use";
            return false;
        }

        // Only the player knows which files the skin with this ID has, and sends the hash after being told about the ID
        return TryUpdatePlayerSkin(id, skinId, null, out reason);
    }

    /// <summary>
    /// Try to update the skin for the player with the given ID.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="skinId">The ID of the skin to change the player to.</param>
    /// <param name="skinHash">The hash of the skin, or null if it is not known or can't be shared.</param>
    /// <param name="reason">The reason if the skin could not be updated, otherwise null.</param>
    /// <returns>True if the player's skin was updated, false otherwise.</returns>
    private bool TryUpdatePlayerSkin(ushort id, byte skinId, string skinHash, out string reason) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Warn($"Received PlayerSkinUpdate data, but player with ID {id} is not in mapping");
            
            reason = "Could not find player";
            return false;
        }
        
        Logger.Info($"Received PlayerSkinUpdate data from ({id}, {playerData.Username}) for skin ID: {skinId}");
        
        if (!ServerSettings.AllowSkins) {
            Logger.Info("  Skins are not allowed, won't update skin");
            
            reason = "Unable to change skin";
            return false;
        }

        if (playerData.SkinId == skinId && playerData.SkinHash == skinHash) {
            Logger.Info("  Skins is the same as current, won't update skin");
            
            reason = "Skin is already in use";
            return false;
        }

        // Update the skin in the player data
        playerData.SkinId = skinId;
        playerData.SkinHash = skinId == 0 ? null : skinHash;
        _skinRelay.RemoveUnused();
        
        foreach (var idPlayerDataPair in _playerData) {
            var otherId = idPlayerDataPair.Key;
            
            if (otherId == id) {
                _netServer.GetUpdateManagerForClient(id)?.AddPlayerSettingUpdateData(
                    skinId: skinId,
                    skinHash: playerData.SkinHash
                );
                continue;
            }
            
            // Also to players in other scenes, so they can get the skin before they meet
            _netServer.GetUpdateManagerForClient(otherId)?.AddOtherPlayerSettingUpdateData(
                id,
                skinId: skinId,
                skinHash: playerData.SkinHash
            );
        }
        
        reason = null;
        return true;
    }

    /// <summary>
    /// Callback method for when the server is shut down.
    /// </summary>
    private void OnServerShutdown() {
        RecordAllLocations();

        // Clear all existing player data
        _playerData.Clear();
        _skinRelay.Clear();
        // And the enemies of this session, otherwise the next session replays them in the same rooms
        _entityData.Clear();
    }

    /// <summary>
    /// Check whether the given peer may join the current session.
    /// </summary>
    /// <param name="peer">The peer that tries to join.</param>
    /// <param name="joinPin">The PIN that the peer supplied, or 0 if there was none.</param>
    /// <returns>Null if the peer may join, otherwise the message to show to them.</returns>
    protected virtual string CheckAccess(PeerId peer, uint joinPin) => null;

    /// <summary>
    /// Whether an address is certainly not the one of the host, because the host does not connect to itself that way.
    /// </summary>
    /// <param name="address">The address of a player, see <see cref="PeerId.Address"/>.</param>
    protected virtual bool IsRemoteAddress(string address) => PeerId.TryParseSteamAddress(address, out _);

    /// <summary>
    /// Method for handling a login request for a new client.
    /// </summary>
    /// <param name="netServerClient">The net server client that tries to connect.</param>
    /// <param name="clientInfo">The information from the client.</param>
    /// <param name="serverInfo">The server info instance to modify based on whether the client should be accepted
    /// or not.</param>
    private void OnConnectionRequest(NetServerClient netServerClient, ClientInfo clientInfo, ServerInfo serverInfo) {
        Logger.Info($"Received connection request from: {netServerClient.Peer}, username: {clientInfo.Username}");

        // Lists from earlier sessions must not lock the host out of their own game
        var isHost = IsHostKey(clientInfo.AuthKey);
        var address = netServerClient.Peer.Address;

        if (!isHost && (_banList.IsIpBanned(address) && !IsHostAddress(address) ||
                        _banList.Contains(clientInfo.AuthKey))) {
            Logger.Debug("  Client is banned from the server, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Banned from the server";
            return;
        }

        // Another player can have the same address, because everyone in one house shares it. Somebody new from there is
        // probably the kicked player with a new key
        if (_kickedPlayers.ContainsKey(clientInfo.AuthKey) ||
            _kickedPlayers.ContainsKey(address) && !_sessionKeys.ContainsKey(clientInfo.AuthKey)) {
            Logger.Info("  Client was kicked from this session, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "The host removed you from this game.";
            return;
        }

        // The key of a player is stored in the world of everyone they played with, so it does not prove who somebody is.
        // The host itself never connects from somewhere else, and the same key can't be in the game twice
        var isSameKey = isHost || _playerData.Values.Any(player =>
            player.AuthKey == clientInfo.AuthKey &&
            (player.IpAddressString != address || !netServerClient.Peer.IsSteam)
        );
        if (isSameKey && IsRemoteAddress(address)) {
            Logger.Warn("  Client uses the key of another player, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            // Without the file, they are a new player in every world, so only for those who really have a copied one
            serverInfo.ConnectionRejectedMessage = isHost
                ? "You have the same HKMP key as the host, maybe from a copied save folder.\n" +
                  "Close the game, delete HkmpMod.GlobalSettings.json next to your saves and try again."
                : "Somebody here has the same HKMP key.\nWas that you? Then try again in 15 seconds.\n" +
                  "If not, one of you has the other's save folder. Then close the game,\n" +
                  "delete HkmpMod.GlobalSettings.json next to your saves and try again.\n" +
                  "You will be a new player then.";
            return;
        }

        if (clientInfo.ModVersion != Version.String) {
            Logger.Info($"  Client has different version: {clientInfo.ModVersion}, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage =
                Updater.IsNewer(Version.String, clientInfo.ModVersion)
                    ? $"The host has a newer version ({Version.String}, you: {clientInfo.ModVersion}).\n" +
                      (Updater.IsNewer(Updater.FirstVersion, clientInfo.ModVersion)
                          ? "Get it from github.com/Connor-Kasper/EasyHKMP"
                          : "Update in the multiplayer menu, or get it from github.com/Connor-Kasper/EasyHKMP")
                    : Updater.IsNewer(clientInfo.ModVersion, Version.String)
                        ? $"The host has an older version ({Version.String}, you: {clientInfo.ModVersion}).\n" +
                          "Ask them to update in their multiplayer menu."
                        : $"Different mod versions. Host: {Version.String}, you: {clientInfo.ModVersion}.\n" +
                          "Install the same one.";
            return;
        }

        // Some rooms have other objects in another version of the game, so enemies would be mixed up. The first player
        // decides, because a server without the game has no version itself
        var gameVersion = _playerData.Values.FirstOrDefault(player => player.Id != netServerClient.Id)?.GameVersion;
        if (gameVersion != null && clientInfo.GameVersion != gameVersion) {
            Logger.Info($"  Client has different game version: {clientInfo.GameVersion}, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage =
                $"They play Hollow Knight {gameVersion}, you have {clientInfo.GameVersion}.\n" +
                "In Steam: Hollow Knight > Properties > Game Versions & Betas,\n" +
                $"pick \"{(gameVersion == "1.5.78" ? "1.5.78.11833" : "Default Public Version")}\". Then install EasyHKMP again." +
                (netServerClient.Peer.IsSteam ? "" : "\nNo Steam? Then the host has to change to your version.");
            return;
        }

        // Saves and permissions are stored by this key
        if (!AuthUtil.IsValidAuthKey(clientInfo.AuthKey)) {
            Logger.Info("  Client has an invalid auth key, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Invalid authentication key";
            return;
        }

        var accessMessage = CheckAccess(netServerClient.Peer, clientInfo.JoinPin);
        if (accessMessage != null) {
            Logger.Info("  Client is not allowed to join this session, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = accessMessage;
            return;
        }

        if (_whiteList.IsEnabled && !isHost) {
            if (!_whiteList.Contains(clientInfo.AuthKey)) {
                if (!_whiteList.IsPreListed(clientInfo.Username)) {
                    Logger.Debug("  Client is not whitelisted on the server, rejected connection");

                    serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
                    serverInfo.ConnectionRejectedMessage = "Not whitelisted on the server";
                    return;
                }

                Logger.Info("  Username was pre-listed, auth key has been added to whitelist");

                _whiteList.Add(clientInfo.AuthKey);
                _whiteList.RemovePreList(clientInfo.Username);
            }
        }
        
        // Check whether the username is valid
        if (clientInfo.Username.Length > MaxUsernameLength) {
            Logger.Debug("  Client has username that is too long, rejected connection");
            
            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage = "Invalid username";
            return;
        }

        foreach (var character in clientInfo.Username) {
            if (!char.IsLetterOrDigit(character)) {
                Logger.Debug("  Client has invalid characters in username, rejected connection");
                
                serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
                serverInfo.ConnectionRejectedMessage = "Invalid username";
                return;
            }
        }

        // The second player at the computer of the host is known by their name there
        if (IsLocalCoop && !IsPlayerTwo(clientInfo.AuthKey) &&
            clientInfo.Username.Equals(SecondCopy.Username, StringComparison.OrdinalIgnoreCase)) {
            Logger.Debug("  Client has the username of player 2, rejected connection");

            serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
            serverInfo.ConnectionRejectedMessage =
                $"The host already plays with someone called {SecondCopy.Username}. Choose another name.";
            return;
        }

        // Check whether the username is not already in use
        foreach (var existingPlayerData in _playerData.Values) {
            if (existingPlayerData.Username.ToLower().Equals(clientInfo.Username.ToLower())) {
                Logger.Debug("  Client username is already in use, rejected connection");
                
                serverInfo.ConnectionResult = ServerConnectionResult.RejectedOther;
                serverInfo.ConnectionRejectedMessage =
                    "Somebody here already has this name. Was that you? Then try again in 15 seconds.";
                return;
            }
        }

        var addonData = clientInfo.AddonData;

        // Construct a string that contains all addons and respective versions by mapping the items in the addon data
        var addonStringList = string.Join(", ", addonData.Select(addon => $"{addon.Identifier} v{addon.Version}"));
        Logger.Info($"  Client tries to connect with following addons: {addonStringList}");

        // The IDs of the addons on the server, in the order in which the client sent them. An addon that only one side has,
        // or has in another version, is not used between them, so it does not keep anyone from playing
        var addonOrder = new List<byte>();
        var sharedAddonIds = new HashSet<byte>();

        foreach (var addon in addonData) {
            if (AddonManager.TryGetNetworkedAddon(addon.Identifier, addon.Version, out var serverAddon) &&
                serverAddon.Id is { } addonId) {
                addonOrder.Add(addonId);
                sharedAddonIds.Add(addonId);
            } else {
                Logger.Info($"  This server does not have addon {addon.Identifier} v{addon.Version}");
                addonOrder.Add(Api.Addon.Addon.NoId);
            }
        }

        // The client could not read data of addons that it does not have
        netServerClient.UpdateManager.AddonIds = sharedAddonIds;

        Logger.Debug("  Accepting client connection, preparing server info");
        
        // Finally after all the checks, the client is accepted, and we note that in the server info
        serverInfo.ConnectionResult = ServerConnectionResult.Accepted;
        serverInfo.AddonOrder = addonOrder.ToArray();

        // All players have the same game version (checked above), and the save data below counts the grubs by it
        if (!string.IsNullOrEmpty(clientInfo.GameVersion)) {
            ServerSaveData.GameVersion = clientInfo.GameVersion;
        }

        serverInfo.ServerSettingsUpdate = new ServerSettingsUpdate {
            ServerSettings = InternalServerSettings
        };

        serverInfo.FullSynchronisation = FullSynchronisation;
        serverInfo.OwnBosses = OwnBosses;
        serverInfo.ShareSaves = ShareSaves;
        
        // Construct the player info to send to the new client in the server info
        var playerInfo = new List<(ushort, string)>();

        foreach (var idPlayerDataPair in _playerData) {
            var otherId = idPlayerDataPair.Key;
            if (otherId == netServerClient.Id) {
                continue;
            }

            var otherPd = idPlayerDataPair.Value;

            playerInfo.Add((otherId, otherPd.Username));

            // Send to the other players that this client has just connected
            _netServer.GetUpdateManagerForClient(otherId)?.AddPlayerConnectData(
                netServerClient.Id,
                clientInfo.Username
            );
        }

        serverInfo.PlayerInfo = playerInfo;
        serverInfo.PlayerId = netServerClient.Id;

        // Obtain the save data for the connecting client and add it to the server info
        lock (SaveDataLock) {
            serverInfo.CurrentSave = serverInfo.ShareSaves
                ? ServerSaveData.GetCurrentSaveData(clientInfo.AuthKey, !FullSynchronisation, OwnBosses)
                : new CurrentSave();

            if (serverInfo.ShareSaves) {
                var isNew = serverInfo.CurrentSave.NewForPlayer;
                if (isNew && (InternalServerSettings.StartNextToHost || IsPlayerTwo(clientInfo.AuthKey))) {
                    // Players who join a friend can be with them, instead of at the start of the game on their own
                    var host = _playerData.Values.FirstOrDefault(player => player.AuthKey == _hostKey);
                    // Where the host last stood still in this room, not where they are now: in the air or dashing over
                    // spikes that may not be a safe place. Without one, the new player starts at the host's bench
                    if (host != null) {
                        RecordLocation(host);
                    }

                    ServerSaveData.StartWithHost(
                        clientInfo.AuthKey,
                        serverInfo.CurrentSave,
                        _hostKey,
                        host == null || string.IsNullOrEmpty(host.CurrentScene) ||
                        !ServerSaveData.PlayerLocations.TryGetValue(host.AuthKey, out var hostLocation) ||
                        hostLocation.Scene != host.CurrentScene
                            ? null
                            : hostLocation
                    );
                }

                SharedItems.OnConnect(clientInfo.AuthKey, isNew);
            }
        }

        // Create new player data and store it
        var playerData = new ServerPlayerData(
            netServerClient.Id,
            address,
            clientInfo.Username,
            clientInfo.AuthKey,
            _authorizedList
        ) {
            GameVersion = clientInfo.GameVersion
        };
        _playerData[netServerClient.Id] = playerData;
        _sessionKeys[playerData.AuthKey] = true;
        
        try {
            PlayerConnectEvent?.Invoke(playerData);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerConnect event:\n{e}");
        }
    }

    /// <summary>
    /// Callback method for when a client times out.
    /// </summary>
    /// <param name="id">The ID of the client.</param>
    private void OnClientTimeout(ushort id) {
        if (!_playerData.TryGetValue(id, out _)) {
            Logger.Debug($"Received timeout from unknown player with ID: {id}");
            return;
        }

        // Since the client has timed out, we can formally disconnect them
        ProcessPlayerDisconnect(id, true);
    }

    /// <summary>
    /// Execute a given action by passing the ID of each player that is in the same scene as the given
    /// scene name except for the source ID.
    /// </summary>
    /// <param name="sourceId">The ID of the source player.</param>
    /// <param name="sceneName">The name of the scene to send to.</param>
    /// <param name="dataAction">The action to execute with each ID.</param>
    private void SendDataInSameScene(ushort sourceId, string sceneName, Action<ushort> dataAction) {
        foreach (var idPlayerDataPair in _playerData) {
            // Skip sending to same ID
            if (idPlayerDataPair.Key == sourceId) {
                continue;
            }

            var otherPd = idPlayerDataPair.Value;

            // Skip sending to players not in the same scene
            if (!string.Equals(otherPd.CurrentScene, sceneName)) {
                continue;
            }

            dataAction(idPlayerDataPair.Key);
        }
    }

    /// <summary>
    /// Try and process a given message by a given command sender as a command.
    /// </summary>
    /// <param name="commandSender">The command sender that sent the message.</param>
    /// <param name="message">The message that was sent.</param>
    /// <returns>true if the message was processed as a command, false otherwise.</returns>
    public bool TryProcessCommand(ICommandSender commandSender, string message) {
        return CommandManager.ProcessCommand(commandSender, message);
    }

    /// <summary>
    /// Callback method for when a chat message is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="chatMessage">The ChatMessage packet data.</param>
    private void OnChatMessage(ushort id, ChatMessage chatMessage) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Could not process chat message from unknown player ID: {id}");
            return;
        }

        // The chat box does not allow longer messages
        if (chatMessage.Message.Length > ChatMessage.MaxMessageLength) {
            Logger.Debug($"Ignoring chat message from ({id}, {playerData.Username}), because it is too long");
            return;
        }

        Logger.Info($"Chat from ({id}, {playerData.Username}): \"{chatMessage.Message}\"");

        if (_hostKey != null && playerData.AuthKey != _hostKey && playerData.IsAuthorized &&
            IsHostOnlyCommand(chatMessage.Message)) {
            SendMessage(id, HostOnlyMessage);
            return;
        }

        if (TryProcessCommand(
                new PlayerCommandSender(
                    _authorizedList.Contains(playerData.AuthKey),
                    id,
                    _netServer.GetUpdateManagerForClient(id)
                ),
                chatMessage.Message
            )) {
            Logger.Debug("Chat message was processed as command");
            return;
        }

        var playerChatEvent = new PlayerChatEvent(playerData, chatMessage.Message);
        
        try {
            PlayerChatEvent?.Invoke(playerChatEvent);
        } catch (Exception e) {
            Logger.Error($"Exception thrown while invoking PlayerChat event:\n{e}");
        }

        // If the event has been cancelled, we don't proceed with sending the chat message to other players
        if (playerChatEvent.Cancelled) {
            return;
        }

        var messages = playerChatEvent.Message.Split('\n');
        foreach (var message in messages) {
            var formattedMsg = $"[{playerData.Username}]: {message}";

            foreach (var idPlayerDataPair in _playerData) {
                _netServer.GetUpdateManagerForClient(idPlayerDataPair.Key)?.AddChatMessage(formattedMsg);
            }
        }
    }

    /// <summary>
    /// Callback method for when something happened in the room of a player, which the others there should see.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="roomEvent">The <see cref="RoomEvent"/> packet data.</param>
    private void OnRoomEvent(ushort id, RoomEvent roomEvent) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Could not process room event from unknown player ID: {id}");
            return;
        }

        if (!roomEvent.IsValid) {
            Logger.Debug($"Ignoring invalid room event from ({id}, {playerData.Username}): {roomEvent.Type}");
            return;
        }

        roomEvent.PlayerId = id;

        if (roomEvent.IsFromServer) {
            return;
        }

        if (roomEvent.Type == RoomEventType.Unlock) {
            OnUnlock(playerData, roomEvent);
            return;
        }

        if (roomEvent.IsHealth) {
            SharedHealth.Handle(playerData, roomEvent);
            return;
        }

        if (roomEvent.IsItem) {
            if (ShareSaves) {
                lock (SaveDataLock) {
                    SharedItems.Handle(playerData, roomEvent);
                }
            }

            return;
        }

        if (roomEvent.IsGeo) {
            lock (SaveDataLock) {
                if (!SharedGeo.Handle(playerData, roomEvent)) {
                    return;
                }
            }
        }

        if (roomEvent.IsForEveryone) {
            foreach (var otherId in _playerData.Keys.Where(otherId => otherId != id)) {
                _netServer.GetUpdateManagerForClient(otherId)?.AddRoomEvent(roomEvent);
            }
        } else if (!string.IsNullOrEmpty(playerData.CurrentScene)) {
            SendDataInSameScene(
                id,
                playerData.CurrentScene,
                otherId => _netServer.GetUpdateManagerForClient(otherId)?.AddRoomEvent(roomEvent)
            );
        }
    }

    /// <summary>
    /// A player unlocked something in the world, such as a Stag Station or the map of an area, or upgraded the nail: tell the
    /// others. Something that is shared as an item already comes with a message of its own.
    /// </summary>
    private void OnUnlock(ServerPlayerData playerData, RoomEvent roomEvent) {
        if (roomEvent.Key is < 0 or > ushort.MaxValue ||
            !SaveDataMapping.Instance.PlayerDataIndices.TryGetValue((ushort) roomEvent.Key, out var name) ||
            !SharedItemTable.IsAnnounced(name)) {
            return;
        }

        var value = 1;
        if (name == SharedItemTable.NailUpgrades) {
            if (roomEvent.Values.Length < 1 || roomEvent.Values[0] is not (>= 1 and <= 4)) {
                return;
            }

            value = (int) roomEvent.Values[0];
        }

        // A Stag Station is open for everyone in the world of the host, so only the first player that opens it counts
        var isStation = SharedItemTable.StagStations.ContainsKey(name);
        bool isShared;
        lock (SaveDataLock) {
            isShared = isStation ? ShareSaves : SharedItems.IsShared(name);
            if (!isStation && isShared ||
                !_announced.Add(isStation && ShareSaves ? name : $"{playerData.AuthKey}|{name}|{value}")) {
                return;
            }
        }

        AnnounceUnlock(playerData, roomEvent.Key, value, isShared);
    }

    /// <summary>
    /// Tell the players other than the given one that this player unlocked something.
    /// </summary>
    /// <param name="playerData">The player that unlocked it.</param>
    /// <param name="index">The index of what it is in PlayerData.</param>
    /// <param name="value">What it is now, such as the number of upgrades.</param>
    /// <param name="isShared">Whether the others have it too.</param>
    private void AnnounceUnlock(ServerPlayerData playerData, int index, int value, bool isShared) {
        var unlock = new RoomEvent {
            PlayerId = playerData.Id,
            Type = RoomEventType.Unlock,
            Key = index,
            Text = playerData.Username,
            Values = [value, isShared ? 1 : 0]
        };

        Logger.Info($"{playerData.Username} unlocked {index} {value}");
        foreach (var otherId in _playerData.Keys.Where(otherId => otherId != playerData.Id)) {
            _netServer.GetUpdateManagerForClient(otherId)?.AddRoomEvent(unlock);
        }
    }

    /// <summary>
    /// Callback method for when the number of masks of a player changes.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="health">The <see cref="PlayerHealth"/> packet data.</param>
    private void OnPlayerHealth(ushort id, PlayerHealth health) {
        if (!InternalServerSettings.ShowHealth && !IsLocalCoop ||
            !_playerData.TryGetValue(id, out var playerData) ||
            playerData.Health != null && health.Number <= playerData.Health.Number) {
            return;
        }

        var isFirst = playerData.Health == null;
        health.Id = id;
        playerData.Health = health;

        foreach (var other in _playerData.Values.Where(other => other.Id != id)) {
            _netServer.GetUpdateManagerForClient(other.Id)?.AddPlayerHealth(health);

            // The player may have joined after the others told theirs
            if (isFirst && other.Health != null) {
                _netServer.GetUpdateManagerForClient(id)?.AddPlayerHealth(other.Health);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player shows an emote.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="emote">The <see cref="PlayerEmote"/> packet data.</param>
    private void OnPlayerEmote(ushort id, PlayerEmote emote) {
        // The game of a player waits longer between two emotes, but they can arrive closer together
        if (!InternalServerSettings.AllowEmotes || !Enum.IsDefined(typeof(Emote), emote.Emote) ||
            !_playerData.TryGetValue(id, out var playerData) ||
            DateTime.UtcNow - playerData.LastEmoteTime < TimeSpan.FromSeconds(0.25)) {
            return;
        }

        playerData.LastEmoteTime = DateTime.UtcNow;
        emote.Id = id;

        SendDataInSameScene(
            id,
            playerData.CurrentScene,
            otherId => _netServer.GetUpdateManagerForClient(otherId)?.AddPlayerEmote(emote)
        );
    }

    /// <summary>
    /// Callback method for when a player is in another room of a pantheon, or no longer in one.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="progress">The <see cref="PantheonProgress"/> packet data.</param>
    private void OnPantheonProgress(ushort id, PantheonProgress progress) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Could not process pantheon progress from unknown player ID: {id}");
            return;
        }

        if (!progress.IsValid || progress.Number <= playerData.PantheonProgress.Number) {
            Logger.Debug($"Ignoring invalid or old pantheon progress from ({id}, {playerData.Username})");
            return;
        }

        progress.Id = id;
        progress.ReceivedAt = PantheonProgress.Now;
        playerData.PantheonProgress = progress;

        foreach (var other in _playerData.Values.Where(other => other.Id != id)) {
            _netServer.GetUpdateManagerForClient(other.Id)?.AddPantheonProgress(progress);

            // The player may have joined after the others told where they are
            if (progress.IsInPantheon && other.PantheonProgress.IsInPantheon) {
                _netServer.GetUpdateManagerForClient(id)?.AddPantheonProgress(GetProgressNow(other.PantheonProgress));
            }
        }
    }

    /// <summary>
    /// A copy of the last progress of a player, with the time of their run counted on to now.
    /// </summary>
    private static PantheonProgress GetProgressNow(PantheonProgress progress) => new() {
        Id = progress.Id,
        Number = progress.Number,
        Name = progress.Name,
        Index = progress.Index,
        Timer = progress.GetTimerNow()
    };

    /// <summary>
    /// Callback method for when a server settings update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="serverSettingsUpdate">The <see cref="ServerSettingsUpdate"/> packet data.</param>
    private void OnServerSettingsUpdate(ushort id, ServerSettingsUpdate serverSettingsUpdate) {
        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Could not process server settings update from unknown player ID: {id}");
            return;
        }
        
        Logger.Info($"Received server settings update from ({id}, {playerData.Username})");

        if (!playerData.IsAuthorized) {
            Logger.Info("  Player is not authorized");
            
            SendMessage(id, "Only the host can change Game Rules. They can allow you to in their pause menu.");
            _netServer.GetUpdateManagerForClient(id)?.UpdateServerSettings(InternalServerSettings);
            
            return;
        }
        
        // Where new players start is only for the host to decide
        if (playerData.AuthKey != _hostKey) {
            serverSettingsUpdate.ServerSettings.StartNextToHost = InternalServerSettings.StartNextToHost;
        }

        InternalServerSettings.SetAllProperties(serverSettingsUpdate.ServerSettings);
        OnUpdateServerSettings();
    }

    /// <summary>
    /// Whether two of the players are at the computer of the host.
    /// </summary>
    protected virtual bool IsLocalCoop => false;

    /// <summary>
    /// Whether the player with the given key is the second one at the computer of the host.
    /// </summary>
    protected virtual bool IsPlayerTwo(string authKey) => false;

    /// <summary>
    /// Callback method for when a player setting update is received from a player. This can include changes to their
    /// team, skin, etc.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="playerSettingUpdate">The <see cref="ServerPlayerSettingUpdate"/> packet data.</param>
    private void OnPlayerSettingUpdate(ushort id, ServerPlayerSettingUpdate playerSettingUpdate) {
        if (playerSettingUpdate.UpdateTypes.Contains(PlayerSettingUpdateType.Team)) {
            if (TryUpdatePlayerTeam(id, playerSettingUpdate.Team, out var reason)) {
                SendMessage(id, $"Team changed to '{playerSettingUpdate.Team}'");
            } else {
                SendMessage(id, reason);
            }
        }

        if (playerSettingUpdate.UpdateTypes.Contains(PlayerSettingUpdateType.Skin)) {
            if (!TryUpdatePlayerSkin(id, playerSettingUpdate.SkinId, playerSettingUpdate.SkinHash, out var reason)) {
                SendMessage(id, reason);
            }
        }
    }

    /// <summary>
    /// Callback method for when a save update is received from a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="packet">The SaveUpdate packet data.</param>
    protected virtual void OnSaveUpdate(ushort id, SaveUpdate packet) {
        lock (SaveDataLock) {
            HandleSaveUpdate(id, packet);
        }
    }

    /// <summary>
    /// Store the location of the player in the save data, if saves are shared and they are standing still.
    /// </summary>
    private void RecordLocation(ServerPlayerData playerData) {
        if (!ShareSaves || !playerData.IsStandingStill ||
            string.IsNullOrEmpty(playerData.CurrentScene)) {
            return;
        }

        ServerSaveData.PlayerLocations[playerData.AuthKey] = new PlayerLocation {
            Scene = playerData.CurrentScene,
            X = playerData.Position.X,
            Y = playerData.Position.Y
        };
    }

    /// <summary>
    /// Store the locations of all players, for when the game is saved or the server stops.
    /// </summary>
    protected void RecordAllLocations() {
        foreach (var playerData in _playerData.Values) {
            RecordLocation(playerData);
        }
    }

    /// <summary>
    /// Count the defeated dreamers, store this in the save data and send it to all players.
    /// </summary>
    private void SendGuardiansDefeated() {
        var count = GuardianNames.Count(name =>
            SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(name, out var nameIndex) &&
            ServerSaveData.GlobalSaveData.TryGetValue(nameIndex, out var value) &&
            value.Length > 0 && value[0] == 1
        );

        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(GuardiansDefeatedName, out var index)) {
            return;
        }

        var encodedCount = EncodeUtil.EncodeSaveDataValue(count);
        ServerSaveData.GlobalSaveData[index] = encodedCount;

        foreach (var playerId in _playerData.Keys) {
            _netServer.GetUpdateManagerForClient(playerId)?.SetSaveUpdate(index, encodedCount);
        }
    }

    /// <summary>
    /// Update the number of collected flames and send it.
    /// </summary>
    /// <param name="onlyTo">The ID of the only player that gets it, or null for all players.</param>
    /// <param name="isNewLevel">Whether the flames of the level before were just handed over.</param>
    /// <returns>Whether the number is known.</returns>
    private bool SendFlames(ushort? onlyTo = null, bool isNewLevel = false) {
        if (ServerSaveData.UpdateFlames(isNewLevel) is not { } count ||
            !SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(ServerSaveData.FlamesVarName, out var index)) {
            return false;
        }

        var encodedCount = EncodeUtil.EncodeSaveDataValue(count);
        foreach (var playerId in _playerData.Keys) {
            if (onlyTo == null || onlyTo == playerId) {
                _netServer.GetUpdateManagerForClient(playerId)?.SetSaveUpdate(index, encodedCount);
            }
        }

        return true;
    }

    /// <summary>
    /// Update the number of freed grubs and send it to all players.
    /// </summary>
    /// <param name="added">How many grubs were freed just now.</param>
    /// <returns>The number of freed grubs.</returns>
    private int SendGrubs(int added) {
        if (!SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(ServerSaveData.GrubsVarName, out var index)) {
            return 0;
        }

        var count = ServerSaveData.UpdateGrubs(added);
        var encodedCount = EncodeUtil.EncodeSaveDataValue(count);
        foreach (var playerId in _playerData.Keys) {
            _netServer.GetUpdateManagerForClient(playerId)?.SetSaveUpdate(index, encodedCount);
        }

        return count;
    }

    /// <summary>
    /// Whether the given update for a geo rock or persistent item can only happen because a player did something.
    /// </summary>
    private bool IsOneWayChange(SaveUpdate packet) {
        if (packet.Value.Length == 0) {
            return false;
        }

        if (SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(packet.SaveDataIndex, out _)) {
            return packet.Value[0] == 1;
        }

        // Geo rocks store the number of hits that are left
        return SaveDataMapping.Instance.GeoRockIndices.TryGetValue(packet.SaveDataIndex, out _) && (
            !ServerSaveData.GlobalSaveData.TryGetValue(packet.SaveDataIndex, out var current) ||
            current.Length == 0 ||
            packet.Value[0] < current[0]
        );
    }

    /// <summary>
    /// Whether a value from a player has a length that values with this index can have.
    /// </summary>
    private static bool IsValidSaveValue(ushort index, byte[] value) {
        var mapping = SaveDataMapping.Instance;

        if ((index & SaveUpdate.GeoShare) != 0) {
            index = (ushort) (index & ~SaveUpdate.GeoShare);
            return value.Length == 1 && (mapping.GeoRockIndices.TryGetValue(index, out _) ||
                                         mapping.PersistentBoolIndices.TryGetValue(index, out _));
        }

        if (mapping.PlayerDataIndices.TryGetValue(index, out var name)) {
            return mapping.PlayerDataVarProperties.TryGetValue(name, out var varProps) &&
                   EncodeUtil.IsValidLength(varProps.VarType, value);
        }

        // Geo rocks can also have the number of hits that were left before
        return value.Length == 1 || value.Length == 2 && mapping.GeoRockIndices.TryGetValue(index, out _);
    }

    /// <summary>
    /// Handle a player resting at a bench, which brings back most enemies. They come back for everyone, or only for the
    /// resting player if players have their own enemies.
    /// </summary>
    private void HandleBenchRest(ushort id, ServerPlayerData playerData) {
        Logger.Info($"Player ({id}, {playerData.Username}) rested, resetting enemies");

        RemoveResetValues(ServerSaveData.GlobalSaveData);

        if (ServerSaveData.PlayerSaveData.TryGetValue(playerData.AuthKey, out var playerSaveData)) {
            RemoveResetValues(playerSaveData);
        }

        if (!FullSynchronisation) {
            return;
        }

        foreach (var otherId in _playerData.Keys) {
            if (otherId != id) {
                _netServer.GetUpdateManagerForClient(otherId)?.SetSaveUpdate(SaveUpdate.BenchRest, []);
            }
        }

        return;

        void RemoveResetValues(Dictionary<ushort, byte[]> saveData) {
            foreach (var index in new List<ushort>(saveData.Keys)) {
                if (SaveDataMapping.Instance.TryGetVarProperties(index, out var varProps) && varProps.Reset) {
                    saveData.Remove(index);
                }
            }
        }
    }

    /// <summary>
    /// Store a save update and send it to the other players if needed.
    /// </summary>
    private void HandleSaveUpdate(ushort id, SaveUpdate packet) {
        if (!ShareSaves) {
            return;
        }

        if (!_playerData.TryGetValue(id, out var playerData)) {
            Logger.Debug($"Could not process save update from unknown player ID: {id}");
            return;
        }

        // Every player sends the play time every 10 seconds, which is not worth a line in the log each time
        var updateText = $"Save update from ({id}, {playerData.Username}), index: {packet.SaveDataIndex}";
        if (SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(packet.SaveDataIndex, out var updateName) &&
            updateName == WorldPlayTime.Name) {
            Logger.Debug(updateText);
        } else {
            Logger.Info(updateText);
        }

        if (packet.SaveDataIndex == SaveUpdate.BenchRest) {
            HandleBenchRest(id, playerData);
            return;
        }

        if (!IsValidSaveValue(packet.SaveDataIndex, packet.Value)) {
            Logger.Debug($"  Ignoring value with invalid length: {packet.Value.Length}");
            return;
        }

        // With shared Geo, players keep their own Geo for when that is turned off
        if (packet.SaveDataIndex == SharedGeo.GeoIndex && SharedGeo.IsOn) {
            return;
        }

        // The player got their own share of the Geo from a geo rock or chest
        if ((packet.SaveDataIndex & SaveUpdate.GeoShare) != 0) {
            ServerSaveData.SetGeoShare(
                playerData.AuthKey,
                (ushort) (packet.SaveDataIndex & ~SaveUpdate.GeoShare),
                packet.Value
            );
            return;
        }

        // Find the properties for syncing this save update, based on whether it is a geo rock, player data or 
        // persistent bool/int item
        SaveDataMapping.VarProperties varProps;
        string pdVarName = null;
        if (SaveDataMapping.Instance.GeoRockIndices.TryGetValue(packet.SaveDataIndex, out var persistentItemData)) {
            Logger.Debug($"  Found GeoRockData: {persistentItemData.Id}, {persistentItemData.SceneName}");
            
            if (!SaveDataMapping.Instance.GeoRockBools.TryGetValue(persistentItemData, out _)) {
                return;
            }

            // The second value is the number of hits that were left before
            if (packet.Value.Length > 1 && !SharedGeo.IsOn) {
                ServerSaveData.AddGeoShare(packet.SaveDataIndex, packet.Value[1]);
            }

            varProps = new SaveDataMapping.VarProperties {
                Sync = true,
                SyncType = SaveDataMapping.SyncType.Server,
                IgnoreSceneHost = false
            };
        } else if (SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(packet.SaveDataIndex, out pdVarName)) {
            Logger.Debug($"  Found PlayerData: {pdVarName}");
            
            if (!SaveDataMapping.Instance.PlayerDataVarProperties.TryGetValue(pdVarName, out varProps)) {
                return;
            }
        } else if (SaveDataMapping.Instance.PersistentBoolIndices.TryGetValue(
            packet.SaveDataIndex, 
            out persistentItemData)
        ) {
            Logger.Debug($"  Found PersistentBoolData: {persistentItemData.Id}, {persistentItemData.SceneName}");
            
            if (!SaveDataMapping.Instance.PersistentBoolVarProperties.TryGetValue(persistentItemData, out varProps)) {
                return;
            }

            if (persistentItemData.Id.Contains("Chest") && !SharedGeo.IsOn && packet.Value.Length > 0 && packet.Value[0] == 1) {
                ServerSaveData.AddGeoShare(packet.SaveDataIndex, 1);
            }
        } else if (SaveDataMapping.Instance.PersistentIntIndices.TryGetValue(
            packet.SaveDataIndex, 
            out persistentItemData)
        ) {
            Logger.Debug($"  Found PersistentIntData: {persistentItemData.Id}, {persistentItemData.SceneName}");
            
            if (!SaveDataMapping.Instance.PersistentIntVarProperties.TryGetValue(persistentItemData, out varProps)) {
                return;
            }
        } else {
            Logger.Debug("  Could not find sync props for save update");
            return;
        }

        // Check whether this save update requires the player to be scene host and do the check for it
        // Changes that only go one way, such as opened doors and broken walls, are accepted from everyone
        var isOneWay = pdVarName == null
            ? IsOneWayChange(packet)
            : varProps.VarType == "System.Boolean" && packet.Value.Length > 0 && packet.Value[0] == 1 ||
              GuestProgress.IsAllowed(pdVarName, playerData.CurrentScene);
        var isOwn = varProps.Enemy && (!FullSynchronisation || OwnBosses && varProps.Boss);

        // A dream warrior is defeated for everyone, but each player takes the Essence themselves
        if (!isOwn && pdVarName != null && ServerSaveData.IsTakenEssence(pdVarName, packet.Value)) {
            ServerSaveData.GetPlayerSaveData(playerData.AuthKey)[packet.SaveDataIndex] = packet.Value;

            if (ServerSaveData.IsWarriorDefeated(packet.SaveDataIndex)) {
                return;
            }

            packet.Value = EncodeUtil.EncodeSaveDataValue(1);
            isOneWay = true;
        }

        if (FullSynchronisation && !isOwn && !varProps.IgnoreSceneHost && !playerData.IsSceneHost && !isOneWay) {
            Logger.Debug("  Player is not scene host, but should be for update, not broadcasting");
            return;
        }

        // The number of defeated dreamers follows from which ones are defeated. Adding what each player sends would count a
        // dreamer twice if two players defeated it
        if (pdVarName == GuardiansDefeatedName) {
            SendGuardiansDefeated();
            return;
        }

        // In the same way, the number of freed grubs follows from the bottles that are opened
        if (pdVarName == ServerSaveData.GrubsVarName) {
            return;
        }

        // The number of collected flames follows from which ones were taken. The player can have counted something else
        if (pdVarName == ServerSaveData.FlamesVarName && SendFlames(id)) {
            return;
        }

        // Each player sends the play time of the world as far as they know it, so only a higher one is new
        if (pdVarName == WorldPlayTime.Name &&
            ServerSaveData.GlobalSaveData.TryGetValue(packet.SaveDataIndex, out var storedTime) &&
            EncodeUtil.DecodeSaveDataValue(pdVarName, storedTime) is float stored &&
            EncodeUtil.DecodeSaveDataValue(pdVarName, packet.Value) is float sent && sent <= stored) {
            return;
        }

        // If players have their own enemies or bosses, the defeated ones only count for the player that defeated them
        if (varProps.SyncType == SaveDataMapping.SyncType.Player || isOwn) {
            Logger.Debug("  SyncType is Player");
            
            if (!ServerSaveData.PlayerSaveData.TryGetValue(playerData.AuthKey, out var playerSaveData)) {
                Logger.Debug("  No PlayerSaveData for player yet, creating one");
                playerSaveData = new Dictionary<ushort, byte[]>();
                ServerSaveData.PlayerSaveData[playerData.AuthKey] = playerSaveData;
            }
            
            Logger.Debug("  Storing player data");

            playerSaveData.TryGetValue(packet.SaveDataIndex, out var oldPlayerValue);
            playerSaveData[packet.SaveDataIndex] = packet.Value;
            SharedItems.OnSaveUpdate(playerData, packet.SaveDataIndex, oldPlayerValue, packet.Value);

            if (packet.Value.Length > 0 && packet.Value[0] == 1 && ServerSaveData.IsRandomGrub(packet.SaveDataIndex)) {
                SendGrubs(0);
            }
        } else if (varProps.SyncType == SaveDataMapping.SyncType.Server) {
            if (varProps.Additive) {
                if (pdVarName == null) {
                    Logger.Debug("  Cannot decode value, name for variable is null");
                    return;
                }

                object decodedCurrentValue = null;
                var decodedDeltaValue = EncodeUtil.DecodeSaveDataValue(pdVarName, packet.Value);

                if (!ServerSaveData.GlobalSaveData.TryGetValue(packet.SaveDataIndex, out var currentValue)) {
                    Logger.Debug($"No current value is stored in the global save data for: {pdVarName}");

                    if (varProps.InitialValue != null) {
                        Logger.Debug($"  Taking initial value: {varProps.InitialValue}");
                        decodedCurrentValue = varProps.InitialValue;
                    } else {
                        Logger.Debug("  No initial value defined, using delta as absolute");
                        packet.Value = EncodeUtil.EncodeSaveDataValue(decodedDeltaValue);
                    }
                } else {
                    decodedCurrentValue = EncodeUtil.DecodeSaveDataValue(pdVarName, currentValue);
                }

                if (decodedCurrentValue != null) {
                    object decodedNewValue;

                    if (decodedCurrentValue is int decodedCurrentInt && decodedDeltaValue is int decodedDeltaInt) {
                        // Counters never go below zero, also if a player's own number was a bit behind
                        decodedNewValue = System.Math.Max(0, decodedCurrentInt + decodedDeltaInt);
                    } else if (decodedCurrentValue is List<string> decodedCurrentStringList &&
                               decodedDeltaValue is List<string> decodedDeltaStringList) {

                        // Loop over the delta list and add only non-duplicates
                        foreach (var str in decodedDeltaStringList) {
                            if (!decodedCurrentStringList.Contains(str)) {
                                decodedCurrentStringList.Add(str);
                            }
                        }

                        decodedNewValue = decodedCurrentStringList;
                    } else {
                        Logger.Debug($"  Type of decoded values did not match: {decodedCurrentValue.GetType()}");
                        return;
                    }

                    packet.Value = EncodeUtil.EncodeSaveDataValue(decodedNewValue);
                }
            }
            
            Logger.Debug("  SyncType is Server, broadcasting save update");

            var grubs = pdVarName == null && packet.Value.Length > 0 && packet.Value[0] == 1
                && !ServerSaveData.IsRandomBottle(packet.SaveDataIndex)
                ? ServerSaveData.GetGrubs(packet.SaveDataIndex)
                : 0;
            var wasFreed = ServerSaveData.GlobalSaveData.TryGetValue(packet.SaveDataIndex, out var oldValue) &&
                           oldValue.Length > 0 && oldValue[0] == 1;
            
            ServerSaveData.GlobalSaveData[packet.SaveDataIndex] = packet.Value;
            
            foreach (var idPlayerDataPair in _playerData) {
                var otherId = idPlayerDataPair.Key;
                // For additive properties, it might happen (due to race conditions) that the resulting value needs to
                // be sent to the sender of this packet as well
                if (id == otherId && !varProps.Additive) {
                    continue;
                }

                _netServer.GetUpdateManagerForClient(otherId)?.SetSaveUpdate(packet.SaveDataIndex, packet.Value);
            }

            if (GuardianNames.Contains(pdVarName)) {
                SendGuardiansDefeated();
            }

            if (ServerSaveData.IsFlame(packet.SaveDataIndex)) {
                SendFlames(isNewLevel: pdVarName == ServerSaveData.GrimmchildLevelVarName &&
                                       (oldValue == null || !oldValue.SequenceEqual(packet.Value)));
            }

            // Also if it was freed before, because the sender counted it in their own game
            if (grubs > 0) {
                var count = SendGrubs(wasFreed ? 0 : grubs);

                // Only a bottle that the player broke just now, in its room, not one from their save
                if (!wasFreed && persistentItemData != null &&
                    playerData.CurrentScene == persistentItemData.SceneName &&
                    SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(ServerSaveData.GrubsVarName, out var grubsIndex)) {
                    AnnounceUnlock(playerData, grubsIndex, count, true);
                }
            }
        }
    }
    
    #endregion

    #region IServerManager methods

    /// <inheritdoc />
    public IServerPlayer GetPlayer(ushort id) {
        return TryGetPlayer(id, out var player) ? player : null;
    }

    /// <inheritdoc />
    public bool TryGetPlayer(ushort id, out IServerPlayer player) {
        var found = _playerData.TryGetValue(id, out var playerData);
        player = playerData;

        return found;
    }

    /// <summary>
    /// Check whether a given string message is valid for sending over the network.
    /// </summary>
    /// <param name="message">The string message to check.</param>
    /// <exception cref="ArgumentException">Thrown if the message is null, exceeds the max length or contains
    /// invalid characters.</exception>
    private void CheckValidMessage(string message) {
        if (message == null) {
            throw new ArgumentException("Message cannot be null");
        }

        if (message.Length > ChatMessage.MaxMessageLength) {
            throw new ArgumentException($"Message length exceeds max length of {ChatMessage.MaxMessageLength}");
        }
    }

    /// <inheritdoc />
    public void SendMessage(ushort id, string message) {
        CheckValidMessage(message);

        var updateManager = _netServer.GetUpdateManagerForClient(id);
        
        // Break message up in parts denoted by newline
        var messages = message.Split('\n');
        foreach (var line in messages) {
            updateManager?.AddChatMessage(line);
        }
    }

    /// <inheritdoc />
    public void SendMessage(IServerPlayer player, string message) {
        if (player == null) {
            throw new ArgumentException("Player cannot be null");
        }

        SendMessage(player.Id, message);
    }

    /// <inheritdoc />
    public void BroadcastMessage(string message) {
        CheckValidMessage(message);

        foreach (var player in _playerData.Values) {
            SendMessage(player.Id, message);
        }
    }

    /// <inheritdoc />
    public void DisconnectPlayer(ushort id, DisconnectReason reason) {
        if (!_playerData.TryGetValue(id, out _)) {
            throw new ArgumentException("There is no player connected with the given ID");
        }

        InternalDisconnectPlayer(id, reason);
    }

    /// <inheritdoc />
    public void ApplyServerSettings(ServerSettings serverSettings) {
        if (serverSettings == null) {
            throw new ArgumentException("Cannot apply null ServerSettings", nameof(serverSettings));
        }
    
        // If these ServerSettings instances are equal in value, we can immediately return
        if (InternalServerSettings.Equals(serverSettings)) {
            return;
        }
        
        // Set all properties of the given instance and then call the OnUpdate method to network the changes
        InternalServerSettings.SetAllProperties(serverSettings);
        OnUpdateServerSettings();
    }

    #endregion
}
