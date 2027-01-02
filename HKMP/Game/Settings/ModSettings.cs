// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Game.Client;
using Hkmp.Menu;
using Modding.Converters;
using Newtonsoft.Json;

namespace Hkmp.Game.Settings;

/// <summary>
/// Settings class that stores user preferences.
/// </summary>
internal class ModSettings {
    /// <summary>
    /// The authentication key for the user.
    /// </summary>
    public string AuthKey { get; set; }

    /// <summary>
    /// The key of player 2 in local co-op, with which their character is stored in the world.
    /// </summary>
    public string PlayerTwoKey { get; set; }

    /// <summary>
    /// The name of player 2 in local co-op, or null for the normal one.
    /// </summary>
    public string PlayerTwoName { get; set; }

    /// <summary>
    /// The name of the skin of player 2 in local co-op, empty for the default skin, or null if none was chosen yet.
    /// </summary>
    public string PlayerTwoSkin { get; set; }

    /// <summary>
    /// Whether each player in local co-op has their own half of the screen, instead of both being in one picture.
    /// </summary>
    public bool SplitScreen { get; set; }

    /// <summary>
    /// The keybinds for HKMP.
    /// </summary>
    [JsonConverter(typeof(PlayerActionSetConverter))]
    public Keybinds Keybinds { get; set; } = new();

    /// <summary>
    /// The last used address to join a server.
    /// </summary>
    public string ConnectAddress { get; set; }

    /// <summary>
    /// The last used port to join a server.
    /// </summary>
    public int ConnectPort { get; set; } = -1;

    /// <summary>
    /// The last used username to join a server.
    /// </summary>
    public string Username { get; set; }

    /// <summary>
    /// Whether to display a UI element for the ping.
    /// </summary>
    public bool DisplayPing { get; set; }

    /// <summary>
    /// Where to show the health of other players.
    /// </summary>
    public HealthDisplay HealthDisplay { get; set; } = HealthDisplay.Both;

    /// <summary>
    /// Whether to show the emotes of other players.
    /// </summary>
    public bool ShowEmotes { get; set; } = true;

    /// <summary>
    /// Which skins of other players to show.
    /// </summary>
    public FriendSkins FriendSkins { get; set; } = FriendSkins.All;

    /// <summary>
    /// Set of addon names for addons that are disabled by the user.
    /// </summary>
    // ReSharper disable once AutoPropertyCanBeMadeGetOnly.Global
    public HashSet<string> DisabledAddons { get; set; } = [];

    /// <summary>
    /// The name of the skin that the player chose, or null for the default skin.
    /// </summary>
    public string Skin { get; set; }

    /// <summary>
    /// The skins that the player saved in the slots of the skin picker. Empty slots are null.
    /// </summary>
    public SkinPreset[] SkinPresets { get; set; } = [];

    /// <summary>
    /// Whether the skin picker opens when the player enters a multiplayer world.
    /// </summary>
    public bool OpenSkinPicker { get; set; } = true;

    /// <summary>
    /// What is shared and saved in games that we host.
    /// </summary>
    // ReSharper disable once AutoPropertyCanBeMadeGetOnly.Global
    public SaveMode SaveMode { get; set; } = SaveMode.SharedWorld;

    /// <summary>
    /// Whether to look on GitHub for a newer version of the mod when the game starts.
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Whether the player may be counted, see <see cref="Hkmp.Util.UserCount"/>.
    /// </summary>
    public bool CountMe { get; set; } = true;

    /// <summary>
    /// Whether the player was counted.
    /// </summary>
    public bool Counted { get; set; }

    /// <summary>
    /// The last day on which it was counted that the player played, or null if there is none.
    /// </summary>
    public string LastCountedDay { get; set; }

    /// <summary>
    /// The port for hosting a game with direct connections.
    /// </summary>
    public int HostPort { get; set; } = 26950;

    /// <summary>
    /// The last used server settings in a hosted server.
    /// </summary>
    public ServerSettings ServerSettings { get; set; }
}
