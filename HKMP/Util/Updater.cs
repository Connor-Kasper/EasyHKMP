// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Util;

/// <summary>
/// Looks for a newer version of the mod on GitHub, and installs it when the player asks for it. The game has to be
/// restarted afterwards.
/// </summary>
internal static class Updater {
    /// <summary>
    /// The page where players can download the mod themselves.
    /// </summary>
    public const string DownloadPage = "https://github.com/Connor-Kasper/EasyHKMP/releases/latest";

    /// <summary>
    /// The first version that can update itself.
    /// </summary>
    public const string FirstVersion = "3.0.0-easy2";

    private const string LatestReleaseUrl =
        "https://api.github.com/repos/Connor-Kasper/EasyHKMP/releases/latest";

    private const string DownloadUrlStart = "https://github.com/Connor-Kasper/EasyHKMP/releases/download/";
    private const string AssetName = "EasyHKMP.zip";

    /// <summary>
    /// The folder in the zip file with the files of the mod for this version of the game.
    /// </summary>
#if GAME_12620
    private const string ModFolder = "files/HKMP-1.5.12620/";
#else
    private const string ModFolder = "files/HKMP/";
#endif

    private const string OldExtension = ".old";
    private const string NewExtension = ".new";

    private static readonly string[] AllowedExtensions = [".dll", ".txt", ".md"];

    /// <summary>
    /// The newer version that can be installed, or null if there is none.
    /// </summary>
    public static string AvailableVersion { get; private set; }

    private static string _downloadUrl;
    private static string _downloadHash;

    /// <summary>
    /// Whether the given version is newer than the other one. Versions that are not from Easy HKMP are never newer.
    /// </summary>
    public static bool IsNewer(string version, string otherVersion) {
        var numbers = Parse(version);
        var otherNumbers = Parse(otherVersion);
        if (numbers == null || otherNumbers == null) {
            return false;
        }

        for (var i = 0; i < numbers.Length; i++) {
            if (numbers[i] != otherNumbers[i]) {
                return numbers[i] > otherNumbers[i];
            }
        }

        return false;
    }

    private static int[] Parse(string version) {
        var match = Regex.Match(version ?? "", @"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})-easy(\d{1,6})$");
        return match.Success
            ? match.Groups.Cast<Group>().Skip(1).Select(group => int.Parse(group.Value)).ToArray()
            : null;
    }

    /// <summary>
    /// Look for a newer version. Problems are only logged, because playing works without this.
    /// </summary>
    /// <param name="onAvailable">Called when there is a newer version.</param>
    public static IEnumerator Check(Action onAvailable) {
        using var request = UnityWebRequest.Get(LatestReleaseUrl);
        request.SetRequestHeader("Accept", "application/vnd.github+json");
        request.timeout = 15;
        yield return request.SendWebRequest();

        if (!string.IsNullOrEmpty(request.error)) {
            Logger.Info($"Could not look for updates: {request.error}");
            yield break;
        }

        try {
            var release = JObject.Parse(request.downloadHandler.text);
            var version = ((string) release["tag_name"])?.TrimStart('v');
            var asset = release["assets"]?.FirstOrDefault(entry => (string) entry["name"] == AssetName);
            var url = (string) asset?["browser_download_url"];
            var digest = (string) asset?["digest"];

            if (!IsNewer(version, Version.String)) {
                Logger.Info("This is the newest version");
                yield break;
            }

            if (url == null || !url.StartsWith(DownloadUrlStart, StringComparison.Ordinal) ||
                digest == null || !Regex.IsMatch(digest, "^sha256:[0-9a-f]{64}$")) {
                Logger.Warn($"Version {version} is available, but it cannot be installed from here");
                yield break;
            }

            _downloadUrl = url;
            _downloadHash = digest.Substring("sha256:".Length);
            AvailableVersion = version;
            Logger.Info($"Version {version} is available");
        } catch (Exception e) {
            Logger.Warn($"Could not read the latest version: {e.Message}");
            yield break;
        }

        onAvailable.Invoke();
    }

    /// <summary>
    /// Download and install the available version.
    /// </summary>
    /// <param name="onFinish">Called with whether it was installed.</param>
    public static IEnumerator Install(Action<bool> onFinish) {
        using var request = UnityWebRequest.Get(_downloadUrl);
        request.timeout = 120;
        yield return request.SendWebRequest();

        if (!string.IsNullOrEmpty(request.error)) {
            Logger.Warn($"Could not download the update: {request.error}");
            onFinish.Invoke(false);
            yield break;
        }

        var installed = false;
        try {
            var data = request.downloadHandler.data;
            using var sha256 = SHA256.Create();
            var hash = BitConverter.ToString(sha256.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            if (hash != _downloadHash) {
                throw new InvalidDataException("the download is damaged");
            }

            ReplaceFiles(ReadFiles(data), GetDirectory());
            installed = true;
            Logger.Info($"Installed version {AvailableVersion}, which starts with the next start of the game");
        } catch (Exception e) {
            Logger.Error($"Could not install the update: {e}");
        }

        onFinish.Invoke(installed);
    }

    /// <summary>
    /// Delete the files of the previous version, which were still in use while updating.
    /// </summary>
    public static void RemoveOldFiles() {
        try {
            foreach (var file in Directory.GetFiles(GetDirectory())) {
                if (file.EndsWith(OldExtension) || file.EndsWith(NewExtension)) {
                    File.Delete(file);
                }
            }
        } catch (Exception e) {
            Logger.Warn($"Could not delete the files of the previous version: {e.Message}");
        }
    }

    private static string GetDirectory() => Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

    /// <summary>
    /// Read the files of the mod from the zip file.
    /// </summary>
    private static Dictionary<string, byte[]> ReadFiles(byte[] zipData) {
        var files = new Dictionary<string, byte[]>();

        using var archive = new ZipArchive(new MemoryStream(zipData), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries) {
            // Only files directly in the folder, so nothing can be written anywhere else
            if (entry.Name.Length == 0 || entry.FullName != ModFolder + entry.Name ||
                entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !AllowedExtensions.Contains(Path.GetExtension(entry.Name))) {
                continue;
            }

            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            files[entry.Name] = memory.ToArray();
        }

        if (!files.ContainsKey("HKMP.dll")) {
            throw new InvalidDataException("the download does not contain the mod");
        }

        return files;
    }

    /// <summary>
    /// Replace the files in the given directory. Files that are in use can't be overwritten, but they can be renamed. If
    /// anything goes wrong, the old files are put back.
    /// </summary>
    private static void ReplaceFiles(Dictionary<string, byte[]> files, string directory) {
        var paths = files.Keys.Select(name => Path.Combine(directory, name)).ToList();
        foreach (var file in files) {
            File.WriteAllBytes(Path.Combine(directory, file.Key) + NewExtension, file.Value);
        }

        var replaced = new List<string>();
        try {
            foreach (var path in paths) {
                File.Delete(path + OldExtension);
                if (File.Exists(path)) {
                    File.Move(path, path + OldExtension);
                }

                replaced.Add(path);
                File.Move(path + NewExtension, path);
            }
        } catch {
            foreach (var path in replaced) {
                File.Delete(path);
                if (File.Exists(path + OldExtension)) {
                    File.Move(path + OldExtension, path);
                }
            }

            throw;
        }
    }
}
