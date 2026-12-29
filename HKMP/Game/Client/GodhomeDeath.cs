// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client;

/// <summary>
/// Dying in Godhome outside of a fight, such as in the Hall of Gods. The game treats all of Godhome like a dream, so a death
/// brings the player to where they last left a dream. In the room of a boss that is the statue or the pantheon. In the other
/// rooms nothing can hurt the player without other players, so there it is wherever the last dream was, such as the dream of
/// the Dream Nail. The White Palace is a dream too, but a death there brings the player to their bench, so the game is told
/// that the player dies there.
/// </summary>
internal class GodhomeDeath {
    private const string GodhomeZone = "GODS_GLORY";
    private const string PalaceZone = "WHITE_PALACE";

    /// <summary>
    /// The time in seconds after a death in which the game asks where the player died. It goes to the bench later than that.
    /// </summary>
    private const float AskTime = 1f;

    /// <summary>
    /// The time until which the game is told that the player is in the White Palace.
    /// </summary>
    private float _palaceUntil;

    /// <summary>
    /// Register the hooks.
    /// </summary>
    public void RegisterHooks() {
        _palaceUntil = 0f;
        On.HeroController.Die += OnDie;
        On.GameManager.GetCurrentMapZone += OnGetCurrentMapZone;
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        On.HeroController.Die -= OnDie;
        On.GameManager.GetCurrentMapZone -= OnGetCurrentMapZone;
    }

    /// <summary>
    /// Callback method for when our player dies.
    /// </summary>
    private IEnumerator OnDie(On.HeroController.orig_Die orig, HeroController self) {
        // In Steel Soul mode a death in the White Palace ends the file, and one in Godhome does not
        if (!BossSceneController.Instance && PlayerData.instance.permadeathMode == 0 &&
            global::GameManager.instance.GetCurrentMapZone() == GodhomeZone) {
            Logger.Info($"Died in Godhome outside of a fight, going to the bench in {PlayerData.instance.respawnScene}");
            _palaceUntil = Time.time + AskTime;
        }

        return orig(self);
    }

    /// <summary>
    /// Callback method for when the game wants to know which area the player is in.
    /// </summary>
    private string OnGetCurrentMapZone(On.GameManager.orig_GetCurrentMapZone orig, global::GameManager self) {
        var zone = orig(self);

        return zone == GodhomeZone && Time.time < _palaceUntil ? PalaceZone : zone;
    }
}
