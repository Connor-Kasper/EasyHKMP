// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// The folder that the game of player 2 starts from in local co-op. Nearly all files in it are second names (hard links) of the
/// files of the game, so it needs hardly any space. The difference is the name of the company in the game's own settings. Windows
/// and Unity make the folder for saves and the registry key for settings out of that name, so the second copy has its own and
/// never even knows where the saves of the player are, whatever happens to it. The files of Steam are left out, so it can't
/// touch achievements or the Steam cloud either.
/// </summary>
internal class PlayerTwoFolder {
    /// <summary>
    /// The name of the folder, which is inside the folder of the game, because hard links only work on the same drive.
    /// </summary>
    public const string FolderName = "EasyHKMP Player 2";

    /// <summary>
    /// The start of the company name of the second copy. It has to be as long as the original one.
    /// </summary>
    private const string CompanyStart = "Easy HKMP 2";

    /// <summary>
    /// The file that shows that a folder was made by us, so that we never delete anything else.
    /// </summary>
    private const string MarkerName = "made by EasyHKMP.txt";

    /// <summary>
    /// The largest size of other files of mods that are copied. Mods can write into their own files, which would also change the
    /// original if it was a hard link.
    /// </summary>
    private const long MaxCopySize = 4 * 1024 * 1024;

    /// <summary>
    /// The error of Windows when a file is there already.
    /// </summary>
    private const int AlreadyExists = 183;

    /// <summary>
    /// Kinds of files that nobody writes into.
    /// </summary>
    private static readonly string[] FixedKinds = [".dll", ".exe", ".pdb", ".xml", ".png", ".wav", ".ogg", ".bundle"];

    /// <summary>
    /// The folder of the game, and its data folder.
    /// </summary>
    private readonly string _gameFolder;
    private readonly string _dataName;

    private readonly string _company;

    /// <summary>
    /// The folder of the second copy.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// The program of the second copy.
    /// </summary>
    public string Program { get; }

    /// <summary>
    /// The name of the company of the second copy.
    /// </summary>
    public string Company { get; }

    /// <param name="program">The path of the program of the game that is running.</param>
    /// <param name="company">The name of the company of the game that is running.</param>
    public PlayerTwoFolder(string program, string company) {
        _gameFolder = Path.GetDirectoryName(Path.GetFullPath(program));
        _dataName = Path.GetFileNameWithoutExtension(program) + "_Data";
        _company = company;

        Folder = Path.Combine(_gameFolder!, FolderName);
        Program = Path.Combine(Folder, Path.GetFileName(program));
        Company = GetCompany(company);
    }

    /// <summary>
    /// Get the company name for the second copy, which is as long as the original one and never the same.
    /// </summary>
    public static string GetCompany(string company) {
        var name = CompanyStart.PadRight(company.Length, '_').Substring(0, company.Length);
        return name != company ? name : new string('2', company.Length);
    }

    /// <summary>
    /// Make the folder. An old one is replaced, because the game or its mods can have changed.
    /// </summary>
    public void Make() {
        if (string.IsNullOrEmpty(_company)) {
            throw new InvalidOperationException("the game has no company name");
        }

        Remove();

        Directory.CreateDirectory(Folder);
        File.WriteAllText(
            Path.Combine(Folder, MarkerName),
            "Easy HKMP makes this folder for local co-op and removes it again. It is safe to delete.\r\n" +
            "The files in it are the same ones as those of the game, so it takes up hardly any space.\r\n"
        );

        foreach (var file in Directory.GetFiles(_gameFolder)) {
            // Only what the game needs to start. Whatever else is there could be written to
            if (Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".dll" && IsWanted(Path.GetFileName(file))) {
                Link(file, Path.Combine(Folder, Path.GetFileName(file)));
            }
        }

        foreach (var name in new[] { _dataName, "MonoBleedingEdge", "D3D12" }) {
            var source = Path.Combine(_gameFolder, name);
            if (Directory.Exists(source)) {
                AddFolder(source, Path.Combine(Folder, name), name == _dataName ? "" : null);
            }
        }

        ChangeCompany();
    }

    /// <summary>
    /// Remove the folder. Files that are still in use stay and are removed the next time.
    /// </summary>
    /// <returns>Whether nothing is left of it.</returns>
    public bool Remove() {
        if (!Directory.Exists(Folder)) {
            return true;
        }

        var isEmpty = Directory.GetFileSystemEntries(Folder).Length == 0;
        if (!isEmpty && !File.Exists(Path.Combine(Folder, MarkerName))) {
            throw new IOException($"the folder \"{FolderName}\" is not from Easy HKMP");
        }

        // Deleting a hard link only removes that name, the file of the game stays
        return RemoveFolder(Folder, true);
    }

    private static bool RemoveFolder(string folder, bool isRoot = false) {
        var isGone = true;
        foreach (var child in Directory.GetDirectories(folder)) {
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) {
                // We make no links to folders. Never go into one, because what is in there belongs to somebody else
                isGone = false;
                continue;
            }

            isGone &= RemoveFolder(child);
        }

