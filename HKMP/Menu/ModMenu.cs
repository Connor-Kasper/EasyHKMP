// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Hkmp.Game;
using Hkmp.Game.Client;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Util;
using Modding;
using Modding.Menu;
using Modding.Menu.Components;
using Modding.Menu.Config;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Menu;

/// <summary>
/// Class for building the HKMP mod menu.
/// </summary>
internal class ModMenu {
    /// <summary>
    /// The time in seconds that a modified setting needs to be stopped being modified by the user before being
    /// applied.
    /// </summary>
    private const float SettingApplyDelay = 1.5f;

    /// <summary>
    /// The height of an entry in the rules menu, and in the damage menu, which has longer descriptions.
    /// </summary>
    private const float RuleHeight = 115f;
    private const float DamageHeight = 150f;

    /// <summary>
    /// The text for options that cannot change during a game.
    /// </summary>
    private const string NextHostText = "Starts the next time you host.";

    /// <summary>
    /// The text for rules that the local player may not change.
    /// </summary>
    private const string HostOnlyText = "Only the host can change them, or allow you to.";

    /// <summary>
    /// The color of the values of options that cannot be changed.
    /// </summary>
    private static readonly Color ReadOnlyColor = new(0.6f, 0.6f, 0.6f);

    /// <summary>
    /// The options for saves, enemies and what happens to shared Geo when someone dies.
    /// </summary>
    private static readonly string[] SavesNames = ["Host's World", "Own Files"];
    private static readonly string[] EnemiesNames = ["Shared", "Shared, Own Bosses", "Own"];
    private static readonly string[] DeathNames = ["Geo in Shade", "No Geo Lost"];

    /// <summary>
    /// How much more health bosses get for each extra player, which is two settings in one option.
    /// </summary>
    private static readonly string[] BossHealthNames = ["Off", "+50%", "+100%"];

    /// <summary>
    /// How many kinds of items are shared, for the entry that opens the page of Shared Items.
    /// </summary>
    private static readonly string[] ItemsNames = ["Off", "Some", "All"];

    /// <summary>
    /// The key in <see cref="_ruleOptions"/> of the option that turns every kind of shared item on or off.
    /// </summary>
    private const string AllItemsName = "AllItems";

    /// <summary>
    /// Settings that live on the Game Modes page instead of Game Rules.
    /// </summary>
    private static readonly string[] ModeOrder = [
        nameof(ServerSettings.IsHealthShared),
        nameof(ServerSettings.IsRandomized)
    ];

    /// <summary>
    /// The order of the rules in the menu. Other rules come after these.
    /// </summary>
    private static readonly string[] RuleOrder = [
        nameof(ServerSettings.HasBossHealth),
        nameof(ServerSettings.StartNextToHost),
        nameof(ServerSettings.IsGeoShared),
        nameof(ServerSettings.KeepGeoOnDeath),
        nameof(ServerSettings.AreItemsShared),
        nameof(ServerSettings.IsEssenceShared),
        nameof(ServerSettings.IsPvpEnabled),
        nameof(ServerSettings.IsBodyDamageEnabled),
        nameof(ServerSettings.AllowParries),
        nameof(ServerSettings.AlwaysShowMapIcons),
        nameof(ServerSettings.OnlyBroadcastMapIconWithWaywardCompass),
        nameof(ServerSettings.DisplayNames),
        nameof(ServerSettings.ShowHealth),
        nameof(ServerSettings.AllowEmotes),
        nameof(ServerSettings.TeamsEnabled),
        nameof(ServerSettings.AllowSkins)
    ];

    /// <summary>
    /// The HKMP mod settings instance.
    /// </summary>
    private readonly ModSettings _modSettings;
    
    /// <summary>
    /// The client manager instance.
    /// </summary>
    private readonly ClientManager _clientManager;

    /// <summary>
    /// The server manager instance.
    /// </summary>
    private readonly ServerManager _serverManager;

    /// <summary>
    /// The net client instance.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// List of callbacks that should be fired if the server settings change.
    /// </summary>
    private readonly List<Action<ServerSettings>> _serverSettingsChangedCallbacks;
    
    /// <summary>
    /// The top-level HKMP mod menu.
    /// </summary>
    private MenuScreen _hkmpMenu;
    /// <summary>
    /// The menu containing the client settings. Needs to be a static variable here to allow it to be accessed by
    /// lambdas and modified.
    /// </summary>
    private MenuScreen _clientSettingsMenu;

    /// <summary>
    /// The menu containing the server settings. Needs to be a static variable here to allow it to be accessed by
    /// lambdas and modified.
    /// </summary>
    private MenuScreen _serverSettingsMenu;

    /// <summary>
    /// The menu containing the game modes.
    /// </summary>
    private MenuScreen _gameModesMenu;

    /// <summary>
    /// The menu for the amounts of damage that players deal to each other.
    /// </summary>
    private MenuScreen _damageSettingsMenu;

    /// <summary>
    /// The button that opens the rules menu.
    /// </summary>
    private MenuButton _rulesButton;

    /// <summary>
    /// The button that opens the game modes menu.
    /// </summary>
    private MenuButton _modesButton;

    /// <summary>
    /// The option for which save files are used.
    /// </summary>
    private MenuOptionHorizontal _savesOption;

    /// <summary>
    /// The option for whether everyone fights the same enemies.
    /// </summary>
    private MenuOptionHorizontal _enemiesOption;

    /// <summary>
    /// The menu with buttons that change several rules at once.
    /// </summary>
    private MenuScreen _presetsMenu;

    /// <summary>
    /// The menu with the kinds of items that can be shared.
    /// </summary>
    private MenuScreen _itemsMenu;

    /// <summary>
    /// The texts below the buttons in the presets menu, with what they say before the button is pressed.
    /// </summary>
    private readonly Dictionary<Text, string> _presetTexts = new();

    /// <summary>
    /// The options of the rules by the name of the setting.
    /// </summary>
    private readonly Dictionary<string, MenuOptionHorizontal> _ruleOptions = new();

    /// <summary>
    /// The entries of the rules menu from top to bottom, and where the visible ones go.
    /// </summary>
    private readonly List<RectTransform> _ruleEntries = [];
    private readonly List<Vector2> _ruleEntryPositions = [];

    /// <summary>
    /// The part of the rules menu that scrolls, and its height with all entries.
    /// </summary>
    private RectTransform _rulesContent;
    private float _rulesContentHeight;

    /// <summary>
    /// The rules that the server sent last.
    /// </summary>
    private readonly ServerSettings _receivedServerSettings = new();

    /// <summary>
    /// Whether rules were changed in the menu and not sent to the server yet.
    /// </summary>
    private bool _hasUnsentRules;

    /// <summary>
    /// Whether the server that we are connected to uses the world of the host.
    /// </summary>
    private bool _isServerWorldShared;

