// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Server.Save;
using Hkmp.Game.Settings;
using Hkmp.Logging;
using Hkmp.Menu;
using Hkmp.Util;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp;

/// <summary>
/// Mod class for the HKMP mod.
/// </summary>
internal class HkmpMod : Mod, IGlobalSettings<ModSettings>, ILocalSettings<ModSaveFile>, ICustomMenuMod {
    /// <summary>
    /// Dictionary containing preloaded objects by scene name and object path.
    /// </summary>
    public static Dictionary<string, Dictionary<string, GameObject>> PreloadedObjects;
    
    /// <summary>
    /// Statically create Settings object, so it can be accessed early.
    /// </summary>
    private ModSettings _modSettings = new ModSettings();

    /// <summary>
    /// The game manager instance.
    /// </summary>
    private Game.GameManager _gameManager;

    /// <summary>
    /// The HKMP mod menu.
    /// </summary>
    private ModMenu _modMenu;

    /// <summary>
    /// Construct the HKMP mod.
    /// </summary>
    public HkmpMod() : base("HKMP") {
        // The Modding API creates the mod twice when another copy of HKMP is loaded, and then starts neither
        if (!_checkedOtherCopies) {
            _checkedOtherCopies = true;

            // Before anything else, because it makes sure that the hidden copy of local co-op can't change a save
            SecondCopy.Check();

            _otherCopyMessage = OtherHkmp.CheckAtStart(Log);
        }
    }

    /// <summary>
    /// Whether other copies of HKMP were looked for.
    /// </summary>
    private static bool _checkedOtherCopies;

    /// <summary>
    /// The message about another copy of HKMP, or null.
    /// </summary>
    private static GameObject _otherCopyMessage;

    /// <inheritdoc />
    public override string GetVersion() {
        return Version.String;
    }

    /// <inheritdoc />
    public override List<(string, string)> GetPreloadNames() {
        return [
            ("GG_Sly", "Battle Scene/Sly Boss/Cyclone Tink"),
            ("GG_Sly", "Battle Scene/Sly Boss/S1")
        ];
    }

