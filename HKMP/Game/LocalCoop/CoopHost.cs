// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using GlobalEnums;
using Hkmp.Game.Client;
using Hkmp.Game.Settings;
using Hkmp.Ui;
using Hkmp.Util;
using InControl;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Local co-op in the copy of the game that is shown: starts the hidden copy with the hero of player 2, passes the second
/// controller on to it, and keeps both players together.
/// </summary>
internal class CoopHost {
    /// <summary>
    /// The character of player 2, and the one if player 1 has that one already.
    /// </summary>
    private const string PlayerTwoSkin = "Frostbite";
    private const string OtherPlayerTwoSkin = "Ember";

    /// <summary>
    /// How often the hidden copy is started again when it stops by itself.
    /// </summary>
    private const int MaxRestarts = 2;

    /// <summary>
    /// How long, in seconds, player 1 has to follow player 2 through a door.
    /// </summary>
    private const float FollowTime = 1.5f;

    /// <summary>
    /// The shortest time between two times that player 2 is brought to player 1.
    /// </summary>
    private const float CallInterval = 2.5f;

    /// <summary>
    /// How long the hidden copy can say nothing before it is started again. It says nothing while it loads a room.
    /// </summary>
    private const float SilenceTime = 60f;

    /// <summary>
    /// The time between two looks at what the buttons of player 2 do, in seconds.
    /// </summary>
    private const float ButtonsInterval = 1f;

    /// <summary>
    /// The buttons of player 2 that pause the game, and that bring them to player 1.
    /// </summary>
    private static readonly InputControlType[] PauseButtons = [
        InputControlType.Start, InputControlType.Options, InputControlType.Menu, InputControlType.Plus
    ];
    private static readonly InputControlType[] CallButtons = [
        InputControlType.Back, InputControlType.Select, InputControlType.View, InputControlType.Minus,
        InputControlType.Share, InputControlType.TouchPadButton
    ];

    /// <summary>
    /// The local co-op game that is running, or null.
    /// </summary>
    public static CoopHost Current { get; private set; }

    /// <summary>
    /// Whether local co-op works on this computer.
    /// </summary>
    public static bool IsSupported {
        get {
            Computer.Init();
            return Computer.Kind != CoopSystem.Unknown;
        }
    }

    private readonly ModSettings _modSettings;
    private readonly ClientManager _clientManager;
    private readonly PlayerTwoFolder _folder;
    private readonly HostMessage _message = new();

    /// <summary>
    /// The camera that keeps both players in one picture, or null in split screen.
    /// </summary>
    private readonly SharedCamera _camera;

    /// <summary>
    /// The two halves in split screen, or null.
    /// </summary>
    private SplitScreen _split;

    /// <summary>
    /// Whether each player has their own half of the screen. Both can then be in different rooms.
    /// </summary>
    public bool IsSplit { get; }

    private CoopLink<HostMessage, GuestMessage> _link;
    private Task<HiddenProcess> _start;
    private HiddenProcess _process;
    private InputDevice _pad;

    /// <summary>
    /// The name under which the game saves what the buttons of that controller do, or null if it is not known yet.
    /// </summary>
    private string _buttonsKey;
    private GamepadType _padType;
    private float _nextButtonsTime;

    /// <summary>
    /// Whether the menu is open in which the buttons of a controller are changed.
    /// </summary>
    private bool _isInButtonMenu;

    /// <summary>
    /// The controller that player 1 used last, or null if they only used the keyboard.
    /// </summary>
    private InputDevice _playerOnePad;

    /// <summary>
    /// The controller that player 1 keeps, because it was used last when local co-op was started, or null if they had none.
    /// Whether they started with it: if not, they can have the keyboard.
    /// </summary>
    private InputDevice _firstPad;
    private readonly bool _isStartedWithPad;

    /// <summary>
    /// The controllers that are the same as the one of player 2, so player 1 must not get what they do.
    /// </summary>
    private readonly List<InputDevice> _twins = [];
    private int _numRestarts;
    private float _lastMessageTime;
    private float _nextCallTime;
    private int _doorNumber;
    private float _doorTime;

    /// <summary>
    /// The number of the last door of player 2 that player 1 followed through.
    /// </summary>
    private int _passedDoor;

    private bool _hasEntered;
    private bool _wasPadMissing;
    private bool _hasAnswered;