        // The marker is last, because without it we would not touch the folder anymore
        foreach (var file in Directory.GetFiles(folder).OrderBy(f => isRoot && Path.GetFileName(f) == MarkerName)) {
            if (isRoot && !isGone && Path.GetFileName(file) == MarkerName) {
                continue;
            }

            try {
                File.Delete(file);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                isGone = false;
            }
        }

        if (!isGone) {
            return false;
        }

        try {
            Directory.Delete(folder, false);
            return true;
        } catch (IOException) {
            return false;
        }
    }

    /// <summary>
    /// Add a folder with everything in it.
    /// </summary>
    /// <param name="source">The folder of the game.</param>
    /// <param name="target">The new folder.</param>
    /// <param name="path">The path inside the data folder with slashes, or null outside of it.</param>
    private void AddFolder(string source, string target, string path) {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source)) {
            var name = Path.GetFileName(file);
            if (!IsWanted(name)) {
                continue;
            }

            var targetFile = Path.Combine(target, name);
            var isOwn = path == "" && IsOwnFile(name);
            var isModFile = path != null && path.StartsWith("Managed/Mods", StringComparison.OrdinalIgnoreCase) &&
                            !FixedKinds.Contains(Path.GetExtension(name).ToLowerInvariant()) &&
                            new FileInfo(file).Length <= MaxCopySize;
            if (isOwn || isModFile) {
                Copy(file, targetFile);
            } else {
                Link(file, targetFile);
            }
        }

        foreach (var child in Directory.GetDirectories(source)) {
            var name = Path.GetFileName(child);
            AddFolder(child, Path.Combine(target, name), path == null ? null : path == "" ? name : $"{path}/{name}");
        }
    }

    /// <summary>
    /// Whether a file in the data folder is different for the second copy.
    /// </summary>
    private static bool IsOwnFile(string name) =>
        name.Equals("globalgamemanagers", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("app.info", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("boot.config", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Config.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the second copy needs a file. It gets nothing of Steam, and no tools that load themselves into the game.
    /// </summary>
    private static bool IsWanted(string name) =>
        !name.StartsWith("steam_api", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("steam_appid", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("winhttp", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("doorstop", StringComparison.OrdinalIgnoreCase);

    private void ChangeCompany() {
        var data = Path.Combine(Folder, _dataName);

        var managers = Path.Combine(data, "globalgamemanagers");
        var content = File.ReadAllBytes(managers);
        if (!Replace(content, _company, Company)) {
            throw new InvalidDataException("the company name is not in the settings of the game");
        }

        File.WriteAllBytes(managers, content);

        var info = Path.Combine(data, "app.info");
        if (File.Exists(info)) {
            var lines = File.ReadAllText(info).Split('\n');
            lines[0] = Company + (lines[0].EndsWith("\r") ? "\r" : "");
            File.WriteAllText(info, string.Join("\n", lines));
        }

        // The game can be set to only run once
        var boot = Path.Combine(data, "boot.config");
        if (File.Exists(boot)) {
            File.WriteAllLines(boot, File.ReadAllLines(boot).Where(line => !line.StartsWith("single-instance")).ToArray());
        }
    }

    /// <summary>
    /// Replace a text in a file of Unity with one of the same length. Unity writes the length in front of it.
    /// </summary>
    /// <returns>Whether the text was there.</returns>
    internal static bool Replace(byte[] content, string oldText, string newText) {
        var search = BitConverter.GetBytes(oldText.Length).Concat(Encoding.UTF8.GetBytes(oldText)).ToArray();
        var replacement = Encoding.UTF8.GetBytes(newText);
        if (search.Length != replacement.Length + 4) {
            throw new ArgumentException("the names are not equally long");
        }

        var isFound = false;
        for (var i = 0; i <= content.Length - search.Length; i++) {
            var length = 0;
            while (length < search.Length && content[i + length] == search[length]) {
                length++;
            }

            if (length == search.Length) {
                Buffer.BlockCopy(replacement, 0, content, i + 4, replacement.Length);
                isFound = true;
            }
        }

        return isFound;
    }

    private static void Copy(string source, string target) {
        File.Copy(source, target, true);
        File.SetAttributes(target, FileAttributes.Normal);
    }

    private static void Link(string source, string target) {
        if (!CreateHardLink(target, source, IntPtr.Zero)) {
            var error = Marshal.GetLastWin32Error();
            if (error == AlreadyExists && IsSame(source, target)) {
                // It could not be removed because the game that is running uses it
                return;
            }

            throw new IOException($"could not link {Path.GetFileName(source)} (error {error})");
        }
    }

    private static bool IsSame(string source, string target) {
        var first = new FileInfo(source);
        var second = new FileInfo(target);
        return first.Length == second.Length && first.LastWriteTimeUtc == second.LastWriteTimeUtc;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr security);
}
