// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Hkmp.Api.Server;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Command.Server;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Server.Save;
using Hkmp.Game.Settings;
using Hkmp.Networking;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Server;
using Hkmp.Networking.Steam;
using Hkmp.Ui;
using Modding;
using Logger = Hkmp.Logging.Logger;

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
    /// The PIN of the current session, or 0 if players connect with the IP address and port.
    /// </summary>
    private uint _sessionPin;

    /// <summary>
    /// How many wrong PINs one address may send in a session, so that nobody can try all of them.
    /// </summary>
    private const int MaxWrongPins = 10;

    /// <summary>
    /// How many wrong PINs each address sent in the current session.
    /// </summary>
    private readonly ConcurrentDictionary<string, int> _wrongPins = new();

    /// <summary>
    /// The port that the router passes on to us for the current session, or null.
    /// </summary>
    private RouterPort _routerPort;
    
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

    /// <summary>
    /// Whether the current save file was started just now, so nobody has played on it yet.
    /// </summary>
    private bool _isNewFile;
    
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
    protected override bool IsLocalCoop => _isLocalCoop;

    /// <inheritdoc />
    protected override bool IsPlayerTwo(string authKey) => _isLocalCoop && authKey == _modSettings.PlayerTwoKey;

    /// <summary>
    /// Whether two players play at this computer. Friends can still join them online, depending on the way of hosting.
    /// </summary>
    private bool _isLocalCoop;

    /// <summary>
    /// Whether items were shared before local co-op turned that on, or null outside of it.
    /// </summary>
    private bool? _hadSharedItems;

    /// <inheritdoc />
    public override void Initialize() {
        base.Initialize();
        
        // Start addon loading once all mods have finished loading
        ModHooks.FinishedLoadingModsHook += AddonManager.LoadAddons;

        // Register handlers for UI events
        _uiManager.RequestServerStartHostEvent += (port, hostMode, routerPort) =>
            OnRequestServerStartHost(
                port, hostMode, routerPort,
                // Player 2 has no files of their own
                CoopHost.Current != null ? SaveMode.SharedWorld : _modSettings.SaveMode
            );
        _uiManager.RequestKickEvent += KickPlayer;
        _uiManager.RequestPermissionEvent += SetPermission;
        _uiManager.GetOtherPlayers = GetOtherPlayers;
        _uiManager.RequestServerStopHostEvent += Stop;

        // A new save file has no stored characters yet. This runs before hosting starts, because the UI starts hosting after
        // the original method
        On.GameManager.StartNewGame += (orig, self, permaDeathMode, bossRushMode) => {
            _loadedLocalSaveData = null;
            _isSharedWorld = false;
            // Godhome has no items lying around
            _isNewFile = !bossRushMode;

            orig(self, permaDeathMode, bossRushMode);
        };
        On.GameManager.ContinueGame += (orig, self) => {
            _isNewFile = false;
            orig(self);
        };

        // Register application quit handler
        ModHooks.ApplicationQuitHook += () => {
            Stop();
            RouterPort.CloseAll();
        };
    }

    /// <summary>
    /// Callback method for when the UI requests the server to be started as a host.
    /// </summary>
    /// <param name="port">The port to start the server on.</param>
    /// <param name="hostMode">How other players can join.</param>
    /// <param name="routerPort">The port that the router passes on to us, or null.</param>
    /// <param name="saveMode">What is shared and saved.</param>
    private void OnRequestServerStartHost(int port, HostMode hostMode, RouterPort routerPort, SaveMode saveMode) {
        // Stop first, because a running server still needs the old values to clean up
        Stop();

        var useSteam = hostMode is not (HostMode.Direct or HostMode.LocalCoop);

        try {
            _isSharedWorld = saveMode.HasSharedWorld();

            if (_isSharedWorld) {
                // Get the global save data from the save manager, which obtains the global save data from the loaded
                // save file that the user selected
                ServerSaveData.GlobalSaveData = SaveManager.GetCurrentSaveData(true);

                // Then we import the player save data from the (potentially) loaded modded save file from the user selected
                // save file
                var storedData = _loadedLocalSaveData ?? new ServerSaveData();
                ServerSaveData.PlayerSaveData = storedData.PlayerSaveData;
                ServerSaveData.PlayerLocations = storedData.PlayerLocations;
                ServerSaveData.GeoShares = storedData.GeoShares;
                ServerSaveData.SharedItems = storedData.SharedItems;

                // Only a world that nobody has played in yet can be mixed up. After that it stays what it is
                ServerSaveData.Randomizer = storedData.Randomizer ??
                                            (_isNewFile && InternalServerSettings.IsRandomized ? CreateRandomizer() : null);
                _isNewFile = false;

                // Lastly, we get the player save data from the save manager, which obtains the player save data from the
                // loaded save file that the user selected. We add this data to the server save as the local player
                ServerSaveData.PlayerSaveData[_modSettings.AuthKey] = SaveManager.GetCurrentSaveData(false);
                ServerSaveData.SeparateTakenEssence(_modSettings.AuthKey);

                // In a randomized world, this depends on what the players took, so it needs all of the data
                PlayerData.instance.SetIntInternal(ServerSaveData.GrubsVarName, ServerSaveData.UpdateGrubs());

                // Older versions could count too many or too few flames, which kept the way to the Nightmare King closed
                if (ServerSaveData.UpdateFlames() is { } flames) {
                    PlayerData.instance.SetIntInternal(ServerSaveData.FlamesVarName, flames);
                }

                SharedGeo.OwnerKey = _modSettings.AuthKey;
            }

            _hostMode = hostMode;
            _isLocalCoop = CoopHost.Current != null;
            _sessionPin = useSteam ? JoinCode.CreatePin() : 0;
            _wrongPins.Clear();
            _routerPort = routerPort;
            _netServer.EnableSteamP2P = useSteam;
            _netServer.LocalOnlyUdp = hostMode is HostMode.SteamFriends or HostMode.CodeOnly or HostMode.LocalCoop;

            ShareSaves = _isSharedWorld;
            OwnBosses = saveMode.HasOwnBosses();

            if (IsLocalCoop) {
                // Only player 1 sees shops, talks to people and gets to see new things, so what they find is for both
                _hadSharedItems = InternalServerSettings.AreItemsShared;
                InternalServerSettings.AreItemsShared = true;
            }

            Start(port, saveMode.HasSharedEnemies());
        } catch {
            _isSharedWorld = false;
            _sessionPin = 0;
            routerPort?.Close();
            _routerPort = null;
            throw;
        }

        var hasSteam = useSteam && _netServer.SteamAddress != null;
        var joinCode = _routerPort != null ? JoinCode.Encode(_routerPort.Address, _routerPort.Port, _sessionPin) :
            hasSteam ? JoinCode.Encode(SteamP2P.LocalSteamId, _sessionPin) : null;
        _uiManager.OnHostingStarted(joinCode, hasSteam, _routerPort != null);

        if (hasSteam) {
            SteamLobby.CreateHostLobby(_sessionPin, hostMode != HostMode.CodeOnly, _routerPort == null);
        }
    }

    /// <summary>
    /// Mix up the items for the world that starts now.
    /// </summary>
    private static RandomizerData CreateRandomizer() {
        var randomizer = RandomizerData.Create((uint) Guid.NewGuid().GetHashCode());
        Logger.Info($"New randomized world with seed {randomizer.Seed}, {randomizer.Placements.Count} places");
        return randomizer.IsValid ? randomizer : null;
    }

    /// <summary>
    /// Callback method for when the server stops.
    /// </summary>
    private void OnHostingStopped() {
        if (_hadSharedItems != null) {
            InternalServerSettings.AreItemsShared = _hadSharedItems.Value;
            _hadSharedItems = null;
        }

        CoopHost.Current?.Stop();
        _isLocalCoop = false;

        _sessionPin = 0;
        _routerPort?.Close();
        _routerPort = null;
        SteamLobby.CloseHostLobby();
        _uiManager.OnHostingStopped();
    }

    /// <summary>
    /// Get the ID, name and permission of all connected players except the host, and player 2 at the same computer.
    /// </summary>
    private List<(ushort Id, string Name, bool IsAllowed)> GetOtherPlayers() => Players
        .Where(player => player.AuthKey != _modSettings.AuthKey && !IsPlayerTwo(player.AuthKey))
        .Select(player => (player.Id, player.Username, player.IsAuthorized))
        .ToList();

    /// <inheritdoc />
    protected override string CheckAccess(PeerId peer, uint joinPin) {
        // Direct connections are either the host itself, or allowed because the session is hosted that way. Only if the router
        // passes on a port, everyone on the internet can reach us
        if (!IsRemoteAddress(peer.Address)) {
            return null;
        }

        if (_wrongPins.TryGetValue(peer.Address, out var wrongPins) && wrongPins >= MaxWrongPins) {
            return "Too many wrong join codes. The host has to host again.";
        }

        if (_sessionPin != 0 && joinPin == _sessionPin) {
            return null;
        }

        if (_hostMode != HostMode.CodeOnly && peer.IsSteam && SteamP2P.IsFriend(peer.SteamId)) {
            return null;
        }

        // People who have no code at all, only the lobby of a friend, are not guessing
        if (joinPin != 0) {
            _wrongPins.AddOrUpdate(peer.Address, 1, (_, count) => count + 1);
        }

        return "Wrong or old join code. Ask the host for the current one.";
    }

    /// <inheritdoc />
    protected override bool IsRemoteAddress(string address) => base.IsRemoteAddress(address) ||
        _hostMode == HostMode.Internet && !(IPAddress.TryParse(address, out var ipAddress) && IPAddress.IsLoopback(ipAddress));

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
        RandomPickups.Set(_loadedLocalSaveData.Randomizer);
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