    /// <summary>
    /// The last thing that the hidden copy said.
    /// </summary>
    public GuestMessage Guest { get; private set; } = new();

    /// <summary>
    /// Whether player 2 is in the same room as player 1, and can be seen there.
    /// </summary>
    public bool IsTogether => Guest.Stage == GuestStage.Playing && Guest.IsInScene && _message.IsInScene &&
                              Guest.Scene == _message.Scene;

    /// <summary>
    /// Whether the two players at this computer are alone. If friends play with them online, the game can't be paused.
    /// </summary>
    public bool IsAlone => !_clientManager.HasPlayersExcept(SecondCopy.Username);

    /// <summary>
    /// The last value of <see cref="IsAlone"/>.
    /// </summary>
    private bool _wasAlone = true;

    private CoopHost(
        ModSettings modSettings,
        ClientManager clientManager,
        InputDevice pad,
        InputDevice firstPad,
        bool isStartedWithPad
    ) {
        _modSettings = modSettings;
        _clientManager = clientManager;
        _pad = pad;
        _firstPad = firstPad;
        _isStartedWithPad = isStartedWithPad;
        _folder = new PlayerTwoFolder(GetProgramPath(), Application.companyName);
        IsSplit = modSettings.SplitScreen;
        _camera = IsSplit ? null : new SharedCamera(this);
    }

    /// <summary>
    /// Get the path of the running program of the game.
    /// </summary>
    private static string GetProgramPath() {
        if (Computer.IsWindowsGame) {
            return Process.GetCurrentProcess().MainModule!.FileName;
        }

        try {
            var fileName = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(fileName) && File.Exists(fileName)) {
                return fileName;
            }
        } catch (Exception e) {
            Logger.Warn($"Could not read the program path: {e.Message}");
        }

        var dataPath = Path.GetFullPath(Application.dataPath).TrimEnd('/', '\\');
        if (Computer.Kind == CoopSystem.Linux) {
            var gameDir = Path.GetDirectoryName(dataPath);
            var dataName = Path.GetFileName(dataPath);
            if (!string.IsNullOrEmpty(gameDir) && dataName.EndsWith("_Data", StringComparison.Ordinal)) {
                var candidate = Path.Combine(gameDir, dataName.Substring(0, dataName.Length - "_Data".Length) + ".x86_64");
                if (File.Exists(candidate)) {
                    return candidate;
                }
            }
        } else if (Computer.Kind == CoopSystem.Mac) {
            // On Mac, Application.dataPath is inside the .app bundle's Contents folder
            var current = dataPath;
            while (!string.IsNullOrEmpty(current)) {
                var macOs = Path.Combine(current, "MacOS");
                if (Path.GetFileName(current).Equals("Contents", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(macOs)) {
                    var files = Directory.GetFiles(macOs);
                    if (files.Length == 1) {
                        return files[0];
                    }

                    break;
                }

                var parent = Path.GetDirectoryName(current);
                if (parent == current) {
                    break;
                }

                current = parent;
            }
        }

        throw new InvalidOperationException("could not find the program of the game");
    }

    /// <summary>
    /// Start local co-op. The hidden copy starts right away, because that takes a while, and joins as soon as player 1 has
    /// chosen a save.
    /// </summary>
    /// <returns>Why it can't start, or null if it did.</returns>
    public static string Start(ModSettings modSettings, ClientManager clientManager) {
        Current?.Stop();

        if (!IsSupported) {
            return "Local co-op does not work on this computer.";
        }

        var pad = FindPad(out var firstPad, out var numPads);
        if (pad == null) {
            return "No controller found for player 2. Connect it and try again.";
        }

        // The game does not count the mouse as input, so after a click it still names what was used before
        var isClicked = Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0);
        var isStartedWithPad = !isClicked && InputHandler.Instance &&
                               InputHandler.Instance.lastActiveController == BindingSourceType.DeviceBindingSource;
        if (numPads == 1 && isStartedWithPad) {
            // Player 1 would have nothing to choose a save with
            return "Only one controller found. Connect a second one and try again.\n" +
                   "To play with keyboard and controller, choose this with the keyboard or mouse.";
        }

        var problem = Computer.GetProblem(modSettings.SplitScreen, Application.dataPath, Application.persistentDataPath);
        if (problem != null) {
            return problem;
        }

