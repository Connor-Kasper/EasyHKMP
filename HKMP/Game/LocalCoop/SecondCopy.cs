// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Hkmp.Game.Settings;
using Microsoft.Win32;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Knows whether this is the hidden copy of the game that holds the hero of player 2 in local co-op, and keeps that copy from
/// changing anything of the player.
/// </summary>
internal static class SecondCopy {
    /// <summary>
    /// The environment variable with everything that the hidden copy needs to know. Only that copy has it.
    /// </summary>
    private const string Variable = "EASYHKMP_PLAYER_2";

    /// <summary>
    /// The name of player 2.
    /// </summary>
    public const string Username = "Player2";

    /// <summary>
    /// How often the hidden copy calculates its game. It draws nothing, and more than the screen shows makes the way from the
    /// controller to the picture shorter.
    /// </summary>
    private const int FrameRate = 120;

    /// <summary>
    /// The names in the registry for whether a language was chosen, and which one. Unity adds the numbers, which only depend on
    /// the name.
    /// </summary>
    private const string LanguageSetValue = "GameLangSet_h1172976845";
    private const string LanguageValue = "M2H_lastLanguage_h3859156181";

    /// <summary>
    /// Whether this is the hidden copy.
    /// </summary>
    public static bool IsOn { get; private set; }

    /// <summary>
    /// The port and the secret number for the connection to the copy that is shown.
    /// </summary>
    public static int LinkPort { get; private set; }
    public static ulong Token { get; private set; }

    /// <summary>
    /// The key of player 2, with which the host stores their character.
    /// </summary>
    private static string _authKey;

    /// <summary>
    /// The name of the character of player 2.
    /// </summary>
    private static string _skin;

    /// <summary>
    /// Get the variables for starting the hidden copy.
    /// </summary>
    public static Dictionary<string, string> GetVariables(int linkPort, ulong token, int processId, string authKey, string skin, string company) {
        var variables = new Dictionary<string, string> {
            [Variable] = string.Join(";", linkPort, token, processId, authKey, skin, company)
        };

        // Steam tells its games with these which one they are. Without them, and without the files of Steam in its folder, the
        // hidden copy has nothing to do with Steam
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>()) {
            if (name.StartsWith("Steam", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("DOORSTOP", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("VALVE", StringComparison.OrdinalIgnoreCase) >= 0) {
                variables[name] = null;
            }
        }

        return variables;
    }

    /// <summary>
    /// Look whether this is the hidden copy. This has to be called before anything else of the mod, because it makes sure that
    /// the hidden copy can't reach the saves of the player. If it could, it ends right here.
    /// </summary>
    public static void Check() {
        var isInFolder = Application.dataPath.Replace('\\', '/').Contains($"/{PlayerTwoFolder.FolderName}/");
        var value = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(value)) {
            if (isInFolder) {
                // Somebody started it by hand
                Application.Quit();
            }

            return;
        }

        var parts = value.Split([';'], 6);
        if (!isInFolder || parts.Length != 6 || Application.companyName != parts[5] ||
            !Application.persistentDataPath.Replace('\\', '/').Contains($"/{parts[5]}/") ||
            !int.TryParse(parts[0], out var linkPort) || !ulong.TryParse(parts[1], out var token) ||
            !int.TryParse(parts[2], out var processId)) {
            HiddenProcess.EndNow();
            return;
        }

        IsOn = true;
        LinkPort = linkPort;
        Token = token;
        _authKey = parts[3];
        _skin = parts[4];

        // Windows ends us together with the other copy already. This is in case that does not work
        new Thread(() => HiddenProcess.EndWith(processId)) { IsBackground = true, Name = "HKMP other copy" }.Start();

        Application.runInBackground = true;
        KeepQuiet();
        BlockSaves();
    }

    /// <summary>
    /// Change the settings that are different for player 2.
    /// </summary>
    public static void ChangeSettings(ModSettings settings) {
        if (!IsOn) {
            return;
        }

        settings.AuthKey = _authKey;
        settings.Username = Username;
        settings.Skin = _skin;
        settings.CheckForUpdates = false;
        settings.CountMe = false;
        settings.OpenSkinPicker = false;
    }

    /// <summary>
    /// Keep the hidden copy silent, and calculate the game without waiting for a screen. The game sets these again at times.
    /// </summary>
    public static void KeepQuiet() {
        if (AudioListener.volume != 0f) {
            AudioListener.volume = 0f;
        }

        if (QualitySettings.vSyncCount != 0) {
            QualitySettings.vSyncCount = 0;
        }

        if (Application.targetFrameRate != FrameRate) {
            Application.targetFrameRate = FrameRate;
        }
    }

    /// <summary>
    /// The hidden copy has its own folder for saves, so it can't change those of the player. It does not need to write any there
    /// either.
    /// </summary>
    private static void BlockSaves() {
        On.DesktopPlatform.WriteSaveSlot += (_, _, slot, _, callback) => {
            Logger.Info($"Player 2: not writing save slot {slot}");
            callback?.Invoke(true);
        };
        On.DesktopPlatform.ClearSaveSlot += (_, _, _, callback) => callback?.Invoke(true);
        On.DesktopPlatform.PushAchievementUnlock += (_, _, _) => { };
        On.DesktopPlatform.ResetAchievements += (_, _) => { };
    }

    /// <summary>
    /// Give the hidden copy the settings of the other mods, so that both copies play with the same ones.
    /// </summary>
    /// <param name="ownFolder">The folder for saves and settings of the copy that is shown.</param>
    /// <param name="ownCompany">The company name of the copy that is shown.</param>
    /// <param name="company">The company name of the hidden copy.</param>
    /// <returns>The folder for saves and settings of the hidden copy.</returns>
    public static string CopySettings(string ownFolder, string ownCompany, string company) {
        var own = new DirectoryInfo(ownFolder);
        if (own.Parent?.Parent == null || own.Parent.Name != ownCompany || company == ownCompany) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var target = Directory.CreateDirectory(Path.Combine(own.Parent.Parent.FullName, company, own.Name));
        foreach (var old in target.GetFiles("*.GlobalSettings.json")) {
            old.Delete();
        }

        foreach (var file in own.GetFiles("*.GlobalSettings.json")) {
            file.CopyTo(Path.Combine(target.FullName, file.Name), true);
        }

        // The game keeps its language in the registry, and waits for somebody to choose one if there is none
        using var ownKey = Registry.CurrentUser.OpenSubKey($@"Software\{ownCompany}\{own.Name}");
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\{company}\{own.Name}");
        key!.SetValue(LanguageSetValue, 1, RegistryValueKind.DWord);
        if (ownKey?.GetValue(LanguageValue) is byte[] language) {
            key.SetValue(LanguageValue, language, RegistryValueKind.Binary);
        }

        return target.FullName;
    }
}
