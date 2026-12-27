// Added 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Globalization;
using Hkmp.Game.Settings;
using UnityEngine;
using UnityEngine.Networking;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Util;

/// <summary>
/// Counts how many people use the mod. It downloads a file of a few bytes from GitHub, which shows how often a file was
/// downloaded: one file once per player, and one file per day for the days on which they play. Nothing about the player
/// is sent, and players can turn it off.
/// </summary>
internal static class UserCount {
    private const string PersonFile = "person.txt";

    /// <summary>
    /// Where the files are. Not constant, so it can be tested without counting.
    /// </summary>
    private static string _url = "https://github.com/Connor-Kasper/EasyHKMP/releases/download/player-count/";

    /// <summary>
    /// The company name of the real game. Copies of the game for testing have another one, and are not counted.
    /// </summary>
    private static string _company = "Team Cherry";

    private static ModSettings _settings;
    private static Action _save;

    /// <summary>
    /// Whether a file is being downloaded, so that nobody is counted twice when they connect twice in a row.
    /// </summary>
    private static bool _countingPerson;
    private static bool _countingDay;

    private static bool IsOn =>
        _settings is { CountMe: true, CheckForUpdates: true } && Application.companyName == _company;

    /// <summary>
    /// Count this player, if they were not counted before.
    /// </summary>
    /// <param name="settings">The settings, which store whether the player was counted.</param>
    /// <param name="save">Saves the settings.</param>
    public static void CountPerson(ModSettings settings, Action save) {
        _settings = settings;
        _save = save;

        if (!IsOn || _settings.Counted || _countingPerson) {
            return;
        }

        _countingPerson = true;
        try {
            MonoBehaviourUtil.Instance.StartCoroutine(Download(PersonFile, isCounted => {
                _countingPerson = false;
                if (isCounted) {
                    _settings.Counted = true;
                }
            }));
        } catch (Exception e) {
            _countingPerson = false;
            Logger.Warn($"Could not start counting this player: {e.Message}");
        }
    }

    /// <summary>
    /// Count that this player hosted or joined a game today, if that was not counted yet.
    /// </summary>
    public static void CountDay() {
        // The calendar of the player's language may have other years
        var day = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!IsOn || _settings.LastCountedDay == day || _countingDay) {
            return;
        }

        _countingDay = true;
        try {
            MonoBehaviourUtil.Instance.StartCoroutine(Download($"day-{day}.txt", isCounted => {
                _countingDay = false;
                if (isCounted) {
                    _settings.LastCountedDay = day;
                }
            }));
        } catch (Exception e) {
            _countingDay = false;
            Logger.Warn($"Could not start counting today's play: {e.Message}");
        }
    }

    /// <summary>
    /// Download a file. Problems are only logged, because playing works without this.
    /// </summary>
    /// <param name="file">The name of the file.</param>
    /// <param name="onFinish">Called with whether it was downloaded, before the settings are saved.</param>
    private static IEnumerator Download(string file, Action<bool> onFinish) {
        using var request = UnityWebRequest.Get(_url + file);
        request.timeout = 15;
        yield return request.SendWebRequest();

        var isCounted = string.IsNullOrEmpty(request.error) && request.responseCode == 200;
        onFinish.Invoke(isCounted);
        if (!isCounted) {
            Logger.Info($"Could not count this player ({file}): {request.error}");
            yield break;
        }

        try {
            _save.Invoke();
        } catch (Exception e) {
            Logger.Warn($"Could not save that this player was counted: {e.Message}");
        }
    }
}
