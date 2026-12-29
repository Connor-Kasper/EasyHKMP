// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// The folder that the game of player 2 starts from in local co-op. Nearly all files in it are second names (hard links) of the
/// files of the game, so it needs hardly any space. The difference is the name of the company in the game's own settings (on
/// Windows, Proton and Linux), or a home folder of our own inside this folder (on Mac, so the app bundle stays unchanged and its
/// code signature stays valid). Unity makes the folder for saves and settings (and on Windows the registry key) out of that, so
/// the second copy has its own and never even knows where the saves of the player are, whatever happens to it. The files of Steam
/// are left out, so it can't touch achievements or the Steam cloud either.
/// </summary>
internal class PlayerTwoFolder {
    /// <summary>
    /// The name of the folder, which is inside the folder of the game, because hard links only work on the same drive.
    /// </summary>
    public const string FolderName = "EasyHKMP Player 2";

    /// <summary>
    /// The name of the home folder inside <see cref="Folder"/> used on Mac, so Foundation puts Library/Application Support there.
    /// </summary>
    internal const string HomeFolderName = "Home";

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
    /// The largest folder depth walked when linking a bundle or data folder on Unix, so a cyclic link can't loop forever.
    /// </summary>
    private const int MaxFolderDepth = 32;

    /// <summary>
    /// The error of Windows when a file is there already.
    /// </summary>
    private const int AlreadyExists = 183;

    /// <summary>
    /// Errors from POSIX link() on Linux and Mac: hard links not allowed or blocked by ownership, file already there, and another
    /// drive.
    /// </summary>
    private const int PosixPerm = 1;
    private const int PosixExists = 17;
    private const int PosixCrossDevice = 18;

    /// <summary>
    /// Kinds of files that nobody writes into.
    /// </summary>
    private static readonly string[] FixedKinds = [".dll", ".exe", ".pdb", ".xml", ".png", ".wav", ".ogg", ".bundle"];

    /// <summary>
    /// The Mac home folder of the current second copy, used by <see cref="SecondCopy.CopySettings"/>.
    /// </summary>
    private static volatile string _currentHomeFolder;
    internal static string CurrentHomeFolder => _currentHomeFolder;

    /// <summary>
    /// The folder of the game, and its data folder (or app bundle on Mac).
    /// </summary>
    private readonly string _gameFolder;
    private readonly string _programName;
    private readonly string _dataName;
    private readonly string _appFolder;
    private readonly string _appName;
    private readonly string _sourceProgram;
    private readonly string _homeFolder;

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

    private static bool IsWindowsLike => Computer.Kind is CoopSystem.Windows or CoopSystem.Proton;

