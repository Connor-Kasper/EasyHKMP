// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Hkmp.Util;

/// <summary>
/// Keeps Easy HKMP working for players who also have the regular HKMP, usually from Lumafly. Both are called HKMP, so
/// add-ons for HKMP work with either of them.
/// </summary>
internal static class OtherHkmp {
    /// <summary>
    /// Lumafly's list of installed mods. A mod in "Mods" is one that Lumafly installed from its list, which "Update all"
    /// and installing an add-on replace with the regular version. A mod in "NotInModlinksMods" with "ModlinksMod" is
    /// Lumafly's own way of keeping another version of a mod from its list: it then only replaces it when the player
    /// clicks Update, Reset or Reinstall on it.
    /// </summary>
    private const string LumaflyFile = "InstalledMods.json";

    /// <summary>
    /// Lumafly's settings, with the game folder that it manages.
    /// </summary>
    private const string LumaflySettings = "HKInstallerSettings.json";

    /// <summary>
    /// Returns the other folders in the Mods folder with a copy of HKMP that the Modding API loads. With two copies, the
    /// Modding API starts neither of them ("Duplicate mod detected").
    /// </summary>
    /// <param name="modsDir">The Mods folder of the game.</param>
    /// <param name="ownDir">The folder of this mod, which is not counted.</param>
    public static List<string> FindOtherCopies(string modsDir, string ownDir) {
        var found = new List<string>();
        foreach (var dir in Directory.GetDirectories(modsDir)) {
            // The Modding API loads only the files directly in each folder, and never the ones in "Disabled"
            if (SamePath(dir, ownDir) || Path.GetFileName(dir).Equals("Disabled", StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            foreach (var file in Directory.GetFiles(dir, "*.dll")) {
                try {
                    if (AssemblyName.GetAssemblyName(file).Name == "HKMP") {
                        found.Add(dir);
                        break;
                    }
                } catch (Exception) {
                    // Not a .NET file, or it can't be read: then it's not HKMP either
                }
            }
        }

        return found;
    }

    /// <summary>
    /// If Lumafly manages this game and has this mod written down as its regular HKMP, write it down as another version
    /// of HKMP instead, so that "Update all" and add-ons don't put the regular HKMP back over it. Only when Lumafly is
    /// closed, because it writes its whole list again from memory with every change.
    /// </summary>
    /// <param name="configDir">Lumafly's folder with its settings.</param>
    /// <param name="modDir">The folder of this mod.</param>
    /// <param name="lumaflyOpen">Whether Lumafly is open.</param>
    /// <returns>What was done, for the log.</returns>
    public static string RegisterWithLumafly(string configDir, string modDir, Func<bool> lumaflyOpen) {
        var file = Path.Combine(configDir, LumaflyFile);
        var settings = Path.Combine(configDir, LumaflySettings);
        if (!File.Exists(file) || !File.Exists(settings)) {
            return "Lumafly is not used";
        }

        // Lumafly only knows the folder called HKMP as HKMP
        var modsDir = Path.GetDirectoryName(modDir);
        if (!Path.GetFileName(modDir).Equals("HKMP", StringComparison.OrdinalIgnoreCase) || modsDir == null) {
            return "Lumafly: not in the HKMP folder, nothing to do";
        }

        var managed = (string) JObject.Parse(File.ReadAllText(settings))["ManagedFolder"];
        if (managed == null || !SamePath(managed, Path.GetDirectoryName(modsDir))) {
            return "Lumafly manages another game folder, nothing to do";
        }

        var list = JObject.Parse(File.ReadAllText(file));
        if (list["Mods"] is not JObject mods || mods["HKMP"] is not JObject regular) {
            return "Lumafly already leaves this HKMP alone";
        }

        if (lumaflyOpen()) {
            return "Lumafly is open, so it can't be told yet that this HKMP is not the regular one";
        }

        if (list["NotInModlinksMods"] is not JObject custom) {
            list["NotInModlinksMods"] = custom = new JObject();
        }

        mods.Remove("HKMP");
        custom["HKMP"] = new JObject {
            ["Installed"] = true,
            ["ModlinksMod"] = true,
            // This mod runs, so it is in Mods\HKMP, which is what Lumafly calls enabled
            ["Enabled"] = true,
            ["Pinned"] = regular["Pinned"] ?? false
        };

        // A copy of Lumafly's list as it was, then the new list in one step, so that it is never half written
        var backup = file + ".before-easyhkmp";
        if (!File.Exists(backup)) {
            File.Copy(file, backup);
        }

        File.WriteAllText(file + ".new", list.ToString(Formatting.Indented));
        File.Replace(file + ".new", file, null);
        return "Lumafly now keeps this HKMP and no longer replaces it with the regular one";
    }

    /// <summary>
    /// Whether a program called Lumafly is running. If that can't be checked, it counts as open.
    /// </summary>
    public static bool IsLumaflyOpen() {
        try {
            var processes = Process.GetProcessesByName("Lumafly");
            foreach (var process in processes) {
                process.Dispose();
            }

            return processes.Length > 0;
        } catch (Exception) {
            return true;
        }
    }

    private static bool SamePath(string path, string otherPath) {
        // On Linux, a backslash can be part of a name, and names that only differ in upper and lower case are not the same
        var isWindows = Path.DirectorySeparatorChar == '\\';
        string Normal(string p) => Path.GetFullPath(isWindows ? p.Replace('/', '\\') : p).TrimEnd('\\', '/');
        return string.Equals(
            Normal(path), Normal(otherPath), isWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
        );
    }

    /// <summary>
    /// Shows on the title screen why multiplayer is missing, as long as the mod was not started.
    /// </summary>
    internal class Message : MonoBehaviour {
        public string Text;

        private GUIStyle _style;

        public void OnGUI() {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Menu_Title") {
                return;
            }

            _style ??= new GUIStyle(GUI.skin.box) {
                fontSize = Mathf.Max(16, Screen.height / 40), wordWrap = true, alignment = TextAnchor.MiddleCenter
            };
            var width = Screen.width * 0.6f;
            var height = Mathf.Max(Screen.height * 0.2f, _style.CalcHeight(new GUIContent(Text), width) + 20f);
            GUI.Box(new Rect((Screen.width - width) / 2, Screen.height * 0.03f, width, height), Text, _style);
        }
    }

    /// <summary>
    /// Shows a message box on the title screen.
    /// </summary>
    /// <param name="text">The message to show.</param>
    /// <returns>The created GameObject, or null if it could not be created.</returns>
    public static GameObject ShowMessage(string text) {
        try {
            var gameObject = new GameObject("Easy HKMP message");
            UnityEngine.Object.DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<Message>().Text = text;
            return gameObject;
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>
    /// Called when the mod is created, before the Modding API decides whether it starts it. Logs other copies of HKMP,
    /// and shows a message about them.
    /// </summary>
    /// <param name="log">Writes to the ModLog.</param>
    /// <returns>The object with the message, or null if there is no other copy.</returns>
    public static GameObject CheckAtStart(Action<string> log) {
        try {
            var ownDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var modsDir = Path.GetDirectoryName(ownDir);
            if (string.IsNullOrEmpty(ownDir) || string.IsNullOrEmpty(modsDir)) {
                return null;
            }

            var others = FindOtherCopies(modsDir, ownDir);
            if (others.Count == 0) {
                return null;
            }

            var names = string.Join(", ", others.Select(dir => "Mods/" + Path.GetFileName(dir)).ToArray());
            log($"Another copy of HKMP is in {names}. With two, the Modding API starts neither of them");

            return ShowMessage(
                $"Easy HKMP can't start, because another copy of HKMP is in {names}.\n" +
                "Close the game and run the installer of Easy HKMP again. It moves the other copy to Mods/Disabled."
            );
        } catch (Exception e) {
            log($"Could not look for other copies of HKMP: {e.Message}");
            return null;
        }
    }
}