    /// <summary>
    /// Which enemies the server that we are connected to shares.
    /// </summary>
    private EnemyMode _serverEnemyMode;

    /// <summary>
    /// Whether the server that we are connected to lets us change the rules. Until it says so, we may not.
    /// </summary>
    private bool _isAllowedToChangeRules;

    /// <summary>
    /// Whether the rules in the menu can be changed: those for the next time we host, or those of the server if it allows us.
    /// </summary>
    private bool CanChangeRules => !_netClient.IsConnected || _isAllowedToChangeRules;

    /// <summary>
    /// The page for choosing and adding skins.
    /// </summary>
    private readonly SkinMenu _skinMenu;

    /// <summary>
    /// A local copy of the server settings for modification through the menu that will be used to either network to
    /// the server or modify our own hosted servers.
    /// </summary>
    private ServerSettings _localServerSettings;

    /// <summary>
    /// Coroutine that delays applying new server settings until no more changes are made within a certain time period.
    /// </summary>
    private Coroutine _delayedApplyServerSettingsRoutine;

    /// <summary>
    /// Coroutine that delays applying the team setting until no more changes are made within a certain time period.
    /// </summary>
    private Coroutine _delayedApplyTeamRoutine;

    /// <summary>
    /// The horizontal option for changing teams.
    /// </summary>
    private MenuOptionHorizontal _teamHorizontalOption;
    
    /// <summary>
    /// Whether the horizontal option for changing teams is enabled (as in, whether the user can modify their team).
    /// </summary>
    private bool _teamHorizontalOptionEnabled;
    
    /// <summary>
    /// Constructs the mod menu class for HKMP.
    /// </summary>
    /// <param name="modSettings">The mod settings for HKMP.</param>
    /// <param name="clientManager">The client manager to register a callback for when server settings are updated.
    /// </param>
    /// <param name="serverManager">The server manager to get the initial server settings and update them if we are
    /// not connected to a server.</param>
    /// <param name="netClient">The net client to network changes to the server settings if we are connected to a
    /// server.</param>
    public ModMenu(
        ModSettings modSettings, 
        ClientManager clientManager, 
        ServerManager serverManager, 
        NetClient netClient
    ) {
        _modSettings = modSettings;
        _clientManager = clientManager;
        _serverManager = serverManager;
        _netClient = netClient;
        _skinMenu = new SkinMenu(clientManager.SkinManager, clientManager.SkinClient, clientManager.SkinPicker, modSettings);

        _serverSettingsChangedCallbacks = [];
    }

    /// <summary>
    /// Initialize the mod menu by registering hooks.
    /// </summary>
    public void Initialize() {
        _netClient.ConnectEvent += serverInfo => {
            _isServerWorldShared = serverInfo.ShareSaves;
            _serverEnemyMode = !serverInfo.FullSynchronisation ? EnemyMode.Own :
                serverInfo.OwnBosses ? EnemyMode.SharedOwnBosses : EnemyMode.Shared;
            _isAllowedToChangeRules = false;
            OnClientConnectionChange(true);
            UpdateModeOptions();
        };
        _netClient.DisconnectEvent += () => {
            OnClientConnectionChange(false);
            _hasUnsentRules = false;
            _isAllowedToChangeRules = false;

            // Show our own rules again instead of those of the server
            OnServerSettingsChanged(_serverManager.InternalServerSettings);
            UpdateModeOptions();
        };
        _clientManager.RulePermissionEvent += isAllowed => {
            _isAllowedToChangeRules = isAllowed;
            UpdateModeOptions();
        };
        _clientManager.TeamChangedEvent += team => {
            if (_teamHorizontalOption) {
                _teamHorizontalOption.SetOptionTo((int) team);
            }
        };
        _clientManager.ServerSettingsChangedEvent += newSettings => {
            if (newSettings.TeamsEnabled != _teamHorizontalOptionEnabled) {
                ModifyTeamHorizontalOption(newSettings.TeamsEnabled);
            }

            OnServerSettingsChanged(KeepUnsentRules(newSettings));
        };
    }

    /// <summary>
    /// Keep the rules that were changed in the menu while the server was still handling an earlier change. Otherwise,
    /// the update for the earlier change would undo them.
    /// </summary>
    /// <param name="newSettings">The server settings that the server sent.</param>
    /// <returns>The server settings to show.</returns>
    private ServerSettings KeepUnsentRules(ServerSettings newSettings) {
        var settings = new ServerSettings();
        settings.SetAllProperties(newSettings);

        if (_hasUnsentRules) {
            foreach (var prop in typeof(ServerSettings).GetProperties()) {
                var value = prop.GetValue(_localServerSettings);
                if (!value.Equals(prop.GetValue(_receivedServerSettings))) {
                    prop.SetValue(settings, value);
                }
            }
        }

        _receivedServerSettings.SetAllProperties(newSettings);
        return settings;
    }

    /// <summary>
    /// Show server settings that were not changed with the options in the menu.
    /// </summary>
    private void OnServerSettingsChanged(ServerSettings newSettings) {
        foreach (var action in _serverSettingsChangedCallbacks) {
            action.Invoke(newSettings);
        }

        UpdateGeoOptions();
    }