    /// <inheritdoc />
    public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects) {
        PreloadedObjects = preloadedObjects;
        
        // Add the logger that logs to the ModLog
        Logger.AddLogger(new ModLogger());

        Logger.Info($"Initializing HKMP v{Version.String}");

        // Create a persistent gameObject where we can add the MonoBehaviourUtil to
        var gameObject = new GameObject("HKMP Persistent GameObject");
        Object.DontDestroyOnLoad(gameObject);
        gameObject.AddComponent<MonoBehaviourUtil>();

        if (!SecondCopy.IsOn) {
            Updater.RemoveOldFiles();
        }

        if (_otherCopyMessage != null) {
            Object.Destroy(_otherCopyMessage);
            _otherCopyMessage = null;
        }

        try {
            var modDir = Path.GetDirectoryName(typeof(HkmpMod).Assembly.Location);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(modDir) && !string.IsNullOrEmpty(appData) && !SecondCopy.IsOn) {
                var lumaflyDir = Path.Combine(appData, "HKModInstaller");
                if (SystemInfo.operatingSystemFamily == OperatingSystemFamily.MacOSX) {
                    // On a Mac the game means ~/.config with this, but newer versions of Lumafly use this folder
                    var macDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        "Library", "Application Support", "HKModInstaller"
                    );
                    if (File.Exists(Path.Combine(macDir, "InstalledMods.json"))) {
                        lumaflyDir = macDir;
                    }
                }

                System.Threading.ThreadPool.QueueUserWorkItem(_ => {
                    try {
                        Logger.Info(OtherHkmp.RegisterWithLumafly(lumaflyDir, modDir, OtherHkmp.IsLumaflyOpen));
                    } catch (Exception e) {
                        Logger.Warn($"Could not check Lumafly's list of mods: {e.Message}");
                    }
                });
            }
        } catch (Exception e) {
            Logger.Warn($"Could not check Lumafly's list of mods: {e.Message}");
        }

        try {
            InitializeCore();
        } catch (Exception e) {
            Logger.Error($"Could not initialize HKMP:\n{e}");
            OtherHkmp.ShowMessage(GetInitErrorMessage(e));
            throw;
        }
    }

    /// <summary>
    /// Separate non-inlined method so missing dependencies (such as BouncyCastle.Cryptography.dll or mismatched
    /// game assemblies) throw inside the try/catch of <see cref="Initialize"/> instead of while JIT-compiling it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeCore() {
        // Without a file with settings they were not changed yet
        SecondCopy.ChangeSettings(_modSettings);

        _gameManager = new Game.GameManager(_modSettings);

        _modMenu = new ModMenu(
            _modSettings,
            _gameManager.ClientManager,
            _gameManager.ServerManager,
            _gameManager.NetClient
        );
        _modMenu.Initialize();

        if (SecondCopy.IsOn) {
            return;
        }

        ModHooks.SavegameLoadHook += SaveBackup.Make;

        UserCount.CountPerson(_modSettings, SaveGlobalSettings);
    }

    /// <summary>
    /// Build a short plain message for the main menu explaining why HKMP could not start and what to do.
    /// </summary>
    private static string GetInitErrorMessage(Exception exception) {
        var firstLine = GetFirstErrorLine(exception);

        // Without its file the error only names a type of HKMP, so look for the library itself
        var isBouncyCastleLoaded = Array.Exists(
            AppDomain.CurrentDomain.GetAssemblies(),
            assembly => assembly.GetName().Name == "BouncyCastle.Cryptography"
        );

        for (var current = exception; current != null; current = current.InnerException) {
            var detail = (current as FileNotFoundException)?.FileName + " " +
                         (current as FileLoadException)?.FileName + " " +
                         current.Message;

            if (!isBouncyCastleLoaded || detail.IndexOf("BouncyCastle", StringComparison.OrdinalIgnoreCase) >= 0) {
                return
                    "Easy HKMP could not start because BouncyCastle.Cryptography.dll is missing or blocked.\n" +
                    "Close the game and run the Easy HKMP installer again. If this comes back, your antivirus may be removing the file.\n" +
                    $"Error: {firstLine}";
            }

            if (current is TypeLoadException or MissingMethodException or MissingFieldException or FileNotFoundException &&
                (detail.IndexOf("TMPro", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 detail.IndexOf("TeamCherry.TK2D", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 detail.IndexOf("TeamCherry.Localization", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 detail.IndexOf("MMHOOK_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 detail.IndexOf("EnterSceneDreamGate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 detail.IndexOf("HeroController", StringComparison.OrdinalIgnoreCase) >= 0)) {
                return
                    "Easy HKMP could not start because this HKMP.dll does not match your Hollow Knight or Modding API version.\n" +
                    "Close the game and run the Easy HKMP installer again. It picks the right files for your version.\n" +
                    $"Error: {firstLine}";
            }

            if (current is FileNotFoundException or FileLoadException or BadImageFormatException or DllNotFoundException) {
                return
                    "Easy HKMP could not start because a required file is missing or blocked.\n" +
                    "Close the game and run the Easy HKMP installer again. If this comes back, your antivirus may be removing the file.\n" +
                    $"Error: {firstLine}";
            }
        }

        return
            "Easy HKMP could not start. Close the game and run the installer again, or try it without your other mods.\n" +
            "If it still happens, ask for help and send ModLog.txt.\n" +
            $"Error: {firstLine}";
    }

    /// <summary>
    /// Get the first line of the most specific error for the main menu message.
    /// </summary>
    private static string GetFirstErrorLine(Exception exception) {
        var root = exception is TypeInitializationException && exception.InnerException != null
            ? exception.InnerException
            : exception;
        var message = root.Message ?? "";
        var lineEnd = message.IndexOfAny(['\r', '\n']);
        if (lineEnd >= 0) {
            message = message.Substring(0, lineEnd);
        }

        var line = string.IsNullOrWhiteSpace(message)
            ? root.GetType().Name
            : $"{root.GetType().Name}: {message.Trim()}";
        return line.Length > 160 ? line.Substring(0, 157) + "..." : line;
    }

    /// <inheritdoc />
    public void OnLoadGlobal(ModSettings modSettings) {
        _modSettings = modSettings ?? new ModSettings();
        _modSettings.Keybinds ??= new Keybinds();
        _modSettings.DisabledAddons ??= [];
        _modSettings.SkinPresets ??= [];
        SecondCopy.ChangeSettings(_modSettings);
    }

    /// <inheritdoc />
    public ModSettings OnSaveGlobal() {
        return _modSettings;
    }

    /// <inheritdoc />
    public void OnLoadLocal(ModSaveFile modSaveFile) {
        _gameManager?.ServerManager?.OnLoadLocal(modSaveFile);
    }
    
    /// <inheritdoc />
    public ModSaveFile OnSaveLocal() {
        return _gameManager?.ServerManager?.OnSaveLocal() ?? new ModSaveFile();
    }

    /// <inheritdoc />
    public MenuScreen GetMenuScreen(MenuScreen modListMenu, ModToggleDelegates? toggleDelegates) {
        return _modMenu?.CreateMenu(modListMenu) ?? modListMenu;
    }

    /// <inheritdoc />
    public bool ToggleButtonInsideMenu => true;
}
