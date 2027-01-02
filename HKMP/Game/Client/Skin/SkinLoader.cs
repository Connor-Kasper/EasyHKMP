// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Hkmp.Game.SkinSharing;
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
    /// The name of the texture file for the knight that arrives in a dream. Only the player with the skin sees it, so it is
    /// not sent to others.
    /// </summary>
    private const string ArrivalTextureFileName = "DreamArrival.png";

    /// <summary>
    /// The name of the file that contains the ID for a skin.
    /// </summary>
    private const string IdFileName = "id.txt";

    /// <summary>
    /// The largest size in bytes of an image in a zip file. The images of skins are much smaller.
    /// </summary>
    private const int MaxImageSize = 128 * 1024 * 1024;

    /// <summary>
    /// The most skins that are taken from one zip file.
    /// </summary>
    private const int MaxSkinsPerArchive = 100;

    /// <summary>
    /// The full path of the HKMP mod folder, or null if it could not be determined.
    /// </summary>
    public static string ModFolderPath { get; } = GetModFolderPath();

    /// <summary>
    /// The full path of the skin folder, or null if it could not be determined.
    /// </summary>
    private static readonly string SkinFolderPath = ModFolderPath == null ? null : Path.Combine(ModFolderPath, SkinFolderName);

    /// <summary>
    /// Find all skins in the Skins folder, and give IDs to those that don't have one.
    /// </summary>
    /// <param name="problems">Messages for the player about folders that can't be used.</param>
    /// <returns>The skins in the order of their names.</returns>
    public static List<InstalledSkin> FindSkins(out List<string> problems) {
        problems = [];
        var skins = new List<InstalledSkin>();

        if (SkinFolderPath == null) {
            Logger.Warn("Could not determine the Skins folder path");
            problems.Add("The Skins folder can't be found");
            return skins;
        }

        try {
            Directory.CreateDirectory(SkinFolderPath);
            ImportArchives(problems);

            foreach (var path in Directory.GetDirectories(SkinFolderPath)) {
                try {
                    AddSkins(path, skins, problems);
                } catch (Exception e) {
                    Logger.Warn($"Could not read skin folder '{path}': {e.Message}");
                    problems.Add($"'{Path.GetFileName(path)}' can't be read");
                }
            }

            if (FindFile(SkinFolderPath, KnightTextureFileName) != null) {
                problems.Add("Put each skin in its own folder inside the Skins folder");
            }
        } catch (Exception e) {
            Logger.Error($"Could not look for skins:\n{e}");
            problems.Add("The Skins folder can't be read");
        }

        try {
            AssignIds(skins, problems);
        } catch (Exception e) {
            Logger.Error($"Could not assign skin IDs:\n{e}");
            skins.Clear();
            problems.Add("Skins could not be loaded");
        }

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
        if (SkinFolderPath == null) {
            Logger.Warn("Could not open the Skins folder because its path is unknown");
            return;
        }

        try {
            Directory.CreateDirectory(SkinFolderPath);
            Application.OpenURL(new Uri(SkinFolderPath).AbsoluteUri);
        } catch (Exception e) {
            Logger.Warn($"Could not open the Skins folder: {e.Message}");
        }
    }

    /// <summary>
    /// Unpack the zip files in the Skins folder, so players can put a download in there as it is.
    /// </summary>
    private static void ImportArchives(List<string> problems) {
        foreach (var path in Directory.GetFiles(SkinFolderPath)) {
            var fileName = Path.GetFileName(path);
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var folder = Path.Combine(SkinFolderPath, Path.GetFileNameWithoutExtension(path).Trim().TrimEnd('.'));

            // It was already unpacked
            if (Directory.Exists(folder)) {
                continue;
            }

            if (extension is ".rar" or ".7z") {
                problems.Add($"Unpack '{fileName}' first, only zip files are unpacked here");
            } else if (extension == ".zip") {
                try {
                    if (ImportArchive(path, folder)) {
                        Logger.Info($"Unpacked the skins in '{fileName}'");
                    } else {
                        problems.Add($"'{fileName}' has no Knight.png, so it can't be used");
                    }
                } catch (Exception e) {
                    Logger.Warn($"Could not unpack '{fileName}':\n{e}");
                    problems.Add($"'{fileName}' can't be unpacked");
                }
            }
        }
    }

    /// <summary>
    /// Copy the images of the skins in a zip file to a new folder. All other files are ignored.
    /// </summary>
    /// <returns>Whether there was a skin.</returns>
    private static bool ImportArchive(string path, string folder) {
        using var archive = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read);
        var images = archive.Entries
            .Select(entry => (Entry: entry, Path: entry.FullName.Replace('\\', '/')))
            .Select(image => (
                image.Entry,
                Folder: image.Path.Substring(0, image.Path.LastIndexOf('/') + 1).TrimEnd('/'),
                Name: image.Path.Substring(image.Path.LastIndexOf('/') + 1)
            ))
            .ToList();

        var knights = images.Where(image => IsNamed(image.Name, KnightTextureFileName)).Take(MaxSkinsPerArchive).ToList();
        if (knights.Count == 0) {
            return false;
        }

        // The folder only gets its name once it is complete
        var newFolder = folder + ".new";
        if (Directory.Exists(newFolder)) {
            Directory.Delete(newFolder, true);
        }

        try {
            foreach (var knight in knights) {
                var skinFolder = newFolder;
                if (knights.Count > 1) {
                    var name = GetFolderName(knight.Folder.Substring(knight.Folder.LastIndexOf('/') + 1));
                    skinFolder = Path.Combine(newFolder, name);
                    for (var i = 2; Directory.Exists(skinFolder); i++) {
                        skinFolder = Path.Combine(newFolder, $"{name} {i}");
                    }
                }

                Directory.CreateDirectory(skinFolder);
                Extract(knight.Entry, Path.Combine(skinFolder, KnightTextureFileName));

                foreach (var name in new[] { SprintTextureFileName, ArrivalTextureFileName }
                             .Concat(SkinSpells.FileNames).Concat(HudSkin.FileNames)) {
                    var entry = images
                        .FirstOrDefault(image => image.Folder == knight.Folder && IsNamed(image.Name, name))
                        .Entry;
                    if (entry != null) {
                        Extract(entry, Path.Combine(skinFolder, name));
                    }
                }
            }

            Directory.Move(newFolder, folder);
        } catch {
            try {
                if (Directory.Exists(newFolder)) {
                    Directory.Delete(newFolder, true);
                }
            } catch (Exception) {
                // Keep the original archive error
            }

            throw;
        }

        return true;
    }

    /// <summary>
    /// Get a name for a folder from a name in a zip file, which can have any characters.
    /// </summary>
    private static string GetFolderName(string name) {
        var characters = name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character);
        var result = new string(characters.ToArray()).Trim().Trim('.');
        return result.Length == 0 ? "Skin" : result;
    }

    /// <summary>
    /// Write a file of a zip file to the given path.
    /// </summary>
    private static void Extract(ZipArchiveEntry entry, string path) {
        using var input = entry.Open();
        using var output = File.Create(path);

        // The size that the zip file states can be wrong
        var buffer = new byte[81920];
        var size = 0L;
        for (int count; (count = input.Read(buffer, 0, buffer.Length)) > 0;) {
            size += count;
            if (size > MaxImageSize) {
                throw new InvalidDataException($"{entry.Name} is too large");
            }

            output.Write(buffer, 0, count);
        }
    }

    private static bool IsNamed(string fileName, string name) =>
        string.Equals(fileName, name, StringComparison.OrdinalIgnoreCase);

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
        files = null;
        var knightPath = FindFile(path, KnightTextureFileName);
        if (knightPath == null) {
            return false;
        }

        var spellPaths = SkinSpells.FileNames.Select(name => FindFile(path, name)).ToArray();
        files = new SkinFiles(
            knightPath, FindFile(path, SprintTextureFileName), spellPaths.All(spell => spell == null) ? null : spellPaths
        );
        return true;
    }

    /// <summary>
    /// Find the texture for the knight that arrives in a dream.
    /// </summary>
    /// <param name="files">The files of a skin that is not built in.</param>
    /// <returns>The full path, or null if the skin has none.</returns>
    public static string FindArrivalTexture(SkinFiles files) =>
        FindFile(Path.GetDirectoryName(files.KnightPath)!, ArrivalTextureFileName);

    /// <summary>
    /// Find the textures for the health and soul in the corner.
    /// </summary>
    /// <param name="files">The files of a skin that is not built in.</param>
    /// <returns>The full paths in the order of the names, with null for those that the skin does not have.</returns>
    public static string[] FindHudTextures(SkinFiles files) {
        var folder = Path.GetDirectoryName(files.KnightPath)!;
        return HudSkin.FileNames.Select(name => FindFile(folder, name)).ToArray();
    }

    /// <summary>
    /// Find a file in a folder, also if the case of its name is different.
    /// </summary>
    /// <returns>The full path, or null if there is no such file.</returns>
    private static string FindFile(string path, string name) => Directory.GetFiles(path)
        .FirstOrDefault(file => IsNamed(Path.GetFileName(file), name));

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
    /// Get the HKMP mod folder path, or null if it cannot be determined.
    /// </summary>
    private static string GetModFolderPath() {
        try {
            return Path.Combine(GetModsFolder(), ModFolderName);
        } catch (Exception e) {
            Logger.Warn($"Could not determine HKMP mod folder path: {e.Message}");
            return null;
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
