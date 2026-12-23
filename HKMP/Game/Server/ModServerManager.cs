// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Server;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Command.Server;
using Hkmp.Game.Server.Save;
using Hkmp.Game.Settings;
using Hkmp.Networking;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Server;
using Hkmp.Networking.Steam;
using Hkmp.Ui;
using Modding;

namespace Hkmp.Game.Server;

/// <summary>
/// Specialization of <see cref="ServerManager"/> that adds handlers for the mod specific things.
/// </summary>
internal class ModServerManager : ServerManager {
    /// <summary>
    /// The UiManager instance for registering events for starting and stopping a server.
    /// </summary>
    private readonly UiManager _uiManager;
    
    /// <summary>
    /// The mod settings instance for retrieving the auth key of the local player to set player save data when
    /// hosting a server.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// The net server, for choosing which kinds of connections it accepts.
    /// </summary>
    private readonly NetServer _netServer;

    /// <summary>
    /// How the current session is hosted.
    /// </summary>
    private HostMode _hostMode;

    /// <summary>
    /// The PIN of the current session, or 0 if it is not hosted over Steam.
    /// </summary>
    private uint _sessionPin;
    
    /// <summary>
    /// The settings command.
    /// </summary>
    private readonly SettingsCommand _settingsCommand;
    
    /// <summary>
    /// Save data that was loaded from selecting a save file. Will be retroactively applied to a server, if one was
    /// requested to be started after selecting a save file.
    /// </summary>
    private ServerSaveData _loadedLocalSaveData;

    /// <summary>
    /// Whether the current save file is, or was until hosting stopped, the shared world of a hosted session.
    /// </summary>
    private bool _isSharedWorld;
    
    public ModServerManager(
        NetServer netServer,
        PacketManager packetManager,
        ServerSettings serverSettings,
        UiManager uiManager,
        ModSettings modSettings
    ) : base(netServer, packetManager, serverSettings) {
        _uiManager = uiManager;
        _modSettings = modSettings;
        _netServer = netServer;
        _netServer.ShutdownEvent += OnHostingStopped;
        _settingsCommand = new SettingsCommand(this, InternalServerSettings);
    }

    /// <inheritdoc />
    public override void Initialize() {
        base.Initialize();
        
        // Start addon loading once all mods have finished loading
        ModHooks.FinishedLoadingModsHook += AddonManager.LoadAddons;

        // Register handlers for UI events
        _uiManager.RequestServerStartHostEvent += (port, hostMode) =>
            OnRequestServerStartHost(port, hostMode, _modSettings.SaveMode);
        _uiManager.RequestKickEvent += KickPlayer;
        _uiManager.RequestPermissionEvent += SetPermission;
        _uiManager.GetOtherPlayers = GetOtherPlayers;
        _uiManager.RequestServerStopHostEvent += Stop;

        // A new save file has no stored characters yet. This runs before hosting starts, because the UI starts hosting after
        // the original method
        On.GameManager.StartNewGame += (orig, self, permaDeathMode, bossRushMode) => {
            _loadedLocalSaveData = null;
            _isSharedWorld = false;

            orig(self, permaDeathMode, bossRushMode);
        };

        // Register application quit handler
        ModHooks.ApplicationQuitHook += Stop;
    }