    /// <summary>
    /// Create the mod menu for HKMP. This consists of client-side settings (such as HUD elements and keybinds) and
    /// server settings.
    /// </summary>
    /// <param name="modListMenu">The MenuScreen for the mod list menu to return to.</param>
    /// <returns>The built HKMP menu screen.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the menu could not be created due to missing
    /// implementation for a type in the server settings.</exception>
    public MenuScreen CreateMenu(MenuScreen modListMenu) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("HKMP", modListMenu, out _);

        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                c.AddMenuButton("Your Settings", new MenuButtonConfig {
                    Label = "Your Settings",
                    SubmitAction = _ => UIManager.instance.UIGoToDynamicMenu(_clientSettingsMenu),
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = "Your skin, team, keys and what is shown on the screen"
                    }
                });

                c.AddMenuButton("Game Rules", new MenuButtonConfig {
                    Label = "Game Rules",
                    SubmitAction = _ => {
                        // These can also be changed in the multiplayer menu
                        UpdateModeOptions();
                        OpenAtTop(_serverSettingsMenu);
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = "Saves, enemies, Geo, PvP and more. The host decides these."
                    }
                }, out _rulesButton);

                c.AddMenuButton("Game Modes", new MenuButtonConfig {
                    Label = "Game Modes",
                    SubmitAction = _ => {
                        UpdateModeOptions();
                        OpenAtTop(_gameModesMenu);
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = "Shared Health and Randomizer. The host decides these."
                    }
                }, out _modesButton);
            }
        );

        _hkmpMenu = builder.Build();

        _clientSettingsMenu = CreateClientSettingsMenu();
        _skinMenu.Create(_clientSettingsMenu);
        _serverSettingsMenu = CreateServerSettingsMenu();

        return _hkmpMenu;
    }

    /// <summary>
    /// Create the client settings menu.
    /// </summary>
    /// <returns>A <see cref="MenuScreen"/> for the client settings menu.</returns>
    private MenuScreen CreateClientSettingsMenu() {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("Your Settings", _hkmpMenu, out var backButton);

        AddScrollingContent(
            builder, backButton, _hkmpMenu, 11, 112f, c => {
                c.AddHorizontalOption(
                    "TeamOption",
                    new HorizontalOptionConfig {
                        Options = Enum.GetNames(typeof(Team)),
                        Label = "Team",
                        ApplySetting = (_, _) => { },
                        RefreshSetting = (s, _) => s.optionList.SetOptionTo((int) _clientManager.Team),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                        Description = new DescriptionInfo {
                            Text = ""
                        }
                    },
                    out _teamHorizontalOption
                );
                ModifyTeamHorizontalOption(_teamHorizontalOptionEnabled);

                c.AddMenuButton("Skins", new MenuButtonConfig {
                    Label = "Skins",
                    SubmitAction = button => {
                        SetFirstSelected(_clientSettingsMenu, button);
                        _skinMenu.Open();
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                    Description = new DescriptionInfo {
                        Text = "Choose how your knight looks, or add new skins"
                    }
                });

                MenuUtils.AddModMenuContent(
                    [
                        new IMenuMod.MenuEntry {
                            Name = "Ping Display",
                            Description = "Show your connection delay while playing with others",
                            Values = ["Off", "On"],
                            Saver = index => _modSettings.DisplayPing = index == 1,
                            Loader = () => _modSettings.DisplayPing ? 1 : 0
                        },
                        new IMenuMod.MenuEntry {
                            Name = "Friends' Health",
                            Description = "Where to show how many masks the other players have",
                            Values = ["Off", "Above Heads", "List", "Both"],
                            Saver = index => _modSettings.HealthDisplay = (HealthDisplay) index,
                            Loader = () => (int) _modSettings.HealthDisplay
                        },
                        new IMenuMod.MenuEntry {
                            Name = "Friends' Skins",
                            Description = "Built-in hides pictures that players made themselves",
                            Values = ["Off", "Built-in", "All"],
                            Saver = index => {
                                _modSettings.FriendSkins = (FriendSkins) index;
                                _clientManager.UpdateShownSkins();
                            },
                            Loader = () => (int) _modSettings.FriendSkins
                        },
                        new IMenuMod.MenuEntry {
                            Name = "Friends' Emotes",
                            Description = "Show the emotes of the other players",
                            Values = ["Off", "On"],
                            Saver = index => _modSettings.ShowEmotes = index == 1,
                            Loader = () => _modSettings.ShowEmotes ? 1 : 0
                        },
                        new IMenuMod.MenuEntry {
                            Name = "Count Me",
                            Description = "Counts how many people play. Sends nothing about you",
                            Values = ["Off", "On"],
                            Saver = index => _modSettings.CountMe = index == 1,
                            Loader = () => _modSettings.CountMe ? 1 : 0
                        }
                    ],
                    c,
                    _hkmpMenu
                );

                c.AddKeybind(
                    "OpenChatKeybind",
                    _modSettings.Keybinds.OpenChat,
                    new KeybindConfig {
                        Label = "Key to open the chat",
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    }
                );

                c.AddButtonBind(
                    "OpenChatButton",
                    _modSettings.Keybinds.OpenChatController,
                    new ButtonBindConfig {
                        Label = "Chat on a controller",
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    },
                    out _
                );

                c.AddKeybind(
                    "OpenEmotesKeybind",
                    _modSettings.Keybinds.OpenEmotes,
                    new KeybindConfig {
                        Label = "Hold for emotes",
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    }
                );

                c.AddButtonBind(
                    "OpenEmotesButton",
                    _modSettings.Keybinds.OpenEmotesController,
                    new ButtonBindConfig {
                        Label = "Emotes on a controller",
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu)
                    },
                    out _
                );
            }
        );

        return builder.Build();
    }

    /// <summary>
    /// Create the server settings menu.
    /// </summary>
    /// <returns>A <see cref="MenuScreen"/> for the server settings menu.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the menu could not be created due to missing
    /// implementation for a type in the server settings.</exception>
    private MenuScreen CreateServerSettingsMenu() {
        _serverSettingsChangedCallbacks.Clear();
        
        // We keep track of an instance of server settings specifically for this mod menu
        // If already connected before the menu was built, start from what the server sent
        _localServerSettings = (_netClient.IsConnected
            ? _receivedServerSettings
            : _serverManager.InternalServerSettings).GetCopy();

        var serverSettingsProps = typeof(ServerSettings).GetProperties();
        var damageProps = serverSettingsProps.Where(IsDamageAmount).ToArray();
        var itemProps = serverSettingsProps.Where(prop => SharedItemTable.Kinds.ContainsKey(prop.Name)).ToArray();
        var ruleProps = serverSettingsProps
            .Where(prop => !IsDamageAmount(prop) && !itemProps.Contains(prop) &&
                           !ModeOrder.Contains(prop.Name) &&
                           prop.Name != nameof(ServerSettings.HasDoubleBossHealth))
            .OrderBy(prop => RuleOrder.Contains(prop.Name) ? Array.IndexOf(RuleOrder, prop.Name) : RuleOrder.Length)
            .ToArray();

        var rulesMenu = CreateRulesMenu("Game Rules", _hkmpMenu, ruleProps, RuleHeight, 2, AddModeOptions, 2, AddSubmenuButtons);
        _gameModesMenu = CreateGameModesMenu();
        _damageSettingsMenu = CreateRulesMenu("PvP Damage", rulesMenu, damageProps, DamageHeight);
        _presetsMenu = CreatePresetsMenu(rulesMenu);
        _itemsMenu = CreateRulesMenu("Shared Items", rulesMenu, itemProps, RuleHeight, 1, AddAllItemsOption);

        UpdateModeOptions();

        return rulesMenu;
    }

    /// <summary>
    /// Create the Game Modes page, reached from the main page next to Game Rules.
    /// </summary>
    private MenuScreen CreateGameModesMenu() {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("Game Modes", _hkmpMenu, out _);

        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                foreach (var name in ModeOrder) {
                    AddMode(c, typeof(ServerSettings).GetProperty(name)!);
                }
            }
        );

        return builder.Build();
    }

    /// <summary>
    /// Add the option that turns a game mode on or off.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    /// <param name="prop">The server setting of the mode.</param>
    private void AddMode(ContentArea c, PropertyInfo prop) {
        var attr = prop.GetCustomAttribute<ModMenuSettingAttribute>();

        c.AddHorizontalOption(
            prop.Name,
            new HorizontalOptionConfig {
                Options = ["Off", "On"],
                Label = attr?.Name ?? prop.Name,
                ApplySetting = (s, i) => {
                    if (CanChangeRules && !(prop.Name == nameof(ServerSettings.IsRandomized) && !CanShareGeo)) {
                        prop.SetValue(_localServerSettings, i == 1);
                        HandleUpdateServerSettings();
                    } else {
                        s.optionList.SetOptionTo(GetIndex(_localServerSettings));
                    }
                },
                RefreshSetting = (s, _) => s.optionList.SetOptionTo(GetIndex(_localServerSettings)),
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                Description = attr?.Description != null
                    ? new DescriptionInfo { Text = attr.Description }
                    : null
            },
            out var option
        );
        option.menuSetting.RefreshValueFromGameSettings();
        _ruleOptions[prop.Name] = option;

        _serverSettingsChangedCallbacks.Add(newSettings => {
            if (GetIndex(_localServerSettings) != GetIndex(newSettings)) {
                option.SetOptionTo(GetIndex(newSettings));
                prop.SetValue(_localServerSettings, prop.GetValue(newSettings));
            }
        });

        return;

        int GetIndex(ServerSettings settings) => (bool) prop.GetValue(settings) ? 1 : 0;
    }

    /// <summary>
    /// Whether the given property of the server settings is an amount of damage.
    /// </summary>
    private static bool IsDamageAmount(PropertyInfo prop) => prop.PropertyType == typeof(byte);

    /// <summary>
    /// Add the options for which save files are used and which enemies are shared.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    private void AddModeOptions(ContentArea c) {
        _savesOption = AddModeOption(
            "SavesOption",
            "Saves",
            SavesNames,
            i => SaveModeExtensions.Create(i == 0, _modSettings.SaveMode.GetEnemyMode())
        );
        _enemiesOption = AddModeOption(
            "EnemiesOption",
            "Enemies",
            EnemiesNames,
            i => SaveModeExtensions.Create(_modSettings.SaveMode.HasSharedWorld(), EnemyMode.Shared - i)
        );

        return;

        MenuOptionHorizontal AddModeOption(string name, string label, string[] options, Func<int, SaveMode> getMode) {
            c.AddHorizontalOption(
                name,
                new HorizontalOptionConfig {
                    Options = options,
                    Label = label,
                    ApplySetting = (_, i) => {
                        // In a game, these show what the host chose for it
                        if (!_netClient.IsConnected) {
                            _modSettings.SaveMode = getMode.Invoke(i);
                        }

                        UpdateModeOptions();
                    },
                    RefreshSetting = (_, _) => { },
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                    Description = new DescriptionInfo {
                        Text = ""
                    }
                },
                out var option
            );

            return option;
        }
    }

    /// <summary>
    /// Show the current choices for saves and enemies, and what they mean.
    /// </summary>
    private void UpdateModeOptions() {
        if (!_savesOption || !_enemiesOption) {
            return;
        }

        // In a game, show what the host chose for it
        var isConnected = _netClient.IsConnected;
        var isWorldShared = isConnected ? _isServerWorldShared : _modSettings.SaveMode.HasSharedWorld();
        var enemyMode = isConnected ? _serverEnemyMode : _modSettings.SaveMode.GetEnemyMode();
        var whenText = isConnected ? "Chosen when the game was hosted." : NextHostText;

        _savesOption.SetOptionTo(isWorldShared ? 0 : 1);
        SetDescription(_savesOption, (isWorldShared
            ? isConnected ? "Everyone plays in the host's world." : "Everyone plays in your world."
            : "Everyone plays on their own file."
        ) + " " + whenText);

        _enemiesOption.SetOptionTo(EnemyMode.Shared - enemyMode);
        SetDescription(_enemiesOption, enemyMode switch {
            EnemyMode.Shared => "Everyone fights the same enemies.",
            EnemyMode.SharedOwnBosses => "Everyone beats bosses themselves.",
            _ => "Everyone fights their own enemies."
        } + " " + whenText);

        SetReadOnly(_savesOption, isConnected);
        SetReadOnly(_enemiesOption, isConnected);
        foreach (var pair in _ruleOptions) {
            SetReadOnly(pair.Value, !CanChangeRules || IsHostOnly(pair.Key));
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.IsRandomized), out var randomizerOption) && randomizerOption) {
            SetReadOnly(randomizerOption, !CanChangeRules || !CanShareGeo);
            SetDescription(randomizerOption, CanShareGeo
                ? "Mixes up abilities, spells, charms, shops and more. Only for new saves."
                : "Only works with Saves: Host's World"
            );
        }

        // It opens a page instead of changing its value
        if (_ruleOptions.TryGetValue(nameof(ServerSettings.AreItemsShared), out var itemsOption)) {
            SetReadOnly(itemsOption, true);
            itemsOption.optionText.color = CanChangeRules ? Color.white : ReadOnlyColor;
        }

        if (_rulesButton) {
            SetDescription(_rulesButton, CanChangeRules
                ? "Saves, enemies, Geo, PvP and more. The host decides these."
                : "The rules of this game. " + HostOnlyText
            );
        }

        if (_modesButton) {
            SetDescription(_modesButton, CanChangeRules
                ? "Shared Health and Randomizer. The host decides these."
                : "The game modes of this game. " + HostOnlyText
            );
        }

        UpdateGeoOptions();
    }

    /// <summary>
    /// The kinds of items that are shared, as shown in the menu.
    /// </summary>
    private HashSet<string> GetSharedKinds() => CanShareGeo ? _localServerSettings.GetSharedItemKinds() : [];

    /// <summary>
    /// Get whether no, some or all kinds of items are shared, as the index in <see cref="ItemsNames"/>.
    /// </summary>
    private int GetItemsIndex() {
        var count = GetSharedKinds().Count;
        return count == 0 ? 0 : count < SharedItemTable.Kinds.Count ? 1 : 2;
    }

    /// <summary>
    /// Share a kind of item or not. Turning one on while nothing is shared shares only that one, and turning off the last
    /// one turns the rule off.
    /// </summary>
    private void SetItemKind(string kind, bool isOn) {
        var settings = _localServerSettings;
        if (isOn && !settings.AreItemsShared) {
            SetAllKinds(false);
            settings.AreItemsShared = true;
        }

        ReflectionHelper.SetProperty(settings, kind, isOn);

        // Off is stored like before there were kinds, so turning the rule on shares everything again
        if (settings.GetSharedItemKinds().Count == 0) {
            settings.AreItemsShared = false;
            SetAllKinds(true);
        }

        HandleUpdateServerSettings();
    }

    private void SetAllKinds(bool isOn) {
        foreach (var kind in SharedItemTable.Kinds.Keys) {
            ReflectionHelper.SetProperty(_localServerSettings, kind, isOn);
        }
    }

    /// <summary>
    /// Add the option at the top of the page of Shared Items that turns every kind on or off.
    /// </summary>
    private void AddAllItemsOption(ContentArea c) {
        c.AddHorizontalOption(
            AllItemsName,
            new HorizontalOptionConfig {
                Options = ["Off", "On"],
                Label = "All Items",
                ApplySetting = (_, i) => {
                    if (CanChangeRules && CanShareGeo) {
                        _localServerSettings.AreItemsShared = i == 1;
                        SetAllKinds(true);
                        HandleUpdateServerSettings();
                    }

                    UpdateGeoOptions();
                },
                RefreshSetting = (s, _) => s.optionList.SetOptionTo(GetItemsIndex() == 2 ? 1 : 0),
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_serverSettingsMenu),
                Description = new DescriptionInfo {
                    Text = ""
                }
            },
            out var option
        );
        _ruleOptions[AllItemsName] = option;
    }

    /// <summary>
    /// Whether a rule is only for the host to change, even for players that the host allows to change the others.
    /// </summary>
    private bool IsHostOnly(string name) =>
        name == nameof(ServerSettings.StartNextToHost) && _netClient.IsConnected && !_serverManager.IsRunning;

    /// <summary>
    /// Show whether an option can be changed: without the arrows beside its value if it cannot.
    /// </summary>
    private static void SetReadOnly(MenuOptionHorizontal option, bool isReadOnly) {
        if (!option) {
            return;
        }

        option.optionText.color = isReadOnly ? ReadOnlyColor : Color.white;
        foreach (var name in new[] { "CursorLeft", "CursorRight" }) {
            if (option.transform.Find(name)?.GetComponent<Image>() is { } image) {
                image.enabled = !isReadOnly;
            }
        }
    }

    /// <summary>
    /// Get how much more health bosses get, as the index in <see cref="BossHealthNames"/>.
    /// </summary>
    private static int GetBossHealthIndex(ServerSettings settings) =>
        !settings.HasBossHealth ? 0 : settings.HasDoubleBossHealth ? 2 : 1;

    /// <summary>
    /// Whether Geo, items and Essence can be shared, which needs the world of the host.
    /// </summary>
    private bool CanShareGeo => _netClient.IsConnected ? _isServerWorldShared : _modSettings.SaveMode.HasSharedWorld();

    /// <summary>
    /// Show whether Geo is shared, and only if it is, the option for what happens to it when someone dies.
    /// </summary>
    private void UpdateGeoOptions() {
        if (_ruleOptions.TryGetValue(nameof(ServerSettings.AreItemsShared), out var itemOption) && itemOption) {
            itemOption.SetOptionTo(GetItemsIndex());
            SetDescription(itemOption, CanShareGeo
                ? "When one player finds an item, everyone gets it. Choose which kinds."
                : "Only works with Saves: Host's World"
            );
        }

        var kinds = GetSharedKinds();
        foreach (var kind in SharedItemTable.Kinds.Keys) {
            if (_ruleOptions.TryGetValue(kind, out var kindOption) && kindOption) {
                kindOption.SetOptionTo(kinds.Contains(kind) ? 1 : 0);
            }
        }

        if (_ruleOptions.TryGetValue(AllItemsName, out var allOption) && allOption) {
            allOption.SetOptionTo(GetItemsIndex() == 2 ? 1 : 0);
            SetDescription(allOption, CanShareGeo
                ? "Turn every kind of item below on or off"
                : "Only works with Saves: Host's World"
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.StartNextToHost), out var startOption) && startOption) {
            SetDescription(startOption, !CanShareGeo
                ? "Only works with Saves: Host's World"
                : _localServerSettings.StartNextToHost
                    ? "Players who join for the first time start where the host is"
                    : "Players who join for the first time start a new game at King's Pass"
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.HasBossHealth), out var bossOption) && bossOption) {
            var enemyMode = _netClient.IsConnected ? _serverEnemyMode : _modSettings.SaveMode.GetEnemyMode();
            SetDescription(bossOption, enemyMode == EnemyMode.Shared
                ? GetBossHealthIndex(_localServerSettings) switch {
                    1 => "Bosses get 50% more health for each extra player in the room",
                    2 => "Bosses get 100% more health for each extra player in the room",
                    _ => "Bosses get more health for each extra player in the room"
                }
                : "Only works with Enemies: Shared"
            );
        }

        if (_ruleOptions.TryGetValue(nameof(ServerSettings.IsEssenceShared), out var essenceOption) && essenceOption) {
            essenceOption.SetOptionTo(CanShareGeo && _localServerSettings.IsEssenceShared ? 1 : 0);
            SetDescription(essenceOption, CanShareGeo
                ? "Everyone gets the Essence that one player collects"
                : "Only works with Saves: Host's World"
            );
        }

        if (!_ruleOptions.TryGetValue(nameof(ServerSettings.IsGeoShared), out var geoOption) || !geoOption ||
            !_ruleOptions.TryGetValue(nameof(ServerSettings.KeepGeoOnDeath), out var deathOption) || !deathOption) {
            return;
        }

        var isShared = CanShareGeo && _localServerSettings.IsGeoShared;

        geoOption.SetOptionTo(isShared ? 1 : 0);
        SetDescription(geoOption, CanShareGeo
            ? "Everyone uses the same Geo. Each piece can be picked up once."
            : "Only works with Saves: Host's World"
        );
        SetDescription(deathOption, _localServerSettings.KeepGeoOnDeath
            ? "The shared Geo stays when someone dies"
            : "The Geo goes in their shade. Beat it to get it back for everyone."
        );

        if (!isShared && deathOption.gameObject == EventSystem.current?.currentSelectedGameObject) {
            geoOption.Select();
        }

        deathOption.gameObject.SetActive(isShared);

        // Close the gap that a hidden entry leaves
        var index = 0;
        foreach (var entry in _ruleEntries.Where(entry => entry.gameObject.activeSelf)) {
            entry.anchoredPosition = _ruleEntryPositions[index++];
        }

        _rulesContent.sizeDelta = new Vector2(
            _rulesContent.sizeDelta.x,
            _rulesContentHeight - (_ruleEntries.Count - index) * RuleHeight
        );

        // Skip the hidden entry when moving through the menu
        var selectables = _ruleEntries
            .Where(entry => entry.gameObject.activeSelf)
            .Select(entry => entry.GetComponent<Selectable>())
            .ToList();
        var geoIndex = selectables.IndexOf(geoOption);
        for (var i = geoIndex; i < geoIndex + 2; i++) {
            var upper = selectables[i].navigation;
            upper.selectOnDown = selectables[i + 1];
            selectables[i].navigation = upper;

            var lower = selectables[i + 1].navigation;
            lower.selectOnUp = selectables[i];
            selectables[i + 1].navigation = lower;
        }
    }

    /// <summary>
    /// Change the text that is shown below a menu entry when it is selected.
    /// </summary>
    internal static void SetDescription(MenuSelectable entry, string text) =>
        entry.transform.Find("Description").GetComponent<Text>().text = text;

    /// <summary>
    /// Set the entry that is selected when the given menu opens.
    /// </summary>
    private static void SetFirstSelected(MenuScreen menu, Selectable entry) {
        menu.defaultHighlight = entry;
        menu.GetComponent<AutoSelector>().Start = entry;
    }

    /// <summary>
    /// Go to a menu with its first entry selected.
    /// </summary>
    private static void OpenAtTop(MenuScreen menu) {
        var firstEntry = menu.content.GetComponentsInChildren<MenuSelectable>(true).FirstOrDefault();
        if (firstEntry) {
            SetFirstSelected(menu, firstEntry);
        }

        var scrollRect = menu.GetComponentInChildren<ScrollRect>(true);
        if (scrollRect) {
            // Not with the scrollbar, since that does not work for a menu that was never open
            scrollRect.content.anchoredPosition = new Vector2(scrollRect.content.anchoredPosition.x, 0f);
        }

        UIManager.instance.UIGoToDynamicMenu(menu);
    }

    /// <summary>
    /// Add the buttons that go to the other menus with rules.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    private void AddSubmenuButtons(ContentArea c) {
        AddButton("DamageMenu", "PvP Damage", "How much each attack hurts other players", () => {
            OpenAtTop(_damageSettingsMenu);
        });
        AddButton("PresetsMenu", "Presets", "Change several rules at once, or put everything back to normal", () => {
            foreach (var pair in _presetTexts) {
                pair.Key.text = pair.Value;
            }

            OpenAtTop(_presetsMenu);
        });

        return;

        void AddButton(string name, string label, string description, Action onPress) => c.AddMenuButton(
            name,
            new MenuButtonConfig {
                Label = label,
                SubmitAction = button => {
                    // Come back to this button instead of the first entry
                    SetFirstSelected(_serverSettingsMenu, button);
                    onPress.Invoke();
                },
                Proceed = true,
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                Description = new DescriptionInfo {
                    Text = description
                }
            }
        );
    }

    /// <summary>
    /// Create the menu with the buttons that set several rules at once.
    /// </summary>
    /// <param name="rulesMenu">The menu to go back to.</param>
    private MenuScreen CreatePresetsMenu(MenuScreen rulesMenu) {
        _presetTexts.Clear();

        var builder = MenuUtils.CreateMenuBuilderWithBackButton("Presets", rulesMenu, out _);
        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                AddButton(
                    c,
                    "CoopPreset",
                    "Use Co-op Rules",
                    "PvP off, everyone on the map, names and health shown. The rest stays.",
                    "Co-op rules are on",
                    () => ChangeRules(rules => {
                        rules.IsPvpEnabled = false;
                        rules.AlwaysShowMapIcons = true;
                        rules.DisplayNames = true;
                        rules.ShowHealth = true;
                    })
                );
                AddButton(
                    c,
                    "PvpPreset",
                    "Use PvP Rules",
                    "PvP on, only compass wearers on the map, names shown, health hidden. The rest stays.",
                    "PvP rules are on",
                    () => ChangeRules(rules => {
                        rules.IsPvpEnabled = true;
                        rules.AlwaysShowMapIcons = false;
                        rules.OnlyBroadcastMapIconWithWaywardCompass = true;
                        rules.DisplayNames = true;
                        rules.ShowHealth = false;
                    })
                );
                AddButton(
                    c,
                    "ResetRules",
                    "Reset All Rules",
                    "Put every rule and mode back to normal, also Saves, Enemies, Shared Geo, Shared Items and PvP Damage",
                    "All rules are back to normal",
                    () => {
                        if (!CanChangeRules) {
                            return;
                        }

                        _modSettings.SaveMode = SaveMode.SharedWorld;
                        ChangeRules(rules => rules.SetAllProperties(new ServerSettings()));
                        UpdateModeOptions();
                    }
                );
            }
        );

        return builder.Build();

        void AddButton(ContentArea c, string name, string label, string description, string doneText, Action onPress) {
            c.AddMenuButton(
                name,
                new MenuButtonConfig {
                    Label = label,
                    SubmitAction = button => {
                        onPress.Invoke();
                        SetDescription(button, CanChangeRules ? doneText : HostOnlyText);
                    },
                    Proceed = false,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(rulesMenu),
                    Description = new DescriptionInfo {
                        Text = description
                    }
                },
                out var menuButton
            );
            _presetTexts[menuButton.transform.Find("Description").GetComponent<Text>()] = description;
        }
    }

    /// <summary>
    /// Change several server settings at once and show them in the menu.
    /// </summary>
    /// <param name="change">Action that changes the given settings.</param>
    private void ChangeRules(Action<ServerSettings> change) {
        if (!CanChangeRules) {
            return;
        }

        var newSettings = _localServerSettings.GetCopy();
        change.Invoke(newSettings);

        // These update the menu options and our local settings
        OnServerSettingsChanged(newSettings);

        HandleUpdateServerSettings();
    }

    /// <summary>
    /// Add entries to a menu that scroll if there is no room for all of them.
    /// </summary>
    /// <param name="builder">The builder of the menu.</param>
    /// <param name="backButton">The back button of the menu.</param>
    /// <param name="parentMenu">The menu to go back to.</param>
    /// <param name="count">The number of entries.</param>
    /// <param name="entryHeight">The height of an entry.</param>
    /// <param name="addEntries">Action that adds the entries.</param>
    /// <returns>The object that has the entries.</returns>
    private static GameObject AddScrollingContent(
        MenuBuilder builder,
        MenuButton backButton,
        MenuScreen parentMenu,
        int count,
        float entryHeight,
        Action<ContentArea> addEntries
    ) {
        GameObject content = null;

        builder.AddContent(new NullContentLayout(), nullContentArea => {
            nullContentArea.AddScrollPaneContent(
                new ScrollbarConfig {
                    Navigation = new Navigation {
                        mode = Navigation.Mode.Explicit,
                        selectOnUp = backButton,
                        selectOnDown = backButton
                    },
                    Position = new AnchoredPosition {
                        ChildAnchor = new Vector2(0.0f, 1f),
                        ParentAnchor = new Vector2(1f, 1f),
                        Offset = new Vector2(-310f, 0.0f)
                    },
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu)
                },
                new RelLength(count * entryHeight),
                RegularGridLayout.CreateVerticalLayout(entryHeight),
                scrollGridContentArea => {
                    content = scrollGridContentArea.ContentObject;
                    addEntries.Invoke(scrollGridContentArea);
                },
                out _,
                out var scrollbar
            );

            foreach (Transform entry in content!.transform) {
                UnityEngine.Object.DestroyImmediate(entry.GetComponent<ScrollPaneSelector>());

                var scroller = entry.gameObject.AddComponent<ScrollToSelected>();
                scroller.Content = (RectTransform) content.transform;
                scroller.Margin = entryHeight / 2f;
            }

            AddScrollHint(nullContentArea, scrollbar);
        });

        return content;
    }

    /// <summary>
    /// Create a scrolling menu with an option for each of the given server settings.
    /// </summary>
    /// <param name="title">The title of the menu.</param>
    /// <param name="parentMenu">The menu to go back to.</param>
    /// <param name="serverSettingsProps">The properties of the server settings to show.</param>
    /// <param name="entryHeight">The height of an entry.</param>
    /// <param name="countBefore">The number of entries that are added before the settings.</param>
    /// <param name="addBefore">Action that adds these entries, or null.</param>
    /// <param name="countAfter">The number of entries that are added after the settings.</param>
    /// <param name="addAfter">Action that adds these entries, or null.</param>
    /// <returns>The built menu screen.</returns>
    private MenuScreen CreateRulesMenu(
        string title,
        MenuScreen parentMenu,
        PropertyInfo[] serverSettingsProps,
        float entryHeight,
        int countBefore = 0,
        Action<ContentArea> addBefore = null,
        int countAfter = 0,
        Action<ContentArea> addAfter = null
    ) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton(
            title,
            parentMenu,
            out var serverSettingsBackButton
        );

        var content = AddScrollingContent(
            builder, serverSettingsBackButton, parentMenu,
            serverSettingsProps.Length + countBefore + countAfter, entryHeight, scrollGridContentArea => {
                addBefore?.Invoke(scrollGridContentArea);

                foreach (var propInfo in serverSettingsProps) {
                    var name = propInfo.Name;
                    var type = propInfo.PropertyType;

                    // Define variables for the eventual creation of an individual setting that depend on the
                    // type of the setting (for example, the options will be different for a byte than for a bool)
                    string[] options;
                    Action<int> saver;
                    Func<int> loader;
                    // This action will be invoked whenever the server settings are changed externally, so outside
                    // the mod menu
                    Action<ServerSettings, MenuOptionHorizontal> serverSettingsChangedAction;

                    if (type == typeof(bool) && SharedItemTable.Kinds.ContainsKey(name)) {
                        options = ["Off", "On"];
                        saver = i => {
                            if (CanShareGeo) {
                                SetItemKind(name, i == 1);
                            }

                            UpdateGeoOptions();
                        };
                        loader = () => GetSharedKinds().Contains(name) ? 1 : 0;
                        serverSettingsChangedAction = (newSettings, _) => ReflectionHelper.SetProperty(
                            _localServerSettings, name, ReflectionHelper.GetProperty<ServerSettings, bool>(newSettings, name)
                        );
                    } else if (name == nameof(ServerSettings.AreItemsShared)) {
                        // Opens the page with the kinds of items, also to only look at them
                        options = ItemsNames;
                        saver = _ => {
                            UpdateGeoOptions();
                            SetFirstSelected(_serverSettingsMenu, _ruleOptions[name]);
                            OpenAtTop(_itemsMenu);
                        };
                        loader = () => GetItemsIndex();
                        serverSettingsChangedAction = (newSettings, _) =>
                            _localServerSettings.AreItemsShared = newSettings.AreItemsShared;
                    } else if (name == nameof(ServerSettings.HasBossHealth)) {
                        options = BossHealthNames;
                        saver = i => {
                            _localServerSettings.HasBossHealth = i > 0;
                            _localServerSettings.HasDoubleBossHealth = i == 2;
                            HandleUpdateServerSettings();
                            UpdateGeoOptions();
                        };
                        loader = () => GetBossHealthIndex(_localServerSettings);
                        serverSettingsChangedAction = (newSettings, horizontalOptionToChange) => {
                            _localServerSettings.HasBossHealth = newSettings.HasBossHealth;
                            _localServerSettings.HasDoubleBossHealth = newSettings.HasDoubleBossHealth;
                            horizontalOptionToChange.SetOptionTo(GetBossHealthIndex(newSettings));
                        };
                    } else if (type == typeof(bool)) {
                        options = name == nameof(ServerSettings.KeepGeoOnDeath) ? DeathNames : ["Off", "On"];

                        saver = i => {
                            if (name is not (nameof(ServerSettings.IsGeoShared) or nameof(ServerSettings.AreItemsShared) or
                                    nameof(ServerSettings.IsEssenceShared)) ||
                                CanShareGeo) {
                                ReflectionHelper.SetProperty(_localServerSettings, name, i == 1);
                                HandleUpdateServerSettings();
                            }

                            UpdateGeoOptions();
                        };
                        loader = () => ReflectionHelper.GetProperty<ServerSettings, bool>(_localServerSettings, name)
                            ? 1
                            : 0;

                        serverSettingsChangedAction = (newSettings, horizontalOptionToChange) => {
                            // Get the old and new values and check whether there is a change
                            var oldValue = ReflectionHelper.GetProperty<ServerSettings, bool>(_localServerSettings, name);
                            var newValue = ReflectionHelper.GetProperty<ServerSettings, bool>(newSettings, name);

                            if (oldValue != newValue) {
                                // Set the mod menu option and update our local server settings instance
                                horizontalOptionToChange.SetOptionTo(newValue ? 1 : 0);
                                ReflectionHelper.SetProperty(_localServerSettings, name, newValue);
                            }
                        };
                    } else if (type == typeof(byte) && name.EndsWith("Damage")) {
                        // If the field is for the amount of damage for something, we fill the values with 0 through 20
                        options = new string[21];
                        for (var i = 0; i <= 20; i++) {
                            options[i] = i.ToString();
                        }

                        saver = i => {
                            ReflectionHelper.SetProperty(_localServerSettings, name, (byte) i);
                            HandleUpdateServerSettings();
                        };
                        loader = () => ReflectionHelper.GetProperty<ServerSettings, byte>(_localServerSettings, name);

                        serverSettingsChangedAction = (newSettings, horizontalOptionToChange) => {
                            // Get the old and new values and check whether there is a change
                            var oldValue = ReflectionHelper.GetProperty<ServerSettings, byte>(_localServerSettings, name);
                            var newValue = ReflectionHelper.GetProperty<ServerSettings, byte>(newSettings, name);

                            if (oldValue != newValue) {
                                // Set the mod menu option and update our local server settings instance
                                horizontalOptionToChange.SetOptionTo(newValue);
                                ReflectionHelper.SetProperty(_localServerSettings, name, newValue);
                            }
                        };
                    } else {
                        throw new InvalidOperationException(
                            $"Could not make menu entry for unknown field type: {type}, for field: {name}");
                    }

                    // Try to obtain the label and description of the setting using the mod menu attribute
                    var label = name;
                    DescriptionInfo? descriptionInfo = null;
                    var menuSettingAttr = propInfo.GetCustomAttribute<ModMenuSettingAttribute>();
                    if (menuSettingAttr != null) {
                        label = menuSettingAttr.Name;
                        if (menuSettingAttr.Description != null) {
                            descriptionInfo = new DescriptionInfo {
                                Text = menuSettingAttr.Description
                            };
                        }
                    }

                    scrollGridContentArea.AddHorizontalOption(
                        name,
                        new HorizontalOptionConfig {
                            Options = options,
                            Label = label,
                            ApplySetting = (s, i) => {
                                // The server would not accept it, so keep showing its rules
                                if (CanChangeRules && !IsHostOnly(name) || name == nameof(ServerSettings.AreItemsShared)) {
                                    saver.Invoke(i);
                                } else {
                                    s.optionList.SetOptionTo(loader.Invoke());
                                }
                            },
                            RefreshSetting = (s, _) => s.optionList.SetOptionTo(loader.Invoke()),
                            CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu),
                            Description = descriptionInfo
                        },
                        out var horizontalOption
                    );
                    horizontalOption.menuSetting.RefreshValueFromGameSettings();
                    _ruleOptions[name] = horizontalOption;

                    _serverSettingsChangedCallbacks.Add(newSettings => {
                        serverSettingsChangedAction.Invoke(newSettings, horizontalOption);
                    });
                }

                addAfter?.Invoke(scrollGridContentArea);
            }
        );

        var menu = builder.Build();

        if (parentMenu == _hkmpMenu) {
            _rulesContent = content.GetComponent<RectTransform>();
            _rulesContentHeight = _rulesContent.sizeDelta.y;

            _ruleEntries.Clear();
            _ruleEntryPositions.Clear();
            foreach (Transform entry in content.transform) {
                _ruleEntries.Add((RectTransform) entry);
                _ruleEntryPositions.Add(((RectTransform) entry).anchoredPosition);
            }
        }

        return menu;
    }

    /// <summary>
    /// Add a text that is shown as long as there are more entries further down.
    /// </summary>
    private static void AddScrollHint(ContentArea c, Scrollbar scrollbar) {
        c.AddTextPanel(
            "ScrollHint",
            new RelVector2(new Vector2(600f, 50f)),
            new TextPanelConfig {
                Text = "More below",
                Size = 36,
                Font = TextPanelConfig.TextFont.Perpetua,
                Anchor = TextAnchor.MiddleCenter
            },
            out var hint
        );

        hint.color = new Color(1f, 1f, 1f, 0.9f);

        // Right below the scrollbar
        var bar = scrollbar.GetComponent<RectTransform>();
        var transform = hint.rectTransform;
        transform.anchorMin = transform.anchorMax = new Vector2(1f, 0f);
        transform.pivot = new Vector2(0.5f, 1f);
        transform.anchoredPosition = new Vector2(bar.anchoredPosition.x + bar.rect.width * (0.5f - bar.pivot.x), -5f);

        scrollbar.onValueChanged.AddListener(Update);
        Update(scrollbar.value);
        return;

        // The scrollbar is hidden if everything fits
        void Update(float value) => hint.enabled = scrollbar.gameObject.activeSelf && scrollbar.size < 0.99f && value > 0.02f;
    }

    /// <summary>
    /// Run the given action after a delay (defined in <see cref="SettingApplyDelay"/>) and store the delayed execution coroutine in the referenced
    /// variable. If this method is called again with the same referenced coroutine before the action is executed,
    /// it will be cancelled and a new delayed execution is scheduled.
    /// Can be used to apply the changing of certain settings only if the user stops modifying the setting for a
    /// certain period of time.
    /// </summary>
    /// <param name="action">The action to execute delayed if this method is not called again within a certain period
    /// of time.</param>
    /// <param name="coroutine">The coroutine containing the previous delayed execution of the action. This variable
    /// will be used to store the new coroutine.</param>
    private void RunActionWhenNoChanges(Action action, ref Coroutine coroutine) {
        if (coroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(coroutine);
        }

        coroutine = MonoBehaviourUtil.Instance.StartCoroutine(RunActionWithDelay(action, SettingApplyDelay));
    }

    /// <summary>
    /// Handles updates to the server settings. Checks whether we are connected to a server and only sends updates
    /// if no changes were made to the local server settings in this class for a certain period of time to prevent
    /// sending unnecessary updates.
    /// </summary>
    private void HandleUpdateServerSettings() {
        if (!_netClient.IsConnected) {
            // If the client is not connected to any server, we simply update the server settings of the 
            // server manager so that when we host a server, it will have the same settings as in this menu
            _serverManager.InternalServerSettings.SetAllProperties(_localServerSettings);
            return;
        }
        
        _hasUnsentRules = true;

        RunActionWhenNoChanges(() => {
            if (!_hasUnsentRules) {
                return;
            }

            _hasUnsentRules = false;
            _netClient.UpdateManager.SetServerSettingsUpdate(_localServerSettings);
        }, ref _delayedApplyServerSettingsRoutine);
    }

    /// <summary>
    /// Callback method for the client connection changes, when either connected or disconnected from a server.
    /// This will modify the team selection depending on whether team selection should be allowed or not.
    /// </summary>
    /// <param name="connected"></param>
    private void OnClientConnectionChange(bool connected) {
        if (!connected) {
            ModifyTeamHorizontalOption(false);
            return;
        }

        if (_localServerSettings.TeamsEnabled) {
            ModifyTeamHorizontalOption(true);
        }
    }

    /// <summary>
    /// Modify the horizontal option for teams to either allow or disallow team selection.
    /// </summary>
    /// <param name="allowTeams">Whether to allow the player to select a team.</param>
    private void ModifyTeamHorizontalOption(bool allowTeams) {
        string description;
        MenuSetting.ApplySetting applySetting;

        if (allowTeams) {
            applySetting = (_, i) => {
                if (_netClient.IsConnected) {
                    RunActionWhenNoChanges(() => {
                        _netClient.UpdateManager.AddPlayerSettingUpdate(team: (Team) i);
                    }, ref _delayedApplyTeamRoutine);
                }
            };

            description = "Players on the same team cannot hurt each other";
        } else {
            applySetting = (m, _) => {
                m.optionList.SetOptionTo(0);
            };

            description = "You can pick a team once you are in a game with teams on";
        }
        
        _teamHorizontalOptionEnabled = allowTeams;

        // Returning to the main menu can destroy the menu. It is made again with the stored value
        if (!_teamHorizontalOption) {
            return;
        }

        _teamHorizontalOption.menuSetting.customApplySetting = applySetting;

        _teamHorizontalOption.gameObject.transform.Find("Description").GetComponent<Text>().text = description;
    }
    
    /// <summary>
    /// Run the given action with the given delay.
    /// </summary>
    /// <param name="action">The action to invoke after the delay.</param>
    /// <param name="delay">The delay in seconds.</param>
    /// <returns>The coroutine of the delayed invocation.</returns>
    private static IEnumerator RunActionWithDelay(Action action, float delay) {
        yield return new WaitForSecondsRealtime(delay);
        
        action.Invoke();
    }
}
