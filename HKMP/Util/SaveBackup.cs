// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Hkmp.Networking.Steam;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Util;

/// <summary>
/// Keeps copies of a save file from before it was played with this mod, because friends can change a lot in it.
/// </summary>
internal static class SaveBackup {
    /// <summary>
    /// The name of the folder next to the save files.
    /// </summary>
    private const string FolderName = "EasyHKMP Backups";

    /// <summary>
    /// How many copies to keep for each save slot.
    /// </summary>
    private const int MaxCopies = 10;

    /// <summary>
    /// The format of the names of the copies.
    /// </summary>
    private const string NameFormat = "yyyy-MM-dd HH.mm.ss";

    /// <summary>
    /// Copy the files of a save slot, unless the newest copy is the same.
    /// </summary>
    /// <param name="slot">The number of the slot that was just loaded.</param>
    public static void Make(int slot) {
        try {
            // The path can only be asked for on the main thread
            var saves = Application.persistentDataPath;
            if (SteamP2P.IsMissing) {
                // The game from the Microsoft Store does not keep its saves as files, so it has to read them for us
                Platform.Current.ReadSaveSlot(slot, content => {
                    if (content is { Length: > 0 }) {
                        CopyInBackground(saves, slot, content);
                    }
                });
            } else {
                CopyInBackground(saves, slot, null);
            }
        } catch (Exception e) {
            Logger.Warn($"Could not start a copy of save slot {slot}: {e.Message}");
        }
    }

    private static void CopyInBackground(string saves, int slot, byte[] content) => Task.Run(() => {
        try {
            Copy(saves, slot, content);
        } catch (Exception e) {
            Logger.Warn($"Could not make a copy of save slot {slot}: {e.Message}");
        }
    });

    /// <summary>
    /// Copy the files of a save slot, unless the newest copy is the same.
    /// </summary>
    /// <param name="saves">The folder of the saves.</param>
    /// <param name="slot">The number of the slot.</param>
    /// <param name="content">The save file if the game read it for us, or null to copy it from the folder.</param>
    private static void Copy(string saves, int slot, byte[] content) {
        var main = new FileInfo(Path.Combine(saves, $"user{slot}.dat"));
        if (content == null && !main.Exists) {
            return;
        }

        var root = Directory.CreateDirectory(Path.Combine(saves, FolderName, $"Slot {slot}"));

        // The names start with the date, so they are in order
        var copies = root.GetDirectories()
            .Where(copy => DateTime.TryParseExact(
                copy.Name, NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _
            ))
            .OrderBy(copy => copy.Name, StringComparer.Ordinal)
            .ToList();
        var newest = copies.Count == 0 ? null : new FileInfo(Path.Combine(copies.Last().FullName, main.Name));
        // Copying does not keep the exact time on every system
        if (newest is { Exists: true } && (content != null
                ? newest.Length == content.Length && File.ReadAllBytes(newest.FullName).SequenceEqual(content)
                : newest.Length == main.Length &&
                  (newest.LastWriteTimeUtc - main.LastWriteTimeUtc).Duration() < TimeSpan.FromSeconds(1))) {
            return;
        }

        var folder = root.CreateSubdirectory(DateTime.Now.ToString(NameFormat, CultureInfo.InvariantCulture));
        if (content != null) {
            File.WriteAllBytes(Path.Combine(folder.FullName, main.Name), content);
        }

        foreach (var name in new[] { main.Name, $"user{slot}.modded.json" }) {
            var file = Path.Combine(saves, name);
            if (File.Exists(file) && (content == null || name != main.Name)) {
                File.Copy(file, Path.Combine(folder.FullName, name), true);
            }
        }

        // The very first copy always stays
        foreach (var old in copies.Skip(1).Take(copies.Count + 1 - MaxCopies)) {
            old.Delete(true);
        }

        Logger.Info($"Made a copy of save slot {slot}");
    }
}