    /// <summary>
    /// Callback method for when the UI requests the server to be started as a host.
    /// </summary>
    /// <param name="port">The port to start the server on.</param>
    /// <param name="hostMode">How other players can join.</param>
    /// <param name="saveMode">What is shared and saved.</param>
    private void OnRequestServerStartHost(int port, HostMode hostMode, SaveMode saveMode) {
        // Stop first, because a running server still needs the old values to clean up
        Stop();

        _isSharedWorld = saveMode.HasSharedWorld();

        if (_isSharedWorld) {
            // Get the global save data from the save manager, which obtains the global save data from the loaded
            // save file that the user selected
            ServerSaveData.GlobalSaveData = SaveManager.GetCurrentSaveData(true);
            PlayerData.instance.SetIntInternal(ServerSaveData.GrubsVarName, ServerSaveData.UpdateGrubs());

            // Then we import the player save data from the (potentially) loaded modded save file from the user selected
            // save file
            var storedData = _loadedLocalSaveData ?? new ServerSaveData();
            ServerSaveData.PlayerSaveData = storedData.PlayerSaveData;
            ServerSaveData.PlayerLocations = storedData.PlayerLocations;
            ServerSaveData.GeoShares = storedData.GeoShares;
            ServerSaveData.SharedItems = storedData.SharedItems;

            // Lastly, we get the player save data from the save manager, which obtains the player save data from the
            // loaded save file that the user selected. We add this data to the server save as the local player
            ServerSaveData.PlayerSaveData[_modSettings.AuthKey] = SaveManager.GetCurrentSaveData(false);
            ServerSaveData.SeparateTakenEssence(_modSettings.AuthKey);
            SharedGeo.OwnerKey = _modSettings.AuthKey;
        }

        var useSteam = hostMode != HostMode.Direct;

        _hostMode = hostMode;
        _sessionPin = useSteam ? JoinCode.CreatePin() : 0;
        _netServer.EnableSteamP2P = useSteam;
        _netServer.LocalOnlyUdp = useSteam;

        ShareSaves = _isSharedWorld;
        OwnBosses = saveMode.HasOwnBosses();

        Start(port, saveMode.HasSharedEnemies());

        if (useSteam && _netServer.SteamAddress != null) {
            _uiManager.OnHostingStarted(JoinCode.Encode(SteamP2P.LocalSteamId, _sessionPin));
            SteamLobby.CreateHostLobby(_sessionPin, hostMode == HostMode.SteamFriends);
        } else {
            _uiManager.OnHostingStarted(null);
        }
    }

    /// <summary>
    /// Callback method for when the server stops.
    /// </summary>
    private void OnHostingStopped() {
        _sessionPin = 0;
        SteamLobby.CloseHostLobby();
        _uiManager.OnHostingStopped();
    }

    /// <summary>
    /// Get the ID, name and permission of all connected players except the host.
    /// </summary>
    private List<(ushort Id, string Name, bool IsAllowed)> GetOtherPlayers() => Players
        .Where(player => player.AuthKey != _modSettings.AuthKey)
        .Select(player => (player.Id, player.Username, player.IsAuthorized))
        .ToList();

    /// <inheritdoc />
    protected override string CheckAccess(PeerId peer, uint joinPin) {
        // Direct connections are either the host itself, or allowed because the session is hosted that way
        if (!peer.IsSteam) {
            return null;
        }

        if (_sessionPin != 0 && joinPin == _sessionPin) {
            return null;
        }

        if (_hostMode == HostMode.SteamFriends && SteamP2P.IsFriend(peer.SteamId)) {
            return null;
        }

        return "Wrong or old join code. Ask the host for the current one.";
    }

    /// <inheritdoc />
    protected override void RegisterCommands() {
        base.RegisterCommands();

        CommandManager.RegisterCommand(_settingsCommand);
    }

    /// <inheritdoc />
    protected override void DeregisterCommands() {
        base.DeregisterCommands();
        
        CommandManager.DeregisterCommand(_settingsCommand);
    }

    /// <summary>
    /// Callback for when a local save is loaded.
    /// </summary>
    /// <param name="modSaveFile">The deserialized ModSaveFile instance.</param>
    public void OnLoadLocal(ModSaveFile modSaveFile) {
        _loadedLocalSaveData = modSaveFile.ToServerSaveData();
        _isSharedWorld = false;
    }

    /// <summary>
    /// Callback for when a local save is saved.
    /// </summary>
    /// <returns>The ModSaveFile instance to serialize to file.</returns>
    public ModSaveFile OnSaveLocal() {
        // Outside of a shared world, keep the characters that were stored with this save file before, instead of
        // overwriting them with those of an earlier session
        RecordAllLocations();

        lock (SaveDataLock) {
            return ModSaveFile.FromServerSaveData(
                _isSharedWorld ? ServerSaveData : _loadedLocalSaveData ?? new ServerSaveData()
            );
        }
    }
}