    /// <param name="program">The path of the program of the game that is running.</param>
    /// <param name="company">The name of the company of the game that is running.</param>
    public PlayerTwoFolder(string program, string company) {
        if (Computer.Kind == CoopSystem.Unknown) {
            throw new PlatformNotSupportedException("local co-op is not supported on this system");
        }

        var fullProgram = Path.GetFullPath(program);
        _company = company;

        if (Computer.Kind == CoopSystem.Mac) {
            var macOsFolder = Path.GetDirectoryName(fullProgram);
            var contentsFolder = macOsFolder != null ? Path.GetDirectoryName(macOsFolder) : null;
            var appFolder = contentsFolder != null ? Path.GetDirectoryName(contentsFolder) : null;
            var gameFolder = appFolder != null ? Path.GetDirectoryName(appFolder) : null;
            if (string.IsNullOrEmpty(gameFolder) ||
                !string.Equals(Path.GetFileName(macOsFolder), "MacOS", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(contentsFolder), "Contents", StringComparison.OrdinalIgnoreCase) ||
                !appFolder.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException("the game is not inside a Mac app bundle");
            }

            _gameFolder = gameFolder;
            _appFolder = appFolder;
            _appName = Path.GetFileName(appFolder);
            _programName = Path.GetFileName(fullProgram);
            _sourceProgram = fullProgram;

            Folder = Path.Combine(_gameFolder, FolderName);
            _homeFolder = Path.Combine(Folder, HomeFolderName);
            Program = Path.Combine(Folder, _appName, "Contents", "MacOS", _programName);
            Company = company;
            _currentHomeFolder = _homeFolder;
            return;
        }

        _gameFolder = Path.GetDirectoryName(fullProgram);
        _programName = Path.GetFileName(fullProgram);
        _dataName = Path.GetFileNameWithoutExtension(fullProgram) + "_Data";

        Folder = Path.Combine(_gameFolder!, FolderName);
        Program = Path.Combine(Folder, _programName);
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
    /// Get extra environment variables for the second copy. Empty on Windows, Proton and Linux.
    /// </summary>
    public Dictionary<string, string> GetVariables() {
        if (Computer.Kind != CoopSystem.Mac) {
            return new Dictionary<string, string>();
        }

        return new Dictionary<string, string> {
            ["CFFIXED_USER_HOME"] = _homeFolder,
            ["HOME"] = _homeFolder
        };
    }

    /// <summary>
    /// Make the folder. An old one is replaced, because the game or its mods can have changed.
    /// </summary>
    public void Make() {
        if (Computer.Kind == CoopSystem.Unknown) {
            throw new PlatformNotSupportedException("local co-op is not supported on this system");
        }

        if (string.IsNullOrEmpty(_company)) {
            throw new InvalidOperationException("the game has no company name");
        }

        if (Computer.Kind == CoopSystem.Mac) {
            MakeMac();
            return;
        }

        if (!Directory.Exists(Path.Combine(_gameFolder, _dataName))) {
            throw new DirectoryNotFoundException($"the data folder \"{_dataName}\" was not found");
        }

        Remove();

        Directory.CreateDirectory(Folder);
        WriteMarker();

        foreach (var file in Directory.GetFiles(_gameFolder)) {
            // Only what the game needs to start. Whatever else is there could be written to
            var name = Path.GetFileName(file);
            if (IsTopLevelFile(name) && IsWanted(name)) {
                Link(file, Path.Combine(Folder, name));
            }
        }

        var folders = IsWindowsLike
            ? new[] { _dataName, "MonoBleedingEdge", "D3D12" }
            : new[] { _dataName, "MonoBleedingEdge" };
        foreach (var name in folders) {
            var source = Path.Combine(_gameFolder, name);
            if (Directory.Exists(source)) {
                AddFolder(source, Path.Combine(Folder, name), name == _dataName ? "" : null);
            }
        }

        ChangeCompany();
    }

    private void MakeMac() {
        if (!Directory.Exists(_appFolder) || !File.Exists(_sourceProgram)) {
            throw new DirectoryNotFoundException($"the app bundle \"{_appName}\" was not found");
        }

        Remove();

        Directory.CreateDirectory(Folder);
        WriteMarker();

        Directory.CreateDirectory(_homeFolder);
        _currentHomeFolder = _homeFolder;

        // Hard-link the app bundle without changing Info.plist or globalgamemanagers, so its code signature stays valid
        AddFolder(_appFolder, Path.Combine(Folder, _appName), "");
    }

    private void WriteMarker() {
        File.WriteAllText(
            Path.Combine(Folder, MarkerName),
            "Easy HKMP makes this folder for local co-op and removes it again. It is safe to delete.\r\n" +
            "The files in it are the same ones as those of the game, so it takes up hardly any space.\r\n"
        );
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
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    /// <summary>
    /// Add a folder with everything in it.
    /// </summary>
    /// <param name="source">The folder of the game.</param>
    /// <param name="target">The new folder.</param>
    /// <param name="path">The path inside the data folder (or app bundle on Mac) with slashes, or null outside of it.</param>
    /// <param name="depth">How many folders deep this is.</param>
    private void AddFolder(string source, string target, string path, int depth = 0) {
        if (!IsWindowsLike && depth > MaxFolderDepth) {
            throw new IOException($"too many nested folders in {Path.GetFileName(source)}");
        }

        Directory.CreateDirectory(target);

        var modsPath = Computer.Kind == CoopSystem.Mac ? "Contents/Resources/Data/Managed/Mods" : "Managed/Mods";

        foreach (var file in Directory.GetFiles(source)) {
            var name = Path.GetFileName(file);
            if (!IsWanted(name)) {
                continue;
            }

            var targetFile = Path.Combine(target, name);
            var isOwn = Computer.Kind != CoopSystem.Mac && path == "" && IsOwnFile(name);
            var isModFile = path != null && path.StartsWith(modsPath, StringComparison.OrdinalIgnoreCase) &&
                            !IsFixedKind(name) &&
                            new FileInfo(file).Length <= MaxCopySize;
            if (isOwn || isModFile) {
                Copy(file, targetFile);
            } else {
                Link(file, targetFile);
            }
        }

        foreach (var child in Directory.GetDirectories(source)) {
            var name = Path.GetFileName(child);
            if (Computer.Kind == CoopSystem.Mac && !IsWanted(name)) {
                continue;
            }

            AddFolder(
                child, Path.Combine(target, name),
                path == null ? null : path == "" ? name : $"{path}/{name}",
                depth + 1
            );
        }
    }

    /// <summary>
    /// Whether a file directly in the game folder is needed to start the game.
    /// </summary>
    private bool IsTopLevelFile(string name) {
        if (IsWindowsLike) {
            return Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".dll";
        }

        // On Linux, the program itself (e.g. hollow_knight.x86_64) and shared libraries (UnityPlayer.so, .so.N)
        return name == _programName || IsSharedLibrary(name);
    }

    /// <summary>
    /// Whether a file in a mod folder is never written to, so it can stay a hard link.
    /// </summary>
    private static bool IsFixedKind(string name) {
        if (FixedKinds.Contains(Path.GetExtension(name).ToLowerInvariant())) {
            return true;
        }

        return Computer.Kind switch {
            CoopSystem.Linux => IsSharedLibrary(name),
            CoopSystem.Mac => name.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>
    /// Whether a file name is a Linux shared library (.so or versioned .so.N).
    /// </summary>
    private static bool IsSharedLibrary(string name) {
        if (name.EndsWith(".so", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        var index = name.IndexOf(".so.", StringComparison.OrdinalIgnoreCase);
        return index >= 0 && index + 4 < name.Length && char.IsDigit(name[index + 4]);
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
    private static bool IsWanted(string name) {
        if (name.StartsWith("steam_api", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("steam_appid", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("winhttp", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("doorstop", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (IsWindowsLike) {
            return true;
        }

        if (name.StartsWith("libsteam_api", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("libdoorstop", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (Computer.Kind == CoopSystem.Mac &&
            name.StartsWith("CSteamworks", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        return true;
    }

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
        if (!IsWindowsLike && File.Exists(target)) {
            // Never write into a leftover hard link, which would change the original file
            File.Delete(target);
        }

        File.Copy(source, target, true);
        File.SetAttributes(target, FileAttributes.Normal);
    }

    private static void Link(string source, string target) {
        if (IsWindowsLike) {
            if (!CreateHardLink(target, source, IntPtr.Zero)) {
                var error = Marshal.GetLastWin32Error();
                if (error == AlreadyExists && IsSame(source, target)) {
                    // It could not be removed because the game that is running uses it
                    return;
                }

                throw new IOException($"could not link {Path.GetFileName(source)} (error {error})");
            }

            return;
        }

        if (PosixLink(ToUtf8(source), ToUtf8(target)) != 0) {
            var error = Marshal.GetLastWin32Error();
            if (error == PosixExists) {
                if (IsSame(source, target)) {
                    return;
                }

                throw new IOException($"could not link {Path.GetFileName(source)}: file already exists (EEXIST)");
            }

            if (error == PosixCrossDevice) {
                throw new IOException(
                    $"could not link {Path.GetFileName(source)}: files are on different filesystems or mounts (EXDEV)"
                );
            }

            if (error == PosixPerm) {
                throw new IOException(
                    $"could not link {Path.GetFileName(source)}: filesystem does not support hard links or permission was denied (EPERM)"
                );
            }

            throw new IOException($"could not link {Path.GetFileName(source)} (errno {error})");
        }
    }

    private static int PosixLink(byte[] existingPath, byte[] newPath) {
        if (Computer.Kind == CoopSystem.Mac) {
            return MacLink(existingPath, newPath);
        }

        try {
            return LinuxLinkGlibc(existingPath, newPath);
        } catch (DllNotFoundException) {
            return LinuxLinkFallback(existingPath, newPath);
        }
    }

    private static byte[] ToUtf8(string text) {
        var count = Encoding.UTF8.GetByteCount(text);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(text, 0, text.Length, bytes, 0);
        return bytes;
    }

    private static bool IsSame(string source, string target) {
        var first = new FileInfo(source);
        var second = new FileInfo(target);
        return first.Length == second.Length && first.LastWriteTimeUtc == second.LastWriteTimeUtc;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr security);

    [DllImport("libc.so.6", EntryPoint = "link", SetLastError = true)]
    private static extern int LinuxLinkGlibc(byte[] existingPath, byte[] newPath);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinuxLinkFallback(byte[] existingPath, byte[] newPath);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "link", SetLastError = true)]
    private static extern int MacLink(byte[] existingPath, byte[] newPath);
}
