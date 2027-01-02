// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;
using Hkmp.Game.Settings;
using Microsoft.Win32;
using MonoMod.RuntimeDetour;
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
    /// The name of player 2 if they have no other one.
    /// </summary>
    public const string DefaultUsername = "Player2";

    /// <summary>
    /// How often the hidden copy calculates its game. It draws nothing, and more than the screen shows makes the way from the
    /// controller to the picture shorter. In split screen it draws each time.
    /// </summary>
    private const int FrameRate = 120;
    private const int SplitFrameRate = 60;

    /// <summary>
    /// How long to keep the memory after giving some back, in seconds.
    /// </summary>
    private const float MemoryTime = 120;

    /// <summary>
    /// The names in the registry for whether a language was chosen, and which one. Unity adds the numbers, which only depend on
    /// the name.
    /// </summary>
    private const string LanguageSetValue = "GameLangSet_h1172976845";
    private const string LanguageValue = "M2H_lastLanguage_h3859156181";

    /// <summary>
    /// The unhashed PlayerPrefs names for whether a language was chosen, and which one, used on Linux and Mac.
    /// </summary>
    private const string LanguageSetName = "GameLangSet";
    private const string LanguageName = "M2H_lastLanguage";

    /// <summary>
    /// Buffer size for macOS realpath() (PATH_MAX is 1024 on macOS).
    /// </summary>
    private const int MacPathBufferSize = 4096;

    /// <summary>
    /// The hooks that keep the preferences of player 1. They only work as long as something holds them.
    /// </summary>
    private static readonly List<Hook> PreferenceHooks = [];

    /// <summary>
    /// When to give memory back again.
    /// </summary>
    private static float _nextMemoryTime;

    /// <summary>
    /// Whether this is the hidden copy.
    /// </summary>
    public static bool IsOn { get; private set; }

    /// <summary>
    /// The name of player 2, in both copies.
    /// </summary>
    public static string Username { get; set; } = DefaultUsername;

    /// <summary>
    /// The port and the secret number for the connection to the copy that is shown.
    /// </summary>
    public static int LinkPort { get; private set; }
    public static ulong Token { get; private set; }

    /// <summary>
    /// Whether player 2 has their own half of the screen, so that this copy has to draw its picture.
    /// </summary>
    public static bool IsSplit { get; private set; }

    /// <summary>
    /// How loud the sounds of this copy are. They are only played if player 2 is somewhere else than player 1, and the music never.
    /// </summary>
    public static float Volume { get; set; }

    /// <summary>
    /// The key of player 2, with which the host stores their character.
    /// </summary>
    private static string _authKey;

    /// <summary>
    /// The name of the character of player 2.
    /// </summary>
    private static string _skin;

    /// <summary>
    /// The language of player 1, read on the main thread when starting the hidden copy on Linux or Mac.
    /// </summary>
    private static volatile string _language;

    /// <summary>
    /// Get the variables for starting the hidden copy.
    /// </summary>
    public static Dictionary<string, string> GetVariables(int linkPort, ulong token, int processId, string authKey, string skin, bool isSplit, string company) {
        var variables = new Dictionary<string, string> {
            [Variable] = string.Join(
                ";", linkPort, token, processId, authKey, Uri.EscapeDataString(skin), isSplit ? 1 : 0,
                Uri.EscapeDataString(Username), company
            )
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

        if (Computer.Kind == CoopSystem.Linux) {
            FilterPreload(variables, "LD_PRELOAD", [':', ' ', '\t']);
            if (Environment.GetEnvironmentVariable("MANGOHUD") != null) {
                variables["MANGOHUD"] = null;
            }

            ReadPlayerLanguage();
        } else if (Computer.Kind == CoopSystem.Mac) {
            // macOS paths often contain spaces (such as "Application Support"), so DYLD_INSERT_LIBRARIES only splits on ':'
            FilterPreload(variables, "DYLD_INSERT_LIBRARIES", [':']);
            ReadPlayerLanguage();
        }

        return variables;
    }

    private static void ReadPlayerLanguage() {
        try {
            _language = PlayerPrefs.GetString(LanguageName, "");
        } catch (Exception) {
            _language = "";
        }
    }

    /// <summary>
    /// Remove Steam overlay and MangoHud entries from a preload variable while keeping other entries, such as a mod loader.
    /// </summary>
    private static void FilterPreload(Dictionary<string, string> variables, string name, char[] separators) {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(value)) {
            return;
        }

        var entries = value.Split(separators, StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(entries.Length);
        foreach (var entry in entries) {
            if (!IsUnwantedPreload(entry)) {
                kept.Add(entry);
            }
        }

        if (kept.Count != entries.Length) {
            variables[name] = kept.Count > 0 ? string.Join(":", kept) : null;
        }
    }

    private static bool IsUnwantedPreload(string entry) {
        var fileName = Path.GetFileName(entry);
        return fileName.IndexOf("gameoverlayrenderer", StringComparison.OrdinalIgnoreCase) >= 0 ||
               fileName.IndexOf("mangohud", StringComparison.OrdinalIgnoreCase) >= 0 ||
               entry.IndexOf("/mangohud/", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Look whether this is the hidden copy. This has to be called before anything else of the mod, because it makes sure that
    /// the hidden copy can't reach the saves of the player. If it could, it ends right here.
    /// </summary>
    public static void Check() {
        Computer.Init();

        var dataPath = Application.dataPath.Replace('\\', '/');
        var isInFolder = dataPath.Contains($"/{PlayerTwoFolder.FolderName}/");
        var value = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(value)) {
            if (isInFolder) {
                // Somebody started it by hand
                if (Computer.Kind == CoopSystem.Mac) {
                    HiddenProcess.EndNow();
                } else {
                    Application.Quit();
                }
            }

            return;
        }

        var parts = value.Split([';'], 8);
        if (Computer.Kind == CoopSystem.Unknown || !isInFolder || parts.Length != 8 ||
            string.IsNullOrEmpty(parts[7]) || Application.companyName != parts[7] ||
            !HasOwnSaveFolder(dataPath, parts[7]) ||
            !int.TryParse(parts[0], out var linkPort) || !ulong.TryParse(parts[1], out var token) ||
            !int.TryParse(parts[2], out var processId)) {
            HiddenProcess.EndNow();
            return;
        }

        IsOn = true;
        LinkPort = linkPort;
        Token = token;
        _authKey = parts[3];
        _skin = Uri.UnescapeDataString(parts[4]);
        IsSplit = parts[5] == "1";
        Username = Uri.UnescapeDataString(parts[6]);

        // Windows ends us together with the other copy already. This is in case that does not work, and for Linux and Mac
        new Thread(() => HiddenProcess.EndWith(processId)) { IsBackground = true, Name = "HKMP other copy" }.Start();

        Application.runInBackground = true;
        KeepQuiet();
        BlockSaves();

        // Between two rooms, where the screen is black and nobody notices if it takes a moment
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, scene) => GiveMemoryBack(scene.name == "Menu_Title");
    }

    /// <summary>
    /// Check that Unity's save folder is separate from player 1's: inside our folder on Mac, or under our company name elsewhere.
    /// </summary>
    private static bool HasOwnSaveFolder(string dataPath, string company) {
        var persistentPath = Application.persistentDataPath;
        if (string.IsNullOrEmpty(persistentPath)) {
            return false;
        }

        if (Computer.Kind != CoopSystem.Mac) {
            return persistentPath.Replace('\\', '/').Contains($"/{company}/");
        }

        return IsInsideMacFolder(dataPath, persistentPath);
    }

    private static bool IsInsideMacFolder(string dataPath, string persistentPath) {
        try {
            var marker = $"/{PlayerTwoFolder.FolderName}/";
            var markerIndex = dataPath.LastIndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0) {
                return false;
            }

            var ourFolder = dataPath.Substring(0, markerIndex + marker.Length - 1);
            var ourHome = Path.Combine(ourFolder, PlayerTwoFolder.HomeFolderName);
            if (!Directory.Exists(ourHome)) {
                return false;
            }

            var resolvedHome = TryMacRealPath(ourHome);
            if (string.IsNullOrEmpty(resolvedHome)) {
                return false;
            }

            resolvedHome = resolvedHome.TrimEnd('/');
            var resolvedPersistent = ResolveMacPath(persistentPath);
            if (string.IsNullOrEmpty(resolvedPersistent)) {
                return false;
            }

            return resolvedPersistent.StartsWith(resolvedHome + "/", StringComparison.Ordinal);
        } catch (Exception) {
            return false;
        }
    }

    private static string ResolveMacPath(string path) {
        var full = Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
        if (full.Length == 0) {
            return null;
        }

        // Resolve the deepest existing ancestor with realpath() so symlinks match and ".." or symlink escapes cannot pass
        var tail = "";
        var current = full;
        while (!string.IsNullOrEmpty(current)) {
            var resolved = TryMacRealPath(current);
            if (resolved != null) {
                resolved = resolved.TrimEnd('/');
                return tail.Length == 0 ? resolved : $"{resolved}/{tail}";
            }

            var slash = current.LastIndexOf('/');
            if (slash <= 0) {
                break;
            }

            var segment = current.Substring(slash + 1);
            tail = tail.Length == 0 ? segment : $"{segment}/{tail}";
            current = current.Substring(0, slash);
        }

        return null;
    }

    private static string TryMacRealPath(string path) {
        var count = Encoding.UTF8.GetByteCount(path);
        var input = new byte[count + 1];
        Encoding.UTF8.GetBytes(path, 0, path.Length, input, 0);

        var output = new byte[MacPathBufferSize];
        if (MacRealPath(input, output) == IntPtr.Zero) {
            return null;
        }

        var length = Array.IndexOf(output, (byte) 0);
        return length > 0 ? Encoding.UTF8.GetString(output, 0, length) : null;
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
        settings.Skin = _skin == "" ? null : _skin;
        settings.CheckForUpdates = false;
        settings.CountMe = false;
        settings.OpenSkinPicker = false;
    }

    /// <summary>
    /// Keep the hidden copy silent, and calculate the game without waiting for a screen. The game sets these again at times.
    /// </summary>
    public static void KeepQuiet() {
        if (AudioListener.volume != Volume) {
            AudioListener.volume = Volume;
        }

        if (Volume > 0f) {
            MuteMusic();
        }

        if (QualitySettings.vSyncCount != 0) {
            QualitySettings.vSyncCount = 0;
        }

        var frameRate = IsSplit ? SplitFrameRate : FrameRate;
        if (Application.targetFrameRate != frameRate) {
            Application.targetFrameRate = frameRate;
        }
    }

    private static void MuteMusic() {
        var gm = global::GameManager.UnsafeInstance;
        var audio = gm ? gm.AudioManager : null;
        if (!audio) {
            return;
        }

        foreach (var name in new[] { "musicSources", "atmosSources" }) {
            foreach (var source in Modding.ReflectionHelper.GetField<AudioManager, AudioSource[]>(audio, name)) {
                if (source && !source.mute) {
                    source.mute = true;
                }
            }
        }
    }

    /// <summary>
    /// Give the memory back that this copy does not use. It loads all pictures and sounds of the game like the other copy, but
    /// never shows or plays them, which is about half of its memory. What it needs after all comes back by itself.
    /// </summary>
    /// <param name="always">Whether to do it even if the last time was not long ago.</param>
    private static void GiveMemoryBack(bool always) {
        if (Computer.Kind != CoopSystem.Windows || IsSplit && !always || !always && Time.realtimeSinceStartup < _nextMemoryTime) {
            return;
        }

        _nextMemoryTime = always ? 0 : Time.realtimeSinceStartup + MemoryTime;
        try {
            // Both sizes at -1 is how Windows is asked for this
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) {
            Logger.Warn($"Could not give memory back: {e.Message}");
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

        if (Computer.Kind == CoopSystem.Mac) {
            // There, both copies have the same company name, so their preferences could be the same as well
            BlockPreferences();
        }
    }

    /// <summary>
    /// Keep this copy from changing the preferences of player 1, such as the volume and the language.
    /// </summary>
    private static void BlockPreferences() {
        Block(nameof(PlayerPrefs.SetInt), (Action<Action<string, int>, string, int>) ((_, _, _) => { }));
        Block(nameof(PlayerPrefs.SetFloat), (Action<Action<string, float>, string, float>) ((_, _, _) => { }));
        Block(nameof(PlayerPrefs.SetString), (Action<Action<string, string>, string, string>) ((_, _, _) => { }));
        return;

        void Block(string name, Delegate replacement) {
            var method = typeof(PlayerPrefs).GetMethod(name, BindingFlags.Public | BindingFlags.Static);
            PreferenceHooks.Add(new Hook(method, replacement));
        }
    }

    /// <summary>
    /// Give the hidden copy the settings of the other mods, so that both copies play with the same ones.
    /// </summary>
    /// <param name="ownFolder">The folder for saves and settings of the copy that is shown.</param>
    /// <param name="ownCompany">The company name of the copy that is shown.</param>
    /// <param name="company">The company name of the hidden copy.</param>
    /// <returns>The folder for saves and settings of the hidden copy.</returns>
    public static string CopySettings(string ownFolder, string ownCompany, string company) {
        if (Computer.Kind == CoopSystem.Unknown) {
            throw new PlatformNotSupportedException("local co-op is not supported on this system");
        }

        if (Computer.Kind == CoopSystem.Mac) {
            return CopyMacSettings(ownFolder, ownCompany);
        }

        var own = new DirectoryInfo(ownFolder);
        if (own.Parent?.Parent == null || own.Parent.Name != ownCompany || company == ownCompany) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var target = Directory.CreateDirectory(Path.Combine(own.Parent.Parent.FullName, company, own.Name));
        CopyGlobalSettings(own, target);

        if (Computer.Kind == CoopSystem.Linux) {
            CopyLinuxLanguage(own.FullName, target.FullName);
        } else {
            // The game keeps its language in the registry, and waits for somebody to choose one if there is none
            using var ownKey = Registry.CurrentUser.OpenSubKey($@"Software\{ownCompany}\{own.Name}");
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\{company}\{own.Name}");
            key!.SetValue(LanguageSetValue, 1, RegistryValueKind.DWord);
            if (ownKey?.GetValue(LanguageValue) is byte[] language) {
                key.SetValue(LanguageValue, language, RegistryValueKind.Binary);
            }
        }

        return target.FullName;
    }

    private static void CopyGlobalSettings(DirectoryInfo own, DirectoryInfo target) {
        foreach (var old in target.GetFiles("*.GlobalSettings.json")) {
            old.Delete();
        }

        foreach (var file in own.GetFiles("*.GlobalSettings.json")) {
            file.CopyTo(Path.Combine(target.FullName, file.Name), true);
        }
    }

    /// <summary>
    /// Write Unity's Linux prefs XML file for the hidden copy with the language already marked as chosen.
    /// </summary>
    private static void CopyLinuxLanguage(string ownFolder, string targetFolder) {
        var doc = new XmlDocument();
        var root = doc.CreateElement("unity_prefs");
        root.SetAttribute("version_major", "1");
        root.SetAttribute("version_minor", "1");
        doc.AppendChild(root);

        var langSet = doc.CreateElement("pref");
        langSet.SetAttribute("name", LanguageSetName);
        langSet.SetAttribute("type", "int");
        langSet.InnerText = "1";
        root.AppendChild(langSet);

        var copiedLanguage = false;
        var ownPrefs = Path.Combine(ownFolder, "prefs");
        if (File.Exists(ownPrefs)) {
            try {
                var ownDoc = new XmlDocument { XmlResolver = null };
                ownDoc.Load(ownPrefs);
                foreach (XmlNode node in ownDoc.GetElementsByTagName("pref")) {
                    if (node is XmlElement element && element.GetAttribute("name") == LanguageName) {
                        root.AppendChild(doc.ImportNode(element, true));
                        copiedLanguage = true;
                        break;
                    }
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException) {
                Logger.Warn($"Could not read language from {ownPrefs}: {e.Message}");
            }
        }

        if (!copiedLanguage && !string.IsNullOrEmpty(_language)) {
            var lang = doc.CreateElement("pref");
            lang.SetAttribute("name", LanguageName);
            lang.SetAttribute("type", "string");
            lang.InnerText = Convert.ToBase64String(Encoding.UTF8.GetBytes(_language));
            root.AppendChild(lang);
        }

        var settings = new XmlWriterSettings {
            OmitXmlDeclaration = true,
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\n",
            Encoding = new UTF8Encoding(false)
        };
        using var writer = XmlWriter.Create(Path.Combine(targetFolder, "prefs"), settings);
        doc.Save(writer);
    }

    /// <summary>
    /// Copy only *.GlobalSettings.json into player 2's home folder on Mac, and write a minimal language plist inside that same
    /// home folder without touching player 1's Library/Preferences.
    /// </summary>
    private static string CopyMacSettings(string ownFolder, string ownCompany) {
        var homeFolder = PlayerTwoFolder.CurrentHomeFolder;
        if (string.IsNullOrEmpty(homeFolder) ||
            !homeFolder.Replace('\\', '/').Contains($"/{PlayerTwoFolder.FolderName}/")) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var own = new DirectoryInfo(ownFolder);
        var ownPath = Path.GetFullPath(ownFolder).Replace('\\', '/').TrimEnd('/');
        const string appSupportMarker = "/Library/Application Support/";
        var markerIndex = ownPath.LastIndexOf(appSupportMarker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var relativePath = ownPath.Substring(markerIndex + appSupportMarker.Length);
        if (string.IsNullOrEmpty(relativePath) || relativePath.Contains("..")) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var fullHome = Path.GetFullPath(homeFolder).Replace('\\', '/').TrimEnd('/');
        var fullTarget = Path.GetFullPath(Path.Combine(fullHome, "Library", "Application Support", relativePath))
            .Replace('\\', '/').TrimEnd('/');
        if (!fullTarget.StartsWith(fullHome + "/", StringComparison.Ordinal) ||
            fullTarget.Equals(ownPath, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("the folder for settings has an unknown name");
        }

        var target = Directory.CreateDirectory(fullTarget);
        CopyGlobalSettings(own, target);

        // Write a minimal language plist inside our own Home/Library/Preferences so player 1's preferences are never touched
        try {
            var prefsName = relativePath.IndexOf('/') < 0 ? relativePath : $"unity.{ownCompany}.{own.Name}";
            var prefsDir = Path.Combine(fullHome, "Library", "Preferences");
            Directory.CreateDirectory(prefsDir);
            WriteMacLanguagePlist(Path.Combine(prefsDir, prefsName + ".plist"));
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Logger.Warn($"Could not write Mac language preferences for player 2: {e.Message}");
        }

        return target.FullName;
    }

    private static void WriteMacLanguagePlist(string plistPath) {
        var settings = new XmlWriterSettings {
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\n",
            Encoding = new UTF8Encoding(false)
        };
        using var writer = XmlWriter.Create(plistPath, settings);
        writer.WriteStartDocument();
        writer.WriteDocType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null);
        writer.WriteStartElement("plist");
        writer.WriteAttributeString("version", "1.0");
        writer.WriteStartElement("dict");
        writer.WriteElementString("key", LanguageSetName);
        writer.WriteElementString("integer", "1");

        var language = _language;
        if (!string.IsNullOrEmpty(language)) {
            writer.WriteElementString("key", LanguageName);
            writer.WriteElementString("string", language);
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "realpath", SetLastError = true)]
    private static extern IntPtr MacRealPath(byte[] path, byte[] resolvedPath);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr smallest, IntPtr largest);
}
