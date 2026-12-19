// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.Settings;
using Hkmp.Ui;
using Modding.Menu;
using Modding.Menu.Config;
using GlobalEnums;
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Menu;

/// <summary>
/// The page of the mod menu for choosing and adding skins.
/// </summary>
internal class SkinMenu {
    /// <summary>
    /// The time in milliseconds after which a skin is used that is chosen with the option.
    /// </summary>
    private const int ApplyDelay = 1000;

    /// <summary>
    /// The skin manager instance.
    /// </summary>
    private readonly SkinManager _skinManager;

    /// <summary>
    /// The skin client instance.
    /// </summary>
    private readonly SkinClient _skinClient;

    /// <summary>
    /// The panel for choosing a skin during the game.
    /// </summary>
    private readonly SkinPicker _skinPicker;

    /// <summary>
    /// The mod settings, which store whether that panel opens by itself.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// The page. Returning to the main menu can destroy it.
    /// </summary>
    private MenuScreen _menu;

    /// <summary>
    /// The option for choosing a skin. Its first value is the default skin.
    /// </summary>
    private MenuOptionHorizontal _skinOption;

    /// <summary>
    /// The option for opening the skin picker by itself.
    /// </summary>
    private MenuOptionHorizontal _openOption;

    /// <summary>
    /// The button for reading the Skins folder again, which shows what is in it.
    /// </summary>
    private MenuButton _reloadButton;

    public SkinMenu(
        SkinManager skinManager,
        SkinClient skinClient,
        SkinPicker skinPicker,
        ModSettings modSettings
    ) {
        _skinManager = skinManager;
        _skinClient = skinClient;
        _skinPicker = skinPicker;
        _modSettings = modSettings;

        _skinManager.HashedEvent += Update;
    }

    /// <summary>
    /// Create the page.
    /// </summary>
    /// <param name="returnMenu">The page to return to.</param>
    public void Create(MenuScreen returnMenu) {
        var builder = MenuUtils.CreateMenuBuilderWithBackButton("Skins", returnMenu, out _);

        builder.AddContent(
            RegularGridLayout.CreateVerticalLayout(150f),
            c => {
                c.AddHorizontalOption(
                    "SkinOption",
                    new HorizontalOptionConfig {
                        Options = GetOptions(),
                        Label = "Skin",
                        // Wait a moment, so the skins on the way to the one that the player wants are not sent
                        ApplySetting = (_, i) => _skinClient.Choose(
                            i == 0 ? null : _skinManager.Skins.ElementAtOrDefault(i - 1),
                            ApplyDelay
                        ),
                        RefreshSetting = (s, _) => s.optionList.SetOptionTo(GetIndex()),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(returnMenu),
                        Description = new DescriptionInfo {
                            Text = "Works alone too, and friends see it without having it"
                        }
                    },
                    out _skinOption
                );

                AddButton(
                    "OpenSkinPicker",
                    "Open Skin Picker",
                    "Shows your skins on the knight, while you are in a world",
                    OpenSkinPicker
                );
                c.AddHorizontalOption(
                    "OpenSkinPickerOption",
                    new HorizontalOptionConfig {
                        Options = ["Off", "On"],
                        Label = "Open When I Join",
                        ApplySetting = (_, i) => _modSettings.OpenSkinPicker = i == 1,
                        RefreshSetting = (s, _) => s.optionList.SetOptionTo(_modSettings.OpenSkinPicker ? 1 : 0),
                        CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(returnMenu),
                        Description = new DescriptionInfo {
                            Text = "Shows the skin picker when you enter a world with friends"
                        }
                    },
                    out _openOption
                );
                AddButton(
                    "OpenSkinsFolder",
                    "Open Skins Folder",
                    "Put a skin in there, as a zip file or a folder with its Knight.png",
                    SkinLoader.OpenFolder
                );
                _reloadButton = AddButton("ReloadSkins", "Reload Skins", "", () => {
                    _skinManager.Reload();
                    Update();
                });

                return;

                MenuButton AddButton(string name, string label, string description, Action onPress) {
                    c.AddMenuButton(
                        name,
                        new MenuButtonConfig {
                            Label = label,
                            SubmitAction = _ => onPress.Invoke(),
                            Proceed = false,
                            CancelAction = _ => UIManager.instance.UIGoToDynamicMenu(returnMenu),
                            Description = new DescriptionInfo {
                                Text = description
                            }
                        },
                        out var button
                    );
                    return button;
                }
            }
        );

        _menu = builder.Build();
        Update();
    }

    /// <summary>
    /// Open the page.
    /// </summary>
    public void Open() {
        Update();
        UIManager.instance.UIGoToDynamicMenu(_menu);
    }

    /// <summary>
    /// Continue the game and open the skin picker.
    /// </summary>
    private void OpenSkinPicker() {
        if (UIManager.instance.uiState != UIState.PAUSED) {
            return;
        }

        UIManager.instance.TogglePauseGame();
        _skinPicker.Open();
    }

    /// <summary>
    /// Show the skins that are in the folder now.
    /// </summary>
    private void Update() {
        if (!_menu) {
            return;
        }

        _skinOption.optionList = GetOptions();
        _skinOption.SetOptionTo(GetIndex());
        _openOption.SetOptionTo(_modSettings.OpenSkinPicker ? 1 : 0);

        ModMenu.SetDescription(_reloadButton, GetSummary());
    }

    /// <summary>
    /// Get the values of the option.
    /// </summary>
    private string[] GetOptions() => new[] { "Default" }.Concat(_skinManager.Skins.Select(skin => skin.Name)).ToArray();

    /// <summary>
    /// Get the value of the option for the chosen skin.
    /// </summary>
    private int GetIndex() => Mathf.Max(0, _skinManager.Skins.IndexOf(_skinClient.ChosenSkin) + 1);

    /// <summary>
    /// Get a text about what is in the Skins folder.
    /// </summary>
    private string GetSummary() {
        var count = _skinManager.Skins.Count(skin => !skin.Files.IsBuiltIn);
        var text = count switch {
            0 => "No skins in your folder yet",
            1 => "1 skin in your folder",
            _ => $"{count} skins in your folder"
        };

        // There is not much room, so the rest is in the log
        List<string> problems = _skinManager.Problems;
        return problems.Count switch {
            0 => text,
            1 => $"{text}. {problems[0]}.",
            _ => $"{text}. {problems[0]}. {problems.Count - 1} more in ModLog.txt."
        };
    }
}
