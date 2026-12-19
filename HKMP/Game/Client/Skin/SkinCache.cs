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
    /// The full path of the folder.
    /// </summary>
    private static readonly string FolderPath = Path.Combine(SkinLoader.ModFolderPath, "SkinCache");

    /// <summary>
    /// Object to lock asynchronous accesses to the files.
    /// </summary>
    private static readonly object Lock = new();

    /// <summary>
    /// Get the files of the skin with the given hash. Reads and checks them, so it should not be called on the main thread.
    /// </summary>
    /// <returns>The files, or null if the skin is not here or damaged.</returns>
    public static SkinFiles Get(string hash) {
        var (knightPath, sprintPath) = GetPaths(hash);

        lock (Lock) {
            try {
                if (!File.Exists(knightPath)) {
                    return null;
                }

                var files = new SkinFiles(knightPath, File.Exists(sprintPath) ? sprintPath : null);
                if (SkinManager.ReadPackage(files, out _)?.Hash == hash) {
                    File.SetLastWriteTimeUtc(knightPath, DateTime.UtcNow);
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
        var (knightPath, sprintPath) = GetPaths(package.Hash);

        lock (Lock) {
            try {
                Directory.CreateDirectory(FolderPath);
                Remove(package.Hash);

                // The knight file goes last, because the skin counts as stored when it exists
                if (package.Sprint != null) {
                    File.WriteAllBytes(sprintPath, package.Sprint);
                }

                File.WriteAllBytes(knightPath, package.Knight);
                RemoveOldest(package.Hash);

                return new SkinFiles(knightPath, package.Sprint == null ? null : sprintPath);
            } catch (Exception e) {
                Logger.Warn($"Could not store a skin: {e.Message}");
                return null;
            }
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
        var (knightPath, sprintPath) = GetPaths(hash);
        File.Delete(knightPath);
        File.Delete(sprintPath);
    }

    /// <summary>
    /// Get the full paths of the files of a skin. The names only have the hash, so nothing that another player sent can
    /// lead outside the folder.
    /// </summary>
    private static (string KnightPath, string SprintPath) GetPaths(string hash) {
        if (!SkinHash.IsValid(hash)) {
            throw new ArgumentException("Not a hash", nameof(hash));
        }

        return (Path.Combine(FolderPath, $"{hash}.knight.png"), Path.Combine(FolderPath, $"{hash}.sprint.png"));
    }
}
