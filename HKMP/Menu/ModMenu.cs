using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Hkmp.Game;
using Hkmp.Game.Client;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Util;
using Modding;
using Modding.Menu;
using Modding.Menu.Config;
using UnityEngine;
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
    /// The menu for the amounts of damage that players deal to each other.
    /// </summary>
    private MenuScreen _damageSettingsMenu;

    /// <summary>
    /// The option for what is shared and saved.
    /// </summary>
    private MenuOptionHorizontal _saveModeOption;

    /// <summary>
    /// The IDs of the installed skins, in the order of the skin option. The first is the default skin.
    /// </summary>
    private List<byte> _skinIds = [0];

    /// <summary>
    /// The index of the current skin in the skin option.
    /// </summary>
    private int _skinIndex;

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
    /// Coroutine that delays applying the skin setting until no more changes are made within a certain time period.
    /// </summary>
    private Coroutine _delayedApplySkinRoutine;

    /// <summary>
    /// The horizontal option for changing teams.
    /// </summary>
    private MenuOptionHorizontal _teamHorizontalOption;
    
    /// <summary>
    /// The horizontal option for changing skins.
    /// </summary>
    private MenuOptionHorizontal _skinHorizontalOption;

    /// <summary>
    /// Whether the horizontal option for changing teams is enabled (as in, whether the user can modify their team).
    /// </summary>
    private bool _teamHorizontalOptionEnabled;
    
    /// <summary>
    /// Whether the horizontal option for changing skins is enabled (as in, whether the user can modify their skin).
    /// </summary>
    private bool _skinHorizontalOptionEnabled;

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

        _serverSettingsChangedCallbacks = [];
    }

    /// <summary>
    /// Initialize the mod menu by registering hooks.
    /// </summary>
    public void Initialize() {
        _netClient.ConnectEvent += _ => {
            OnClientConnectionChange(true);
        };
        _netClient.DisconnectEvent += () => {
            OnClientConnectionChange(false);
        };
        _clientManager.TeamChangedEvent += team => {
            _teamHorizontalOption?.SetOptionTo((int) team);
        };
        _clientManager.SkinChangedEvent += skinId => {
            _skinIndex = Mathf.Max(0, _skinIds.IndexOf(skinId));
            _skinHorizontalOption?.SetOptionTo(_skinIndex);
        };
        _clientManager.ServerSettingsChangedEvent += newSettings => {
            if (newSettings.TeamsEnabled != _teamHorizontalOptionEnabled) {
                ModifyTeamHorizontalOption(newSettings.TeamsEnabled);
            }

            if (newSettings.AllowSkins != _skinHorizontalOptionEnabled) {
                ModifySkinHorizontalOption(newSettings.AllowSkins);
            }

            foreach (var action in _serverSettingsChangedCallbacks) {
                action.Invoke(newSettings);
            }
        };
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
                        Text = "Your team, skin, chat key and ping display"
                    }
                });

                c.AddMenuButton("Game Rules", new MenuButtonConfig {
                    Label = "Game Rules",
                    SubmitAction = _ => {
                        // The saves option can also be changed in the multiplayer menu
                        _saveModeOption.menuSetting.RefreshValueFromGameSettings();
                        UIManager.instance.UIGoToDynamicMenu(_serverSettingsMenu);
                    },
                    Proceed = true,
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(modListMenu),
                    Description = new DescriptionInfo {
                        Text = "PvP, map icons, shared progress and damage. The host decides these."
                    }
                });
            }
        );

        _hkmpMenu = builder.Build();

        _clientSettingsMenu = CreateClientSettingsMenu();
        _serverSettingsMenu = CreateServerSettingsMenu();

        return _hkmpMenu;
    }

    /// <summary>
    /// Create the client settings menu.
    /// </summary>
    /// <returns>A <see cref="MenuScreen"/> for the client settings menu.</returns>
    private MenuScreen CreateClientSettingsMenu() {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("Your Settings", _hkmpMenu, out _);

        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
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
                ModifyTeamHorizontalOption(false);

                // Only show the skins that are installed, by the name of their folder
                _skinIds = [0];
                _skinIds.AddRange(SkinLoader.SkinNames.Keys.Where(id => id != 0));
                var skinOptions = _skinIds
                    .Select(id => id == 0 ? "Default" : $"{SkinLoader.SkinNames[id]} ({id})")
                    .ToArray();

                c.AddHorizontalOption(
                    "SkinOption",
                    new HorizontalOptionConfig {
                        Options = skinOptions,
                        Label = "Skin",
                        ApplySetting = (_, _) => { },
                        RefreshSetting = (s, _) => s.optionList.SetOptionTo(_skinIndex),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                        Description = new DescriptionInfo {
                            Text = ""
                        }
                    },
                    out _skinHorizontalOption
                );
                ModifySkinHorizontalOption(false);
                
                MenuUtils.AddModMenuContent(
                    [
                        new IMenuMod.MenuEntry {
                            Name = "Ping Display",
                            Description = "Show your connection delay while playing with others",
                            Values = ["Off", "On"],
                            Saver = index => _modSettings.DisplayPing = index == 1,
                            Loader = () => _modSettings.DisplayPing ? 1 : 0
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
        // This will initially be a copy of the server manager settings, which come from the mod settings
        _localServerSettings = _serverManager.InternalServerSettings.GetCopy();

        var serverSettingsProps = typeof(ServerSettings).GetProperties();
        var damageProps = serverSettingsProps.Where(IsDamageAmount).ToArray();
        var ruleProps = serverSettingsProps.Where(prop => !IsDamageAmount(prop)).ToArray();

        var rulesMenu = CreateRulesMenu("Game Rules", _hkmpMenu, ruleProps, 5, AddPresets);
        _damageSettingsMenu = CreateRulesMenu("PvP Damage", rulesMenu, damageProps, 0, null);

        return rulesMenu;
    }

    /// <summary>
    /// Whether the given property of the server settings is an amount of damage.
    /// </summary>
    private static bool IsDamageAmount(PropertyInfo prop) => prop.PropertyType == typeof(byte);

    /// <summary>
    /// Add the buttons that set several rules at once, and the option for shared progress.
    /// </summary>
    /// <param name="c">The content area to add to.</param>
    private void AddPresets(ContentArea c) {
        AddButton("CoopPreset", "Use Co-op Rules", "PvP off and everyone on the map. Does not change the saves option.", () => {
            ChangeRules(rules => {
                rules.IsPvpEnabled = false;
                rules.AlwaysShowMapIcons = true;
                rules.DisplayNames = true;
            });
        });

        AddButton("PvpPreset", "Use PvP Rules", "PvP on, only compass wearers on the map. Does not change the saves option.", () => {
            ChangeRules(rules => {
                rules.IsPvpEnabled = true;
                rules.AlwaysShowMapIcons = false;
                rules.OnlyBroadcastMapIconWithWaywardCompass = true;
                rules.DisplayNames = true;
            });
        });

        AddButton("ResetRules", "Reset All Rules", "Put every rule, damage amount and the saves option back to normal", () => {
            _modSettings.SaveMode = SaveMode.SharedWorld;
            _saveModeOption.SetOptionTo((int) SaveMode.SharedWorld);
            ChangeRules(rules => rules.SetAllProperties(new ServerSettings()));
        });

        c.AddHorizontalOption(
            "SaveModeOption",
            new HorizontalOptionConfig {
                Options = ["Own Files", "Own Files, Same Enemies", "Host's World"],
                Label = "Saves",
                ApplySetting = (_, i) => _modSettings.SaveMode = (SaveMode) i,
                RefreshSetting = (s, _) => s.optionList.SetOptionTo((int) _modSettings.SaveMode),
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                Description = new DescriptionInfo {
                    Text = "Which save file players use. Starts the next time you host."
                }
            },
            out _saveModeOption
        );
        _saveModeOption.menuSetting.RefreshValueFromGameSettings();

        c.AddMenuButton("DamageMenu", new MenuButtonConfig {
            Label = "PvP Damage",
            SubmitAction = _ => UIManager.instance.UIGoToDynamicMenu(_damageSettingsMenu),
            Proceed = true,
            CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
            Description = new DescriptionInfo {
                Text = "How much each attack hurts other players"
            }
        });

        return;

        void AddButton(string name, string label, string description, Action onPress) => c.AddMenuButton(
            name,
            new MenuButtonConfig {
                Label = label,
                SubmitAction = _ => onPress.Invoke(),
                Proceed = false,
                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(_hkmpMenu),
                Description = new DescriptionInfo {
                    Text = description
                }
            }
        );
    }

    /// <summary>
    /// Change several server settings at once and show them in the menu.
    /// </summary>
    /// <param name="change">Action that changes the given settings.</param>
    private void ChangeRules(Action<ServerSettings> change) {
        var newSettings = _localServerSettings.GetCopy();
        change.Invoke(newSettings);

        // These update the menu options and our local settings
        foreach (var action in _serverSettingsChangedCallbacks) {
            action.Invoke(newSettings);
        }

        HandleUpdateServerSettings();
    }

    /// <summary>
    /// Create a scrolling menu with an option for each of the given server settings.
    /// </summary>
    /// <param name="title">The title of the menu.</param>
    /// <param name="parentMenu">The menu to go back to.</param>
    /// <param name="serverSettingsProps">The properties of the server settings to show.</param>
    /// <param name="extraCount">The number of entries that are added before the settings.</param>
    /// <param name="addExtra">Action that adds these entries, or null.</param>
    /// <returns>The built menu screen.</returns>
    private MenuScreen CreateRulesMenu(
        string title,
        MenuScreen parentMenu,
        PropertyInfo[] serverSettingsProps,
        int extraCount,
        Action<ContentArea> addExtra
    ) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton(
            title,
            parentMenu,
            out var serverSettingsBackButton
        );

        builder.AddContent(new NullContentLayout(), nullContentArea => {
            nullContentArea.AddScrollPaneContent(
                new ScrollbarConfig {
                    Navigation = new Navigation {
                        mode = Navigation.Mode.Explicit,
                        selectOnUp = serverSettingsBackButton,
                        selectOnDown = serverSettingsBackButton
                    },
                    Position = new AnchoredPosition {
                        ChildAnchor = new Vector2(0.0f, 1f),
                        ParentAnchor = new Vector2(1f, 1f),
                        Offset = new Vector2(-310f, 0.0f)
                    },
                    CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu)
                },
                new RelLength((serverSettingsProps.Length + extraCount) * 150f),
                RegularGridLayout.CreateVerticalLayout(150f),
                scrollGridContentArea => {
                    addExtra?.Invoke(scrollGridContentArea);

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

                        if (type == typeof(bool)) {
                            options = ["Off", "On"];

                            saver = i => {
                                ReflectionHelper.SetProperty(_localServerSettings, name, i == 1);
                                HandleUpdateServerSettings();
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
                                ApplySetting = (_, i) => saver.Invoke(i),
                                RefreshSetting = (s, _) => s.optionList.SetOptionTo(loader.Invoke()),
                                CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(parentMenu),
                                Description = descriptionInfo
                            },
                            out var horizontalOption
                        );
                        horizontalOption.menuSetting.RefreshValueFromGameSettings();

                        _serverSettingsChangedCallbacks.Add(newSettings => {
                            serverSettingsChangedAction.Invoke(newSettings, horizontalOption);
                        });
                    }
                }
            );
        });

        return builder.Build();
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
        
        RunActionWhenNoChanges(() => {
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
            ModifySkinHorizontalOption(false);
            return;
        }

        if (_localServerSettings.TeamsEnabled) {
            ModifyTeamHorizontalOption(true);
        }

        if (_localServerSettings.AllowSkins) {
            ModifySkinHorizontalOption(true);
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
        
        _teamHorizontalOption.menuSetting.customApplySetting = applySetting;

        _teamHorizontalOption.gameObject.transform.Find("Description").GetComponent<Text>().text = description;

        _teamHorizontalOptionEnabled = allowTeams;
    }
    
    /// <summary>
    /// Modify the horizontal option for skins to either allow or disallow skin selection.
    /// </summary>
    /// <param name="allowSkins">Whether to allow the player to select a skin.</param>
    private void ModifySkinHorizontalOption(bool allowSkins) {
        string description;
        MenuSetting.ApplySetting applySetting;

        if (allowSkins) {
            applySetting = (_, i) => {
                if (_netClient.IsConnected) {
                    RunActionWhenNoChanges(() => {
                        _netClient.UpdateManager.AddPlayerSettingUpdate(skinId: _skinIds[i]);
                    }, ref _delayedApplySkinRoutine);
                }
            };

            description = "Other players need the same skin installed to see it";
        } else {
            applySetting = (m, _) => {
                m.optionList.SetOptionTo(0);
            };

            description = "You can pick a skin once you are in a game with skins on";
        }
        
        _skinHorizontalOption.menuSetting.customApplySetting = applySetting;

        _skinHorizontalOption.gameObject.transform.Find("Description").GetComponent<Text>().text = description;

        _skinHorizontalOptionEnabled = allowSkins;
    }

    /// <summary>
    /// Run the given action with the given delay.
    /// </summary>
    /// <param name="action">The action to invoke after the delay.</param>
    /// <param name="delay">The delay in seconds.</param>
    /// <returns>The coroutine of the delayed invocation.</returns>
    private static IEnumerator RunActionWithDelay(Action action, float delay) {
        yield return new WaitForSeconds(delay);
        
        action.Invoke();
    }
}