        SecondCopy.Username = string.IsNullOrEmpty(modSettings.PlayerTwoName)
            ? SecondCopy.DefaultUsername
            : modSettings.PlayerTwoName;
        if (!AuthUtil.IsValidAuthKey(modSettings.PlayerTwoKey)) {
            modSettings.PlayerTwoKey = AuthUtil.GenerateAuthKey();
        }

        try {
            Current = new CoopHost(modSettings, clientManager, pad, firstPad, isStartedWithPad);
            Current.Open();
        } catch (Exception e) {
            Logger.Error($"Could not start local co-op:\n{e}");
            Current?.Stop();
            return "Local co-op could not start. Restart the game and try again.";
        }

        return null;
    }

    private void Open() {
        SetPad(_pad);

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        ModHooks.ApplicationQuitHook += Stop;
        On.GameManager.BeginSceneTransition += OnBeginSceneTransition;
        On.InputHandler.SetActiveGamepadType += OnSetActiveGamepadType;
        _camera?.Register();

        StartProcess();
    }

    /// <summary>
    /// End local co-op, together with the hidden copy.
    /// </summary>
    public void Stop() {
        if (Current != this) {
            return;
        }

        Current = null;
        Logger.Info("Ending local co-op");

        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        ModHooks.ApplicationQuitHook -= Stop;
        On.GameManager.BeginSceneTransition -= OnBeginSceneTransition;
        On.InputHandler.SetActiveGamepadType -= OnSetActiveGamepadType;
        _camera?.Deregister();
        _split?.Deregister();
        _split = null;

        SetPad(null);
        _link?.Dispose();
        _link = null;

        // It can still be starting in the background
        var process = _process;
        var start = _start;
        var folder = _folder;
        _process = null;
        _start = null;
        process?.Dispose();
        Task.Run(() => {
            try {
                if (start != null) {
                    start.Result.Dispose();
                }

                folder.Remove();
            } catch (Exception e) {
                Logger.Warn($"Could not clean up after local co-op: {e.GetBaseException().Message}");
            }
        });
    }

    /// <summary>
    /// Tell player 2 that the world can be joined.
    /// </summary>
    public void OnHosting(int port) => _message.GamePort = port;

    private void StartProcess() {
        var bytes = Guid.NewGuid().ToByteArray();
        var token = BitConverter.ToUInt64(bytes, 0) ^ BitConverter.ToUInt64(bytes, 8);

        _link?.Dispose();
        _link = new CoopLink<HostMessage, GuestMessage>(token);
        _lastMessageTime = Time.unscaledTime;
        Guest = new GuestMessage();
        _doorNumber = _passedDoor = 0;
        _message.RefusedDoor = 0;
        _message.Skin = Skin;

        _split?.Deregister();
        _split = null;
        if (IsSplit) {
            _split = new SplitScreen(this, token);
            _split.Register();
        }

        // Unity can only be asked on the main thread
        var ownFolder = Application.persistentDataPath;
        var ownCompany = Application.companyName;
        var variables = SecondCopy.GetVariables(
            _link.Port, token, Process.GetCurrentProcess().Id, _modSettings.PlayerTwoKey, Skin,
            IsSplit, _folder.Company
        );

        _start = Task.Run(() => {
            var watch = Stopwatch.StartNew();
            _folder.Make();
            var log = Path.Combine(SecondCopy.CopySettings(ownFolder, ownCompany, _folder.Company), "Player.log");
            var extraVariables = _folder.GetVariables();
            if (extraVariables != null) {
                foreach (var variable in extraVariables) {
                    variables[variable.Key] = variable.Value;
                }
            }

            Logger.Info($"Made the folder for player 2 in {watch.ElapsedMilliseconds} ms");

            // Without a window there is nothing that could be in front of the game, or in the task bar
            return HiddenProcess.Start(
                _folder.Program,
                IsSplit ? ["-batchmode", "-logFile", log] : ["-batchmode", "-nographics", "-logFile", log],
                variables
            );
        });
    }

    private void OnUpdate() {
        try {
            CheckProcess();
            if (Current != this || _link == null) {
                return;
            }

            while (_link.TryReceive(out var guest)) {
                _lastMessageTime = Time.unscaledTime;
                _hasAnswered = true;
                OnMessage(guest);
            }

            ReadPad();
            UpdateState();
            if (_split != null) {
                SplitScreen.GetSize(out var width, out var height);
                _message.ViewWidth = (short) width;
                _message.ViewHeight = (short) height;
                var gm = global::GameManager.UnsafeInstance;
                if (gm && gm.gameSettings != null) {
                    _message.Volume = gm.gameSettings.masterVolume * gm.gameSettings.soundVolume / 100f;
                }

                _split.Update(gm && gm.gameState == GameState.PAUSED);
            } else {
                FollowThroughDoor();
            }

            _link.Send(_message);
        } catch (Exception e) {
            Logger.Error($"Error in local co-op:\n{e}");
        }
    }

    private void CheckProcess() {
        if (_start != null) {
            if (!_start.IsCompleted) {
                return;
            }

            var start = _start;
            _start = null;
            if (start.IsFaulted) {
                Logger.Error($"Could not start the game of player 2:\n{start.Exception?.GetBaseException()}");
                End(start.Exception?.GetBaseException() is IOException or UnauthorizedAccessException
                    ? GetDriveError()
                    : "Player 2 could not start. Restart the game and try again.");
                return;
            }

            _process = start.Result;
            _lastMessageTime = Time.unscaledTime;
            Logger.Info($"Started the game of player 2 (process {_process.Id})");
            return;
        }

        if (_process == null || _process.IsRunning && Time.unscaledTime - _lastMessageTime < SilenceTime) {
            return;
        }

        var wasRunning = _process.IsRunning;
        Logger.Warn($"The game of player 2 {(wasRunning ? "says nothing anymore" : "ended")}");
        _process.Dispose();
        _process = null;

        if (!wasRunning && !_hasAnswered) {
            // SecondCopy.Check() ends the second copy right away if its saves would not be separate from player 1's
            End("Local co-op does not work on this computer. Nothing was written to your saves.");
            return;
        }

        if (_numRestarts++ < MaxRestarts) {
            UiManager.InternalChatBox.AddMessage("Player 2 dropped out and is coming back...");
            StartProcess();
        } else {
            End("Player 2 dropped out. Quit to the menu and start local co-op again.");
        }
    }

    private static string GetDriveError() => Computer.Kind switch {
        CoopSystem.Windows =>
            "Player 2 could not start: the game has to be on a normal Windows drive (NTFS) that it can write to.",
        CoopSystem.Proton or CoopSystem.Linux =>
            "Player 2 could not start: the game has to be on a normal Linux drive (like ext4 or btrfs, not FAT32 or exFAT) that it can write to.",
        CoopSystem.Mac or CoopSystem.CrossOver =>
            "Player 2 could not start: the game has to be on a normal Mac drive (APFS) that it can write to.",
        _ =>
            "Player 2 could not start: the game has to be on a drive that it can write to."
    };

    private void End(string message) {
        Stop();

        // In the menu nobody would see it
        MonoBehaviourUtil.Instance.StartCoroutine(SayInGame());
        return;

        IEnumerator SayInGame() {
            var end = Time.unscaledTime + 120f;
            while (!HeroController.SilentInstance || !HeroController.SilentInstance.acceptingInput) {
                if (Time.unscaledTime > end) {
                    yield break;
                }

                yield return null;
            }

            UiManager.InternalChatBox.AddMessage(message);
        }
    }

    /// <summary>
    /// The name of the skin of player 2, or nothing for the default skin. Until they choose one, it is never that of player 1.
    /// </summary>
    public string Skin {
        get => _modSettings.PlayerTwoSkin ?? (_modSettings.Skin == PlayerTwoSkin ? OtherPlayerTwoSkin : PlayerTwoSkin);
        set => _message.Skin = _modSettings.PlayerTwoSkin = value;
    }

    private void OnMessage(GuestMessage guest) {
        if (guest.Error != "" && guest.Error != Guest.Error) {
            UiManager.InternalChatBox.AddMessage(guest.Error);
        }

        if (guest.Stage != Guest.Stage) {
            Logger.Info($"Player 2: {guest.Stage}");
            if (guest.Stage == GuestStage.Playing) {
                _numRestarts = 0;
            }
        }

        Guest = guest;
    }

    #region Controllers

    /// <summary>
    /// Find the controller for player 2. Player 1 keeps the one that was used last, or plays with the keyboard if there is
    /// only one.
    /// </summary>
    /// <param name="firstPad">The controller that player 1 keeps, or null.</param>
    /// <param name="numPads">The number of controllers, without those that are another one a second time.</param>
    private static InputDevice FindPad(out InputDevice firstPad, out int numPads) {
        var pads = new List<InputDevice>();
        foreach (var pad in InputManager.Devices.Where(PadTwins.IsPad).OrderByDescending(pad => pad.LastInputTick)) {
            if (!pads.Any(other => PadTwins.AreSame(pad, other))) {
                pads.Add(pad);
            }
        }

        numPads = pads.Count;
        firstPad = pads.Count < 2 ? null : pads[0];
        if (pads.Count < 2) {
            return pads.FirstOrDefault();
        }

        // Too little can have happened yet to be sure which ones are the same. Prefer controllers that were already used, and
        // among unused ones those connected later, so on a docked Steam Deck its unused built-in controls are not taken first
        var first = firstPad;
        var others = Enumerable.Reverse(InputManager.Devices)
            .Where(pad => pads.Contains(pad) && pad != first)
            .OrderByDescending(pad => pad.LastInputTick)
            .ToList();
        return others.FirstOrDefault(pad => !PadTwins.CouldBeSame(pad, first)) ?? others[0];
    }

    /// <summary>
    /// Take a controller for player 2. The game ignores passive controllers when it looks for the one that is used.
    /// </summary>
    private void SetPad(InputDevice pad) {
        if (_pad != null) {
            _pad.Passive = false;
        }

        _twins.ForEach(twin => twin.Passive = false);
        _twins.Clear();

        _pad = pad;
        _buttonsKey = null;
        if (pad == null) {
            return;
        }

        Logger.Info($"Controller of player 2: {pad.Name}");
        TakeFromPlayerOne(pad);
    }

    private static void TakeFromPlayerOne(InputDevice pad) {
        pad.Passive = true;

        if (InputManager.ActiveDevice == pad) {
            // It stays the active one until another one is used, which never happens if player 1 has the keyboard
            typeof(InputManager).GetProperty(nameof(InputManager.ActiveDevice))!
                .GetSetMethod(true).Invoke(null, [InputDevice.Null]);
        }
    }

    /// <summary>
    /// See to it that no controller moves both players, now that more is known about which ones are the same.
    /// </summary>
    private void CheckTwins() {
        if (_pad == null) {
            return;
        }

        if (_firstPad != null && PadTwins.AreSame(_pad, _firstPad)) {
            // Player 2 got what player 1 plays with
            var other = Enumerable.Reverse(InputManager.Devices)
                .Where(pad => PadTwins.IsPad(pad) && !PadTwins.AreSame(pad, _firstPad))
                .OrderByDescending(pad => pad.LastInputTick)
                .FirstOrDefault();
            if (other != null || _isStartedWithPad) {
                Logger.Info("Player 2 has the controller of player 1");
                _playerOnePad = _firstPad;
                SetPad(other);
                return;
            }

            // There is only one, so player 1 has the keyboard
            _firstPad = null;
        }

        foreach (var pad in InputManager.Devices) {
            var isTwin = pad != _pad && PadTwins.IsPad(pad) && PadTwins.AreSame(pad, _pad);
            if (isTwin && !_twins.Contains(pad)) {
                _twins.Add(pad);
                TakeFromPlayerOne(pad);
            } else if (!isTwin && _twins.Remove(pad)) {
                pad.Passive = false;
            }
        }

        if (_twins.Contains(_playerOnePad)) {
            _playerOnePad = _firstPad;
        }
    }

    /// <summary>
    /// Find a controller for player 2 after theirs is gone: never the one of player 1. If that one is gone as well, player 1 gets
    /// the first one that is connected again, or nobody could use the menus.
    /// </summary>
    private InputDevice FindOtherPad() {
        var hasPlayerOne = _playerOnePad == null || _playerOnePad.IsAttached || InputHandler.Instance &&
            InputHandler.Instance.lastActiveController == BindingSourceType.KeyBindingSource;
        return hasPlayerOne ? Enumerable.Reverse(InputManager.Devices)
            .Where(pad => PadTwins.IsPad(pad) && !PadTwins.AreSame(pad, _playerOnePad) && !PadTwins.AreSame(pad, _firstPad))
            .OrderByDescending(pad => pad.LastInputTick)
            .FirstOrDefault() : null;
    }

    private void ReadPad() {
        CheckTwins();

        var active = InputManager.ActiveDevice;
        if (active != _pad && PadTwins.IsPad(active)) {
            _playerOnePad = active;
        }

        if (_pad == null || !_pad.IsAttached) {
            Array.Clear(_message.Controls, 0, _message.Controls.Length);

            var pad = FindOtherPad();
            if (pad != null) {
                SetPad(pad);
                _wasPadMissing = false;
            } else if (!_wasPadMissing) {
                _wasPadMissing = true;
                UiManager.InternalChatBox.AddMessage("Player 2's controller is disconnected. Connect it again to go on.");
            }

            return;
        }

        UpdateButtons();
        if (_isInButtonMenu) {
            Array.Clear(_message.Controls, 0, _message.Controls.Length);
            return;
        }

        PadControls.Read(_pad, _message.Controls);

        if (PauseButtons.Any(button => _pad.GetControl(button).WasPressed)) {
            TogglePause();
        }

        if (!IsSplit) {
            if (CallButtons.Any(button => _pad.GetControl(button).WasPressed)) {
                Call();
            }

            return;
        }

        // In split screen that button opens the inventory of player 2, and both sticks together bring them to player 1
        if (CallButtons.Any(button => _pad.GetControl(button).IsPressed)) {
            _message.Controls[PadControls.Inventory] = 255;
        }

        if (_pad.LeftStickButton.IsPressed && _pad.RightStickButton.IsPressed) {
            Call();
        }
    }

    /// <summary>
    /// Pass on what the buttons of player 2 do. The game saves that for each kind of controller, and only this copy has it.
    /// </summary>
    private void UpdateButtons() {
        var input = InputHandler.Instance;
        var ui = UIManager.instance;
        if (!input || !ui || input.gamepadState == GamepadState.DETACHED) {
            return;
        }

        var isInMenu = ui.menuState == MainMenuState.REMAP_GAMEPAD_MENU && ui.uiState != UIState.PLAYING;
        if (isInMenu != _isInButtonMenu) {
            _isInButtonMenu = isInMenu;
            _buttonsKey = null;
            if (isInMenu) {
                // The menu waits for a button of the controller that is used
                _pad.Passive = false;
            } else {
                TakeFromPlayerOne(_pad);
            }
        }

        if (isInMenu || _buttonsKey != null && Time.unscaledTime < _nextButtonsTime) {
            return;
        }

        _nextButtonsTime = Time.unscaledTime + ButtonsInterval;
        var playerOnePad = _playerOnePad ?? _firstPad;
        if (_buttonsKey == null || playerOnePad == null && input.activeGamepadType != _padType) {
            // Only the game knows which kind it is. If player 1 has the keyboard, its menu stays at the controller of player 2
            input.SetActiveGamepadType(_pad);
            _padType = input.activeGamepadType;
            // Some kinds share their buttons. In the older version of the game, this method is private
            _buttonsKey = "Controller" + typeof(GameSettings)
                .GetMethod("RemapGamepadTypeForSettings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(global::GameManager.instance.gameSettings, [_padType]);
            if (playerOnePad != null) {
                input.SetActiveGamepadType(playerOnePad);
            }
        }

#if GAME_12620
        _message.Buttons = Platform.Current.LocalSharedData.GetString(_buttonsKey, "");
#else
        _message.Buttons = Platform.Current.SharedData.GetString(_buttonsKey, "");
#endif
    }

    /// <summary>
    /// Callback method for when the game goes to another controller. Its menu for the buttons only saves them when it is left, so
    /// what one player changed there would be lost as soon as the other one touches their controller.
    /// </summary>
    private void OnSetActiveGamepadType(
        On.InputHandler.orig_SetActiveGamepadType orig, InputHandler self, InputDevice device
    ) {
        if (_isInButtonMenu) {
            self.SendButtonBindingsToGameSettings();
            global::GameManager.instance.gameSettings.SaveGamepadSettings(self.activeGamepadType);
        }

        orig(self, device);
    }

    private static void TogglePause() {
        var gm = global::GameManager.instance;
        var input = InputHandler.Instance;
        if (gm && input && input.acceptingInput && input.pauseAllowed &&
            gm.gameState is GameState.PLAYING or GameState.PAUSED &&
            !PlayerData.instance.GetBool(nameof(PlayerData.disablePause))) {
            gm.StartCoroutine(gm.PauseGameToggle());
        }
    }

    #endregion

    #region Rooms

    private void OnBeginSceneTransition(
        On.GameManager.orig_BeginSceneTransition orig,
        global::GameManager self,
        global::GameManager.SceneLoadInfo info
    ) {
        _message.IsInScene = false;
        _message.Gate = self.RespawningHero || info.EntryGateName == CoopGuest.DreamGate ? "" : info.EntryGateName;

        orig(self, info);
    }

    private void UpdateState() {
        var gm = global::GameManager.instance;
        var hero = HeroController.SilentInstance;

        var isPaused = gm && gm.gameState == GameState.PAUSED;
        var isAlone = IsAlone;
        if (isPaused && isAlone && !_wasAlone) {
            // The last friend left while the pause menu was open
            TimeController.GenericTimeScale = 0f;
        } else if (isPaused && !isAlone && TimeController.GenericTimeScale == 0f) {
            // A friend came while the pause menu was open, or player 2 opened it
            TimeController.GenericTimeScale = 1f;
        }

        _wasAlone = isAlone;
        _message.IsPaused = isPaused && isAlone;

        var data = PlayerData.instance;
        for (var i = 0; data != null && i < _message.Strength.Length; i++) {
            _message.Strength[i] = (short) data.GetInt(HostMessage.StrengthNames[i]);
        }

        if (!gm || !hero || hero.cState.transitioning || gm.gameState is not (GameState.PLAYING or GameState.PAUSED) ||
            SceneUtil.IsNonGameplayScene(gm.sceneName)) {
            _message.IsInScene = false;
            return;
        }

        if (_message.Scene != gm.sceneName) {
            _message.Scene = gm.sceneName;
            _hasEntered = false;
        }

        if (hero.cState.onGround || !_hasEntered) {
            _message.X = hero.transform.position.x;
            _message.Y = hero.transform.position.y;
        }

        _hasEntered = true;
        _message.IsInScene = !hero.cState.dead;
    }

    /// <summary>
    /// Go through the same door as player 2, who waits in it until player 1 is on the other side.
    /// </summary>
    private void FollowThroughDoor() {
        if (Guest.DoorNumber == 0 || Guest.DoorNumber == _message.RefusedDoor || Guest.DoorNumber == _passedDoor) {
            return;
        }

        if (Guest.DoorScene == _message.Scene) {
            _passedDoor = Guest.DoorNumber;
            return;
        }

        if (_doorNumber != Guest.DoorNumber) {
            _doorNumber = Guest.DoorNumber;
            _doorTime = Time.unscaledTime;
        }

        if (!_message.IsInScene) {
            // Player 1 is on the way already
            return;
        }

        var hero = HeroController.instance;
        if (hero.acceptingInput && !hero.controlReqlinquished && !hero.cState.hazardRespawning &&
            !PlayerData.instance.GetBool("atBench") &&
            global::GameManager.instance.gameState == GameState.PLAYING) {
            Logger.Info($"Following player 2 to {Guest.DoorScene}, {Guest.DoorGate}");
            _passedDoor = Guest.DoorNumber;
            global::GameManager.instance.BeginSceneTransition(new global::GameManager.SceneLoadInfo {
                SceneName = Guest.DoorScene,
                EntryGateName = Guest.DoorGate,
                PreventCameraFadeOut = false,
                WaitForSceneTransitionCameraFade = true,
                Visualization = global::GameManager.SceneLoadVisualizations.Default
            });
        } else if (Time.unscaledTime - _doorTime > FollowTime) {
            Logger.Info("Player 1 can't follow player 2 right now");
            _message.RefusedDoor = Guest.DoorNumber;
        }
    }

    /// <summary>
    /// Bring player 2 to player 1.
    /// </summary>
    public void Call() {
        if (!IsTogether && !IsSplit || Time.unscaledTime < _nextCallTime) {
            return;
        }

        _nextCallTime = Time.unscaledTime + CallInterval;
        _message.CallNumber++;
    }

    #endregion

    /// <summary>
    /// Show player 2 where they are right now. Positions over the network are shown a little later, so that they are smooth, but
    /// from the same computer they already are, and whoever holds the controller notices every delay.
    /// </summary>
    public void ShowPlayerTwo() {
        if (IsTogether && !Guest.IsDead) {
            _clientManager.MovePlayer(SecondCopy.Username, Guest.X, Guest.Y);
        }
    }

    /// <summary>
    /// Get the object of player 2 in this room, or null.
    /// </summary>
    public GameObject GetPlayerTwo() =>
        IsTogether ? _clientManager.GetPlayerObject(SecondCopy.Username) : null;
}
