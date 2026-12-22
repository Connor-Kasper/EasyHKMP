// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Modding;
using UnityEngine;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// The play time of a shared world. The game shows it on the screen after the ending and in the save file menu, and it
/// decides the speedrun achievements. The game only adds the time played to it when saving, and players in the world of a
/// host never save, so their time stayed at zero. Now every player adds their time to it every few seconds and sends it,
/// and everyone keeps the highest time they know of. That is how long the world has been played, without counting the
/// time twice when players play at the same time.
/// </summary>
internal static class WorldPlayTime {
    /// <summary>
    /// The name of the variable in PlayerData.
    /// </summary>
    public const string Name = "playTime";

    /// <summary>
    /// The number of seconds between adding the time played.
    /// </summary>
    private const float Interval = 10f;

    /// <summary>
    /// When to add the time played next.
    /// </summary>
    private static float _nextTime;

    /// <summary>
    /// Add the time played every few seconds.
    /// </summary>
    public static void Update() {
        if (Time.unscaledTime < _nextTime) {
            return;
        }

        _nextTime = Time.unscaledTime + Interval;
        Add();
    }

    /// <summary>
    /// Add the time played since the last time to the play time, like the game does when saving.
    /// </summary>
    public static void Add() {
        var gm = global::GameManager.instance;
        if (!gm || gm.playerData == null) {
            return;
        }

        gm.playerData.playTime += ReflectionHelper.GetField<global::GameManager, float>(gm, "sessionPlayTimer");
        SetStart(gm);
    }

    /// <summary>
    /// Take over the play time of the world from the server, if it is higher than our own.
    /// </summary>
    /// <param name="time">The play time that was received.</param>
    /// <param name="isLive">Whether another player sent it just now, otherwise we are joining the world.</param>
    public static void Receive(float time, bool isLive) {
        var gm = global::GameManager.instance;
        if (!gm || gm.playerData == null) {
            return;
        }

        if (!isLive) {
            // The game starts counting from here once we are in the game
            gm.playerData.playTime = time;
            return;
        }

        Add();

        // Our own time is higher if another player paused for a while. It is sent the next time it is added to
        if (time > gm.playerData.playTime) {
            gm.playerData.playTime = time;
            SetStart(gm);
        }
    }

    /// <summary>
    /// Start counting the time played from the current play time, like the game does when saving.
    /// </summary>
    private static void SetStart(global::GameManager gm) {
        ReflectionHelper.SetField(gm, "sessionPlayTimer", 0f);
        ReflectionHelper.SetField(gm, "sessionStartTime", gm.playerData.playTime);
    }
}
