// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Settings;
using Hkmp.Imports;
using Hkmp.Networking.Client;
using Hkmp.Ui.Chat;
using Hkmp.Util;
using InControl;
using Modding;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Ui;

/// <summary>
/// A panel with a wheel of the installed skins, which opens when the player enters a multiplayer world. The game does not
/// stop in the meantime, so it only opens where nothing happens and closes as soon as something does.
/// </summary>
internal class SkinPicker {
    /// <summary>
    /// The number of slots for presets.
    /// </summary>
    public const int PresetCount = 4;

    /// <summary>
    /// The number of entries from which the wheel goes round.
    /// </summary>
    private const int MinRoundCount = 5;

    /// <summary>
    /// How fast the wheel moves, as the part of the distance per second.
    /// </summary>
    private const float MoveSpeed = 14f;

    /// <summary>
    /// The time in seconds for which it must be possible to open the panel before it opens by itself.
    /// </summary>
    private const float QuietTime = 0.8f;

    /// <summary>
    /// The time in seconds in which the player can move after which the panel no longer opens by itself, or after they asked
    /// for it.
    /// </summary>
    private const float MaxWaitTime = 15f;
    private const float MaxRequestTime = 3f;

    /// <summary>
    /// The time in seconds between two checks of whether the panel can open.
    /// </summary>
    private const float CheckInterval = 0.2f;

    /// <summary>
    /// The distance in which an enemy is near, which is a bit more than the player can see.
    /// </summary>
    private static readonly Vector2 EnemyDistance = new(24f, 14f);

    /// <summary>
    /// The time in seconds for which the player has to look at a skin before its files are loaded.
    /// </summary>
    private const float PreloadDelay = 0.4f;

    /// <summary>
    /// The longest time in seconds to wait until the player lets go of the buttons of the panel, so the knight does not jump
    /// or attack because of them.
    /// </summary>
    private const float MaxReleaseTime = 0.5f;

    private const string SkinsOffText = "The host turned skins off.";

    private readonly NetClient _netClient;
    private readonly SkinManager _skinManager;
    private readonly SkinClient _skinClient;
    private readonly ModSettings _modSettings;

    /// <summary>
    /// Function to get whether the server allows skins.
    /// </summary>
    private readonly Func<bool> _areSkinsAllowed;

    private readonly SkinPreviews _previews;

    /// <summary>
    /// The skin that was in the middle of the wheel in the last frame.
    /// </summary>
    private InstalledSkin _lastSelectedSkin;

    /// <summary>
    /// The time since when it is in the middle.
    /// </summary>
    private float _selectTime;
    private readonly MenuInput _input = new();
    private readonly ComponentGroup _group;
    private readonly SkinPickerView _view;

    /// <summary>
    /// The button that opens the panel from the pause menu, and whether it is visible.
    /// </summary>
    private readonly SkinButton _button;
    private bool _isButtonShown;

    /// <summary>
    /// The skin whose preview was requested for the button, or null for the default skin.
    /// </summary>
    private InstalledSkin _buttonSkin;

    /// <summary>
    /// The skins on the wheel. The first one is null, which is the default skin.
    /// </summary>
    private List<InstalledSkin> _skins = [null];

    /// <summary>
    /// The place on the wheel that the player chose. It is counted on when the wheel goes round.
    /// </summary>
    private int _position;

    /// <summary>
    /// The place on the wheel that is in the middle now.
    /// </summary>
    private float _shownPosition;

    /// <summary>
    /// The place on the wheel around which the previews are made first.
    /// </summary>
    private int _previewPosition;

    private Row _row;
    private int _slot;

    /// <summary>
    /// What the buttons do now.
    /// </summary>
    private List<(PlayerAction[] Actions, string Text, Action OnPress)> _hints = [];

    /// <summary>
    /// Whether the buttons are shown for a controller.
    /// </summary>
    private bool _isShownForController;

    private Opening _opening;
    private float _waitTime;
    private float _quietTime;
    private float _sinceCheck;

    /// <summary>
    /// When the player gets the control back at the latest after the panel was closed, or null.
    /// </summary>
    private float? _releaseTime;

