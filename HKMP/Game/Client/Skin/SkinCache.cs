// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.Linq;
using Hkmp.Game.SkinSharing;
using Hkmp.Logging;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Keeps the skins of other players on this computer, so they have to be sent only once. These are not in the Skins folder,
/// because the player didn't choose them.
/// </summary>
internal static class SkinCache {
    /// <summary>
    /// The largest size of all files together in bytes. The skins that were not used for the longest time are removed.
    /// </summary>
    private const long MaxTotalSize = 400 * 1024 * 1024;

    /// <summary>
    /// The full path of the folder, or null if the mod folder could not be determined.
    /// </summary>
    private static readonly string FolderPath = SkinLoader.ModFolderPath == null
        ? null
        : Path.Combine(SkinLoader.ModFolderPath, "SkinCache");

    /// <summary>
    /// Object to lock asynchronous accesses to the files.
    /// </summary>
    private static readonly object Lock = new();

    /// <summary>
    /// Get the files of the skin with the given hash. Reads and checks them, so it should not be called on the main thread.
    /// </summary>
    /// <returns>The files, or null if the skin is not here or damaged.</returns>
    public static SkinFiles Get(string hash) {
        if (FolderPath == null) {
            return null;
        }

        var (knightPath, sprintPath, spellsHashPath) = GetPaths(hash);

        lock (Lock) {
            try {
                if (!File.Exists(knightPath)) {
                    return null;
                }

                var files = new SkinFiles(knightPath, File.Exists(sprintPath) ? sprintPath : null) {
                    SpellsHash = File.Exists(spellsHashPath) ? File.ReadAllText(spellsHashPath) : null
                };
                if ((files.SpellsHash == null || SkinHash.IsValid(files.SpellsHash)) &&
                    SkinManager.ReadPackage(files, out _)?.Hash == hash) {
                    File.SetLastWriteTimeUtc(knightPath, DateTime.UtcNow);
                    FindSpells(hash, files);
                    return files;
                }

                Logger.Warn($"The stored files of a skin are damaged: {hash}");
                Remove(hash);
            } catch (Exception e) {
                Logger.Warn($"Could not read a stored skin: {e.Message}");
            }

            return null;
        }
    }

    /// <summary>
    /// Store a skin that was received and checked.
    /// </summary>
    /// <returns>The files, or null if they can't be stored.</returns>
    public static SkinFiles Store(SkinPackage package) {
        if (FolderPath == null) {
            return null;
        }

        var (knightPath, sprintPath, spellsHashPath) = GetPaths(package.Hash);

        lock (Lock) {
            try {
                Directory.CreateDirectory(FolderPath);
                Remove(package.Hash);

                // The knight file goes last, because the skin counts as stored when it exists
                if (package.Sprint != null) {
                    File.WriteAllBytes(sprintPath, package.Sprint);
                }

                if (package.SpellsHash != null) {
                    File.WriteAllText(spellsHashPath, package.SpellsHash);
                }

                File.WriteAllBytes(knightPath, package.Knight);
                RemoveOldest(package.Hash);

                return new SkinFiles(knightPath, package.Sprint == null ? null : sprintPath) {
                    SpellsHash = package.SpellsHash
                };
            } catch (Exception e) {
                Logger.Warn($"Could not store a skin: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Store the spells of a stored skin that were received and checked.
    /// </summary>
    /// <returns>The full paths of the files, or null if they can't be stored.</returns>
    public static string[] StoreSpells(string hash, SkinSpells spells) {
        if (FolderPath == null) {
            return null;
        }

        var paths = GetSpellPaths(hash);

        lock (Lock) {
            try {
                Directory.CreateDirectory(FolderPath);
                for (var i = 0; i < paths.Length; i++) {
                    if (spells.Images[i] == null) {
                        paths[i] = null;
                    } else {
                        File.WriteAllBytes(paths[i], spells.Images[i]);
                    }
                }

                RemoveOldest(hash);
                return paths;
            } catch (Exception e) {
                Logger.Warn($"Could not store the spells of a skin: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Look for the spells of a stored skin. If they are not here or damaged, they are received again.
    /// </summary>
    private static void FindSpells(string hash, SkinFiles files) {
        if (files.SpellsHash == null) {
            return;
        }

        var paths = GetSpellPaths(hash).Select(path => File.Exists(path) ? path : null).ToArray();
        if (SkinManager.ReadSpells(paths, out _)?.Hash == files.SpellsHash) {
            files.SpellPaths = paths;
        }
    }

    /// <summary>
    /// Remove skins until the rest is small enough.
    /// </summary>
    /// <param name="keptHash">The hash of the skin that is not removed.</param>
    private static void RemoveOldest(string keptHash) {
        var files = new DirectoryInfo(FolderPath).GetFiles("*.png");
        var totalSize = files.Sum(file => file.Length);

        foreach (var skin in files
                     .GroupBy(file => file.Name.Split('.')[0])
                     .Where(skin => skin.Key != keptHash && SkinHash.IsValid(skin.Key))
                     .OrderBy(skin => skin.Max(file => file.LastWriteTimeUtc))
                ) {
            if (totalSize <= MaxTotalSize) {
                return;
            }

            totalSize -= skin.Sum(file => file.Length);
            Remove(skin.Key);
        }
    }

    /// <summary>
    /// Remove the files of a skin.
    /// </summary>
    private static void Remove(string hash) {
        var (knightPath, sprintPath, spellsHashPath) = GetPaths(hash);
        File.Delete(knightPath);
        File.Delete(sprintPath);
        File.Delete(spellsHashPath);
        foreach (var path in GetSpellPaths(hash)) {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Get the full paths of the files of a skin. The names only have the hash, so nothing that another player sent can
    /// lead outside the folder.
    /// </summary>
    private static (string KnightPath, string SprintPath, string SpellsHashPath) GetPaths(string hash) {
        if (!SkinHash.IsValid(hash)) {
            throw new ArgumentException("Not a hash", nameof(hash));
        }

        var path = Path.Combine(FolderPath, hash);
        return ($"{path}.knight.png", $"{path}.sprint.png", $"{path}.spells.txt");
    }

    /// <summary>
    /// Get the full paths of the textures for spells of a skin with a valid hash.
    /// </summary>
    private static string[] GetSpellPaths(string hash) =>
        SkinSpells.FileNames.Select(name => Path.Combine(FolderPath, $"{hash}.{name.ToLowerInvariant()}")).ToArray();
}
