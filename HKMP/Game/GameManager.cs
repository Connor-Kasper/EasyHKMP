// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Game.Client;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Randomizer;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Server;
using Hkmp.Ui;
using Hkmp.Ui.Resources;
using Hkmp.Util;

namespace Hkmp.Game;

/// <summary>
/// Instantiates all necessary classes to start multiplayer activities.
/// </summary>
internal class GameManager {
    /// <summary>
    /// The net client instance for the mod.
    /// </summary>
    public readonly NetClient NetClient;
    /// <summary>
    /// The client manager instance for the mod.
    /// </summary>
    public readonly ClientManager ClientManager;
    /// <summary>
    /// The server manager instance for the mod.
    /// </summary>
    public readonly ModServerManager ServerManager;
    
    /// <summary>
    /// Constructs this GameManager instance by instantiating all other necessary classes.
    /// </summary>
    /// <param name="modSettings">The loaded ModSettings instance or null if no such instance could be
    /// loaded.</param>
    public GameManager(ModSettings modSettings) {
        ThreadUtil.Instantiate();

        UiFonts.LoadFonts();
        TextureManager.LoadTextures();

        var packetManager = new PacketManager();

        NetClient = new NetClient(packetManager);
        var netServer = new NetServer(packetManager);

        var clientServerSettings = new ServerSettings();
        if (modSettings.ServerSettings == null) {
            modSettings.ServerSettings = new ServerSettings();
        }
        var serverServerSettings = modSettings.ServerSettings;

        var uiManager = new UiManager(
            modSettings,
            NetClient
        );
        uiManager.Initialize();

        ServerManager = new ModServerManager(
            netServer,
            packetManager,
            serverServerSettings,
            uiManager,
            modSettings
        );
        ServerManager.Initialize();
        RandomPickups.Initialize();

        ClientManager = new ClientManager(
            NetClient,
            packetManager,
            uiManager,
            clientServerSettings,
            modSettings
        );
        ClientManager.Initialize(ServerManager);

        if (SecondCopy.IsOn) {
            new CoopGuest(uiManager, NetClient, ClientManager).Initialize();
        } else {
            uiManager.StartLocalCoop = () => CoopHost.Start(modSettings, ClientManager);

            // What is pressed in the menus already shows whether a controller is there twice
            MonoBehaviourUtil.Instance.OnUpdateEvent += PadTwins.Update;
        }
    }
}
