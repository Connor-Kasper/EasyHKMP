// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// The kill counter of the Eternal Ordeal. A Zote tells the counter that it died from its own script, which only runs for
/// the player that simulates it. For the other players, the counter is told when their copy dies.
/// </summary>
internal static class OrdealCounter {
    /// <summary>
    /// The scene of the Eternal Ordeal.
    /// </summary>
    private const string Scene = "GG_Mighty_Zote";

    /// <summary>
    /// The events that make the counter go up.
    /// </summary>
    private static readonly HashSet<string> KillEvents = ["ZOTE WARRIOR KILLED", "ZOTELING KILLED"];

    /// <summary>
    /// Count the death of a copy of an enemy that another player simulates, if the enemy counts for the Ordeal.
    /// </summary>
    public static void OnCopyDied(GameObject copy) {
        if (!copy || copy.scene.name != Scene) {
            return;
        }

        var killEvent = copy.GetComponentsInChildren<PlayMakerFSM>(true)
            .SelectMany(fsm => fsm.FsmStates)
            .SelectMany(state => state.Actions)
            .Select(action => action switch {
                SendEventToRegister register => register.eventName?.Value,
                SendEventByName byName => byName.sendEvent?.Value,
                _ => null
            })
            .FirstOrDefault(name => name != null && KillEvents.Contains(name));
        if (killEvent == null) {
            return;
        }

        var counter = Object.FindObjectsOfType<PlayMakerFSM>()
            .FirstOrDefault(fsm => fsm.FsmName == "Kill Counter" && fsm.gameObject.scene == copy.scene);
        if (!counter) {
            return;
        }

        Logger.Debug($"Counting the death of {copy.name} for the Eternal Ordeal");
        counter.SendEvent(killEvent);
    }
}