    private string _openScene;
    private bool _isOpenAtBench;
    private int _lastHealth;

    /// <summary>
    /// Whether the panel is open.
    /// </summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// Whether the player can use skins in the current game. Alone, they always can.
    /// </summary>
    private bool CanUseSkins => !_netClient.IsConnected || _areSkinsAllowed.Invoke();

    /// <summary>
    /// The skin in the middle of the wheel, or null for the default skin.
    /// </summary>
    private InstalledSkin SelectedSkin => _skins[GetIndex(_position)];

    /// <summary>
    /// Whether the skin is for player 2 in local co-op.
    /// </summary>
    private bool _isForPlayerTwo;

    /// <summary>
    /// The name of the skin that is worn now, or null for the default skin.
    /// </summary>
    private string ChosenName => !_isForPlayerTwo ? _modSettings.Skin
        : string.IsNullOrEmpty(CoopHost.Current?.Skin) ? null : CoopHost.Current.Skin;

    private InstalledSkin ChosenSkin => _skinManager.Skins.FirstOrDefault(skin => skin.Name == ChosenName);

    private static int Health => PlayerData.instance.GetInt(nameof(PlayerData.health)) +
                                 PlayerData.instance.GetInt(nameof(PlayerData.healthBlue));

    public SkinPicker(
        ComponentGroup parentGroup,
        NetClient netClient,
        SkinManager skinManager,
        SkinClient skinClient,
        ModSettings modSettings,
        Func<bool> areSkinsAllowed
    ) {
        _netClient = netClient;
        _skinManager = skinManager;
        _skinClient = skinClient;
        _modSettings = modSettings;
        _areSkinsAllowed = areSkinsAllowed;

        _previews = new SkinPreviews(skinManager);
        _group = new ComponentGroup(parent: parentGroup);
        _view = new SkinPickerView(_group);

        _button = new SkinButton(new ComponentGroup(), OnButtonPressed);
        _button.SetActive(false);

        // The file with the settings can be changed by hand
        var presets = _modSettings.SkinPresets ?? [];
        Array.Resize(ref presets, PresetCount);
        _modSettings.SkinPresets = presets;

        _netClient.ConnectEvent += _ => {
            if (_modSettings.OpenSkinPicker) {
                StartOpening(Opening.Automatic);
            }
        };
        _skinManager.ReloadedEvent += Close;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Open the panel because the player asked for it.
    /// </summary>
    public void Open() {
        StartOpening(Opening.Requested);
    }

    /// <summary>
    /// Continue the game and open the panel.
    /// </summary>
    public void OpenFromPauseMenu() {
        if (UIManager.instance.uiState != UIState.PAUSED) {
            return;
        }

        UIManager.instance.TogglePauseGame();
        Open();
    }

    /// <summary>
    /// Open the panel, or stay in the pause menu and show why that is not possible.
    /// </summary>
    private void OnButtonPressed() {
        var problem = CanUseSkins ? GetLastingProblem() : SkinsOffText;
        if (problem == null) {
            OpenFromPauseMenu();
        } else {
            _button.SetProblem(problem);
        }
    }

    /// <summary>
    /// Show the skin of the player in the pause menu, but not over the menus that open from it.
    /// </summary>
    private void UpdateButton() {
        var uiManager = UIManager.instance;
        var isShown = uiManager && uiManager.uiState == UIState.PAUSED &&
                      uiManager.menuState == MainMenuState.PAUSE_MENU && HeroController.instance;
        var skin = isShown && CanUseSkins ? _skinClient.ChosenSkin : null;

        if (isShown != _isButtonShown) {
            _isButtonShown = isShown;
            _button.SetActive(isShown);

            if (isShown) {
                _previews.Start();
                _buttonSkin = null;
            } else {
                _previews.Stop();
            }
        }

        if (!isShown) {
            return;
        }

        if (skin != _buttonSkin) {
            _buttonSkin = skin;
            _previews.SetWanted(skin == null ? [] : [skin]);
        }

        var isFailed = false;
        var sheet = skin == null ? _previews.DefaultSheet : _previews.GetSheet(skin, out isFailed);
        _button.SetKnight(isFailed ? _previews.DefaultSheet : sheet, _previews.GetFrame(), _previews.AspectRatio);
    }

    /// <summary>
    /// Open the panel as soon as it is possible.
    /// </summary>
    private void StartOpening(Opening opening) {
        _opening = opening;
        _waitTime = 0f;
        _quietTime = 0f;
        _sinceCheck = 0f;
    }

    private void OnUpdate() {
        UpdateButton();

        if (_releaseTime != null && (Time.unscaledTime >= _releaseTime || !_input.IsButtonHeld())) {
            ReturnControl();
        }

        if (IsOpen) {
            if (CanStayOpen()) {
                UpdateOpen();
            } else {
                Close();
                ReturnControl();
            }
        } else if (_opening != Opening.None) {
            TryOpen();
        }
    }

    /// <summary>
    /// Open the panel if it is possible now.
    /// </summary>
    private void TryOpen() {
        _sinceCheck += Time.unscaledDeltaTime;
        if (_sinceCheck < CheckInterval) {
            return;
        }

        var time = _sinceCheck;
        _sinceCheck = 0f;

        // It only opens by itself in a game with friends
        if (_opening == Opening.Automatic && (!_netClient.IsConnected || _skinManager.Skins.Count < 2)) {
            GiveUp(null);
            return;
        }

        if (!HasControl()) {
            _quietTime = 0f;
            return;
        }

        // The rules of the server are only known in the world
        if (!CanUseSkins) {
            GiveUp(SkinsOffText);
            return;
        }

        if (_opening == Opening.Automatic) {
            // So they are there when the panel opens
            FindSkins();
            _previews.Start();
            WantPreviews(_position);
        }

        var problem = GetProblem();
        if (problem == null) {
            _quietTime += time;
            if (_opening == Opening.Requested || _quietTime >= QuietTime) {
                OpenNow();
            }

            return;
        }

        _quietTime = 0f;
        _waitTime += time;
        if (_waitTime > (_opening == Opening.Requested ? MaxRequestTime : MaxWaitTime)) {
            GiveUp(problem);
        }
    }

    /// <summary>
    /// Don't open the panel any more.
    /// </summary>
    /// <param name="reason">Why, which is shown if the player asked for it.</param>
    private void GiveUp(string reason) {
        if (_opening == Opening.Requested) {
            UiManager.InternalChatBox.AddMessage(reason);
        }

        _previews.Stop();

        _opening = Opening.None;
    }

    /// <summary>
    /// Whether the player is in the world and can move, sits on a bench or floats in water.
    /// </summary>
    private static bool HasControl() {
        var gameManager = GameManager.instance;
        var hero = HeroController.instance;

        return gameManager && hero && UIManager.instance &&
               gameManager.gameState == GameState.PLAYING &&
               UIManager.instance.uiState == UIState.PLAYING &&
               !SceneUtil.IsNonGameplayScene(SceneUtil.GetCurrentSceneName()) &&
               hero.transitionState == HeroTransitionState.WAITING_TO_TRANSITION &&
               (hero.acceptingInput || PlayerData.instance.GetBool(nameof(PlayerData.atBench)) || IsFloating(hero)) &&
               !IsInTrouble(hero);
    }

    /// <summary>
    /// Whether the player floats in deep water. The knight then doesn't accept input, because an FSM moves it instead, and
    /// the game never sets <see cref="HeroControllerStates.swimming"/>.
    /// </summary>
    private static bool IsFloating(HeroController hero) {
        var waterFsm = hero.gameObject.LocateMyFSM("Surface Water");
        return waterFsm && waterFsm.ActiveStateName is "Idle" or "Swim Left" or "Swim Right";
    }

    /// <summary>
    /// Whether the player is being hurt, dies or leaves the room.
    /// </summary>
    private static bool IsInTrouble(HeroController hero) {
        var state = hero.cState;
        return state.dead || state.hazardDeath || state.hazardRespawning || state.recoiling || state.transitioning;
    }

    /// <summary>
    /// Get the reason for which the panel can't open right now, although the player can move.
    /// </summary>
    /// <returns>The text for the player, or null if it can open.</returns>
    private static string GetProblem() {
        var hero = HeroController.instance;
        var isAtBench = PlayerData.instance.GetBool(nameof(PlayerData.atBench));

        if (UiManager.InternalChatBox.IsOpen || ChatBox.IsInventoryOpen() || ChatBox.IsGodHomeMenuOpen() ||
            !isAtBench && !hero.cState.onGround && !IsFloating(hero) || hero.cState.nailCharging) {
            return "You can't change your skin right now.";
        }

        return GetLastingProblem();
    }

    /// <summary>
    /// Get the reason for which the panel can't open where the player is.
    /// </summary>
    /// <returns>The text for the player, or null if it can open.</returns>
    private static string GetLastingProblem() {
        // In the room of a boss in Godhome the fight can begin at any moment, also with the boss still out of sight, and in a
        // pantheon another player can end the room. The game goes on behind the panel. The rooms with a bench have their own
        // exit and no fight.
        var bossRoom = BossSceneController.Instance;
        if (bossRoom && !bossRoom.customExitPoint) {
            return "You can't change your skin during a boss fight.";
        }

        var position = HeroController.instance.transform.position;
        var isEnemyNear = Object.FindObjectsOfType<HealthManager>().Any(enemy => {
            var distance = enemy.transform.position - position;
            return enemy.hp > 0 && !enemy.isDead &&
                   Mathf.Abs(distance.x) < EnemyDistance.x && Mathf.Abs(distance.y) < EnemyDistance.y;
        });
        return isEnemyNear ? "You can't change your skin while enemies are near." : null;
    }

    private void OpenNow() {
        _opening = Opening.None;
        IsOpen = true;

        _isForPlayerTwo = false;
        _view.SetPlayer(null);
        FindSkins();
        _shownPosition = _position;
        _row = Row.Wheel;
        _slot = 0;

        _openScene = SceneUtil.GetCurrentSceneName();
        _isOpenAtBench = PlayerData.instance.GetBool(nameof(PlayerData.atBench));
        _lastHealth = Health;

        TakeControl();
        _input.Start();
        _previews.Start();
        WantPreviews(_position);

        var missingName = ChosenName != null && ChosenSkin == null ? ChosenName : null;
        if (missingName != null) {
            _view.SetMessage($"'{missingName}' is no longer in your Skins folder.", true);
        } else if (_skins.All(skin => skin == null || skin.Files.IsBuiltIn)) {
            _view.SetMessage("Put more skins in your Skins folder to see them here.", false);
        } else {
            _view.SetMessage(null, false);
        }

        _view.SetOption(_modSettings.OpenSkinPicker);
        ShowPresets();
        ShowRow();
        UpdateWheel(0f);
        _view.SetActive(true);
    }

    /// <summary>
    /// Put the skins on the wheel, with the chosen one in the middle.
    /// </summary>
    private void FindSkins() {
        _skins = new InstalledSkin[] { null }.Concat(_skinManager.Skins).ToList();
        _position = Mathf.Max(0, _skins.IndexOf(ChosenSkin));
    }

    /// <summary>
    /// Make the previews of all skins, from the given place of the wheel to both sides.
    /// </summary>
    private void WantPreviews(int middle) {
        _previewPosition = middle;
        _previews.SetWanted(Enumerable.Range(0, _skins.Count)
            .Select(i => _skins[GetIndex(middle + (i % 2 == 0 ? -i / 2 : (i + 1) / 2))])
            .Where(skin => skin != null)
        );
    }

    /// <summary>
    /// Whether nothing happened that the player has to react to.
    /// </summary>
    private bool CanStayOpen() {
        if (!CanUseSkins || !HasControl() || !_group.IsActive() || SceneUtil.GetCurrentSceneName() != _openScene) {
            return false;
        }

        // Something in the game can take the player off the bench, or take the control from them
        if (_isOpenAtBench != PlayerData.instance.GetBool(nameof(PlayerData.atBench))) {
            return false;
        }

        var health = Health;
        var isHurt = health < _lastHealth;
        _lastHealth = health;
        return !isHurt;
    }

    /// <summary>
    /// Close the panel. The player gets the control back when they let go of the buttons.
    /// </summary>
    private void Close() {
        if (!IsOpen) {
            return;
        }

        IsOpen = false;
        _view.SetActive(false);
        _previews.Stop();
        _releaseTime = Time.unscaledTime + MaxReleaseTime;
        ModHooks.CursorHook -= ShowCursor;
    }

    /// <summary>
    /// Let the buttons control the panel instead of the knight.
    /// </summary>
    private void TakeControl() {
        _releaseTime = null;
        UiManager.InternalChatBox.IsBlocked = true;
        InputHandler.Instance.PreventPause();
        ChatBox.SetEnabledHeroActions(false);
        DebugMod.SetLockKeyBinds(true);

        ModHooks.CursorHook -= ShowCursor;
        ModHooks.CursorHook += ShowCursor;
    }

    /// <summary>
    /// Let the buttons control the knight again.
    /// </summary>
    private void ReturnControl() {
        _releaseTime = null;
        UiManager.InternalChatBox.IsBlocked = false;
        InputHandler.Instance.inputActions.pause.ClearInputState();
        InputHandler.Instance.AllowPause();
        ChatBox.SetEnabledHeroActions(true);
        DebugMod.SetLockKeyBinds(false);
    }

    private static void ShowCursor() {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    /// <summary>
    /// React to the player and move the wheel.
    /// </summary>
    private void UpdateOpen() {
        _input.Update();

        // The game allows it again a moment after the pause menu was closed
        if (InputHandler.Instance.pauseAllowed) {
            InputHandler.Instance.PreventPause();
        }

        if (_input.Cancel) {
            Close();
            return;
        }

        if (_input.Up && _row > Row.Wheel || _input.Down && _row < Row.Option) {
            _row += _input.Up ? -1 : 1;
            ShowRow();
        }

        var step = (_input.Right ? 1 : 0) - (_input.Left ? 1 : 0);
        if (step != 0) {
            Step(step);
        }

        if (_input.Submit) {
            OnSubmit();
        } else if (_input.Save && _row == Row.Presets) {
            SavePreset();
        } else if (_input.Switch && CoopHost.Current != null) {
            SwitchPlayer();
        }

        if (IsOpen) {
            UpdateMouse();
        }

        if (!IsOpen) {
            return;
        }

        if (_input.IsController != _isShownForController) {
            ShowRow();
        }

        UpdateWheel(Time.unscaledDeltaTime);
    }

    /// <summary>
    /// Go to the left or right in the current row.
    /// </summary>
    private void Step(int step) {
        switch (_row) {
            case Row.Wheel:
                Turn(step);
                break;
            case Row.Presets:
                _slot = Mathf.Clamp(_slot + step, 0, PresetCount - 1);
                ShowRow();
                break;
            case Row.Option:
                ChangeOption();
                break;
        }
    }

    /// <summary>
    /// Go to the skin of the other player at this computer.
    /// </summary>
    private void SwitchPlayer() {
        _isForPlayerTwo = !_isForPlayerTwo;
        _view.SetPlayer(_isForPlayerTwo ? SecondCopy.Username : null);
        _view.SetMessage(null, false);

        _position = Mathf.Max(0, _skins.IndexOf(ChosenSkin));
        _shownPosition = _position;
        _row = Row.Wheel;
        ShowRow();
    }

    private void Choose(InstalledSkin skin) {
        if (!_isForPlayerTwo) {
            _skinClient.Choose(skin);
        } else if (CoopHost.Current != null) {
            CoopHost.Current.Skin = skin?.Name ?? "";
        }
    }

    private void OnSubmit() {
        switch (_row) {
            case Row.Wheel:
                Choose(SelectedSkin);
                Close();
                break;
            case Row.Presets:
                UsePreset();
                break;
            case Row.Option:
                ChangeOption();
                break;
        }
    }

    /// <summary>
    /// React to the mouse.
    /// </summary>
    private void UpdateMouse() {
        var scroll = Input.mouseScrollDelta.y;
        if (scroll != 0f) {
            Turn(scroll > 0f ? -1 : 1);
        }

        if (Input.GetMouseButtonDown(0)) {
            OnClick(Input.mousePosition);
        }
    }

    /// <summary>
    /// React to a click.
    /// </summary>
    /// <param name="position">The position on the screen.</param>
    private void OnClick(Vector2 position) {
        switch (_view.GetElement(position, out var index)) {
            case SkinPickerView.Element.Skin:
                _row = Row.Wheel;
                ShowRow();
                if (index == 0) {
                    OnSubmit();
                } else {
                    // The wheel can still be moving
                    Turn(Mathf.RoundToInt(_shownPosition) + index - _position);
                }

                break;
            case SkinPickerView.Element.Preset:
                // The first click only chooses the slot, because the next one can change the skin
                var isChosen = _row == Row.Presets && _slot == index;
                _row = Row.Presets;
                _slot = index;
                ShowRow();
                if (isChosen) {
                    UsePreset();
                }

                break;
            case SkinPickerView.Element.Option:
                _row = Row.Option;
                ShowRow();
                ChangeOption();
                break;
            case SkinPickerView.Element.Hint:
                _hints[index].OnPress?.Invoke();
                break;
        }
    }

    /// <summary>
    /// Turn the wheel.
    /// </summary>
    private void Turn(int step) {
        _position += step;
        if (_skins.Count < MinRoundCount) {
            _position = Mathf.Clamp(_position, 0, _skins.Count - 1);
        }

        _view.SetMessage(null, false);
    }

    /// <summary>
    /// Get the index of the skin at a place of the wheel.
    /// </summary>
    private int GetIndex(int position) => (position % _skins.Count + _skins.Count) % _skins.Count;

    private void ChangeOption() {
        _modSettings.OpenSkinPicker = !_modSettings.OpenSkinPicker;
        _view.SetOption(_modSettings.OpenSkinPicker);
        _view.SetMessage(
            _modSettings.OpenSkinPicker ? null : "You can open it from the pause menu.", false
        );
    }

    /// <summary>
    /// Find the skin of a preset. It is still the same one if its folder was renamed or its files were changed.
    /// </summary>
    /// <param name="preset">The preset.</param>
    /// <param name="index">The index of the skin.</param>
    /// <returns>Whether it still exists.</returns>
    private bool TryFind(SkinPreset preset, out int index) {
        index = preset.Name == null ? 0 : _skins.FindIndex(skin => skin?.Hash != null && skin.Hash == preset.Hash);
        if (index == -1) {
            index = _skins.FindIndex(skin => skin?.Name == preset.Name);
        }

        return index != -1;
    }

    /// <summary>
    /// Use the preset in the chosen slot, or save one if it is empty.
    /// </summary>
    private void UsePreset() {
        var preset = _modSettings.SkinPresets[_slot];
        if (preset == null) {
            SavePreset();
        } else if (TryFind(preset, out var index)) {
            Choose(_skins[index]);
            Close();
        } else {
            _view.SetMessage($"'{preset.Name}' is no longer in your Skins folder.", true);
        }
    }

    /// <summary>
    /// Save the skin in the middle of the wheel in the chosen slot.
    /// </summary>
    private void SavePreset() {
        _modSettings.SkinPresets[_slot] = new SkinPreset { Name = SelectedSkin?.Name, Hash = SelectedSkin?.Hash };
        _view.SetMessage($"Saved '{GetName(SelectedSkin)}' as preset {_slot + 1}.", false);
        ShowPresets();
        ShowRow();
    }

    private static string GetName(InstalledSkin skin) => skin?.Name ?? "Default";

    private void ShowPresets() {
        for (var i = 0; i < PresetCount; i++) {
            var preset = _modSettings.SkinPresets[i];
            var isFound = preset != null && TryFind(preset, out _);
            _view.SetPreset(i, preset == null ? null : preset.Name ?? "Default", preset != null && !isFound);
        }
    }

    /// <summary>
    /// Show which row the player is in and what the buttons do there.
    /// </summary>
    private void ShowRow() {
        var actions = InputHandler.Instance.inputActions;
        var submit = new[] { actions.menuSubmit };
        PlayerAction[] directions = [actions.left, actions.right];

        _hints = [];
        switch (_row) {
            case Row.Wheel:
                _hints.Add((directions, "Choose", null));
                _hints.Add((submit, "Use", OnSubmit));
                _hints.Add(([actions.down], "Presets", () => {
                    _row = Row.Presets;
                    ShowRow();
                }));
                break;
            case Row.Presets:
                _hints.Add((directions, "Choose", null));
                if (_modSettings.SkinPresets[_slot] == null) {
                    _hints.Add((submit, "Save here", SavePreset));
                } else {
                    _hints.Add((submit, "Use", UsePreset));
                    _hints.Add(([actions.dreamNail], "Replace", SavePreset));
                }

                break;
            case Row.Option:
                _hints.Add((submit, "Change", ChangeOption));
                break;
        }

        if (CoopHost.Current != null) {
            _hints.Add(([actions.quickMap], _isForPlayerTwo ? "Your skin" : $"{SecondCopy.Username}'s skin", SwitchPlayer));
        }

        _hints.Add(([actions.menuCancel], "Close", Close));

        _isShownForController = _input.IsController;
        _view.SetHints(_hints.Select(hint => (hint.Actions, hint.Text)).ToList(), _isShownForController);
        _view.SetFocus(_row, _slot);
    }

    /// <summary>
    /// Move the wheel and show the skins on it.
    /// </summary>
    /// <param name="deltaTime">The time since the last call in seconds.</param>
    private void UpdateWheel(float deltaTime) {
        _shownPosition = Mathf.Lerp(_shownPosition, _position, 1f - Mathf.Exp(-MoveSpeed * deltaTime));

        var count = _skins.Count;
        var isRound = count >= MinRoundCount;
        var middle = Mathf.RoundToInt(_shownPosition);
        var frame = _previews.GetFrame();
        if (_position != _previewPosition) {
            WantPreviews(_position);
        }

        for (var side = -SkinPickerView.SideCount; side <= SkinPickerView.SideCount; side++) {
            var position = middle + side;
            var offset = position - _shownPosition;

            // At the place where the wheel goes round and at its ends, the skins fade out
            var opacity = Mathf.Clamp01(SkinPickerView.SideCount + 0.5f - Mathf.Abs(offset));
            if (isRound) {
                opacity *= Mathf.Clamp01((count / 2f - Mathf.Abs(offset)) * 2f);
            } else if (position < 0 || position >= count) {
                opacity = 0f;
            }

            var skin = _skins[GetIndex(position)];
            var isFailed = false;
            var sheet = skin == null ? _previews.DefaultSheet : _previews.GetSheet(skin, out isFailed);

            _view.SetKnight(
                side + SkinPickerView.SideCount,
                sheet ? sheet : isFailed ? null : _previews.DefaultSheet,
                frame,
                _previews.AspectRatio,
                !sheet,
                offset,
                opacity
            );
        }

        var selectedSkin = SelectedSkin;
        var isSelectedFailed = false;
        if (selectedSkin != _lastSelectedSkin) {
            _lastSelectedSkin = selectedSkin;
            _selectTime = Time.unscaledTime;
        }

        if (selectedSkin != null) {
            var sheet = _previews.GetSheet(selectedSkin, out isSelectedFailed);

            // Loading files takes a moment, so do that while the player still looks at the skin
            if (sheet && !selectedSkin.Files.IsBuiltIn && Time.unscaledTime - _selectTime > PreloadDelay) {
                _skinManager.Preload(selectedSkin.Files);
            }
        }

        var details = $"{GetIndex(_position) + 1} of {count}";
        if (isSelectedFailed) {
            details += "  -  its Knight.png can't be read";
        } else if (selectedSkin == ChosenSkin) {
            details += _isForPlayerTwo ? "  -  they wear this one" : "  -  you wear this one";
        }

        _view.SetSkin(GetName(selectedSkin), details);
    }

    /// <summary>
    /// The parts of the panel between which the player can go up and down.
    /// </summary>
    public enum Row {
        Wheel,
        Presets,
        Option
    }

    /// <summary>
    /// Why the panel opens as soon as it is possible.
    /// </summary>
    private enum Opening {
        None,
        Automatic,
        Requested
    }
}
