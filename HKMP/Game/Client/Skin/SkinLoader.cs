using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Class responsible for finding the skins in the Skins folder.
/// </summary>
internal static class SkinLoader {
    /// <summary>
    /// The name of the mod folder within the Hollow Knight installation.
    /// </summary>
    private const string ModFolderName = "HKMP";

    /// <summary>
    /// The name of the skin folder in the HKMP mod folder.
    /// </summary>
    private const string SkinFolderName = "Skins";

    /// <summary>
    /// The name of the Knight texture file.
    /// </summary>
    private const string KnightTextureFileName = "Knight.png";

    /// <summary>
    /// The name of the Sprint texture file.
    /// </summary>
    private const string SprintTextureFileName = "Sprint.png";

    /// <summary>
    /// The name of the file that contains the ID for a skin.
    /// </summary>
    private const string IdFileName = "id.txt";

    /// <summary>
    /// The full path of the HKMP mod folder.
    /// </summary>
    public static string ModFolderPath { get; } = Path.Combine(GetModsFolder(), ModFolderName);

    /// <summary>
    /// The full path of the skin folder.
    /// </summary>
    private static readonly string SkinFolderPath = Path.Combine(ModFolderPath, SkinFolderName);

    /// <summary>
    /// Find all skins in the Skins folder, and give IDs to those that don't have one.
    /// </summary>
    /// <param name="problems">Messages for the player about folders that can't be used.</param>
    /// <returns>The skins in the order of their names.</returns>
    public static List<InstalledSkin> FindSkins(out List<string> problems) {
        problems = [];
        var skins = new List<InstalledSkin>();

        try {
            Directory.CreateDirectory(SkinFolderPath);

            foreach (var path in Directory.GetDirectories(SkinFolderPath)) {
                AddSkins(path, skins, problems);
            }

            if (FindFile(SkinFolderPath, KnightTextureFileName) != null) {
                problems.Add("Put each skin in its own folder inside the Skins folder");
            }
        } catch (Exception e) {
            Logger.Error($"Could not look for skins:\n{e}");
            problems.Add("The Skins folder can't be read");
        }

        AssignIds(skins, problems);

        foreach (var skin in skins) {
            Logger.Info($"Found skin '{skin.Name}' with ID {skin.Id}");
        }

        foreach (var problem in problems) {
            Logger.Warn($"Problem with skins: {problem}");
        }

        return skins.OrderBy(skin => skin.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Open the Skins folder in the file manager of the computer.
    /// </summary>
    public static void OpenFolder() {
        Directory.CreateDirectory(SkinFolderPath);
        Application.OpenURL(new Uri(SkinFolderPath).AbsoluteUri);
    }

    /// <summary>
    /// Add the skins in the given folder. Unpacking a download often leaves the skin one folder deeper, and some downloads
    /// have several skins.
    /// </summary>
    private static void AddSkins(string path, List<InstalledSkin> skins, List<string> problems) {
        var name = Path.GetFileName(path);

        if (TryGetFiles(path, out var files)) {
            skins.Add(new InstalledSkin { Name = name, Files = files });
            return;
        }

        var innerSkins = new List<InstalledSkin>();
        foreach (var innerPath in Directory.GetDirectories(path)) {
            if (TryGetFiles(innerPath, out files)) {
                innerSkins.Add(new InstalledSkin { Name = $"{name} - {Path.GetFileName(innerPath)}", Files = files });
            }
        }

        if (innerSkins.Count == 0) {
            problems.Add($"'{name}' has no Knight.png, so it can't be used");
            return;
        }

        if (innerSkins.Count == 1) {
            innerSkins[0].Name = name;
        }

        skins.AddRange(innerSkins);
    }

    /// <summary>
    /// Get the files of the skin in the given folder.
    /// </summary>
    /// <returns>Whether there is a skin in the folder.</returns>
    private static bool TryGetFiles(string path, out SkinFiles files) {
        var knightPath = FindFile(path, KnightTextureFileName);
        files = knightPath == null ? null : new SkinFiles(knightPath, FindFile(path, SprintTextureFileName));
        return files != null;
    }

    /// <summary>
    /// Find a file in a folder, also if the case of its name is different.
    /// </summary>
    /// <returns>The full path, or null if there is no such file.</returns>
    private static string FindFile(string path, string name) => Directory.GetFiles(path)
        .FirstOrDefault(file => string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Read the IDs of the skins from their folders, and store new ones for skins that have none.
    /// </summary>
    private static void AssignIds(List<InstalledSkin> skins, List<string> problems) {
        var usedIds = new HashSet<byte>(BuiltInSkins.Skins.Select(skin => skin.Id));

        foreach (var skin in skins) {
            // If two skins have the same ID, for example because the download already had one, the second gets a new one
            if (TryReadId(GetIdPath(skin), out var storedId) && usedIds.Add(storedId)) {
                skin.Id = storedId;
            }
        }

        foreach (var skin in skins.Where(skin => skin.Id == 0).ToList()) {
            var newId = Enumerable.Range(1, byte.MaxValue).FirstOrDefault(id => !usedIds.Contains((byte) id));
            if (newId == 0) {
                problems.Add($"'{skin.Name}' can't be used, because there are more than {byte.MaxValue} skins");
                skins.Remove(skin);
                continue;
            }

            skin.Id = (byte) newId;
            usedIds.Add(skin.Id);

            try {
                File.WriteAllText(GetIdPath(skin), newId.ToString());
            } catch (Exception e) {
                Logger.Warn($"Could not store the ID of skin '{skin.Name}': {e.Message}");
            }
        }
    }

    /// <summary>
    /// Get the full path of the file with the ID of the given skin.
    /// </summary>
    private static string GetIdPath(InstalledSkin skin) =>
        Path.Combine(Path.GetDirectoryName(skin.Files.KnightPath)!, IdFileName);

    /// <summary>
    /// Read an ID from a file.
    /// </summary>
    /// <returns>Whether the file exists and has a valid ID, which is not 0.</returns>
    private static bool TryReadId(string path, out byte id) {
        id = 0;
        try {
            return File.Exists(path) && byte.TryParse(File.ReadAllText(path).Trim(), out id) && id != 0;
        } catch (Exception e) {
            Logger.Warn($"Could not read the ID of a skin: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Get the mods folder based on the underlying operating system.
    /// </summary>
    /// <returns>The full path to the mods directory.</returns>
    private static string GetModsFolder() {
        switch (SystemInfo.operatingSystemFamily) {
            case OperatingSystemFamily.MacOSX:
                return Path.GetFullPath($"{Application.dataPath}/Resources/Data/Managed/Mods");
            default:
                return Path.GetFullPath($"{Application.dataPath}/Managed/Mods");
        }
    }
}
