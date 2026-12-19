// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Random = UnityEngine.Random;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Geo rocks and chests with Geo are shared: once broken, they are broken for everyone. When every player has their own Geo,
/// a player that was somewhere else still gets their own Geo from it. It drops when they enter the room for the first time
/// after that, and then acts like any other Geo.
///
/// For each of these objects that someone hit, this remembers up to which state the local player got the Geo: the number of
/// hits that are left for a rock, and 1 (closed) or 0 (opened) for a chest. The server stores this for each player.
/// </summary>
internal class GeoShares {
    /// <summary>
    /// The net client to tell the server what the local player got.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The state up to which the local player got the Geo, by the index in the save data.
    /// </summary>
    private readonly Dictionary<ushort, byte> _states = new();

    /// <summary>
    /// Whether all players share their Geo, in which case nobody has their own share.
    /// </summary>
    public Func<bool> IsGeoShared { get; set; } = () => false;

    public GeoShares(NetClient netClient) {
        _netClient = netClient;
    }

    /// <summary>
    /// Set the states that the server stored for the local player.
    /// </summary>
    public void SetStates(Dictionary<ushort, byte[]> states) {
        _states.Clear();

        foreach (var pair in states.Where(pair => pair.Value.Length > 0)) {
            _states[pair.Key] = pair.Value[0];
        }
    }

    /// <summary>
    /// The local player got the Geo up to the given state.
    /// </summary>
    public void OnChangeHere(ushort index, int state) {
        if (_states.TryGetValue(index, out var current) && current <= state) {
            return;
        }

        _states[index] = (byte) state;

        if (_netClient.IsConnected) {
            _netClient.UpdateManager.SetSaveUpdate((ushort) (index | SaveUpdate.GeoShare), [(byte) state]);
        }
    }

    /// <summary>
    /// Another player hit a rock or opened a chest while the local player is somewhere else.
    /// </summary>
    /// <param name="index">The index in the save data.</param>
    /// <param name="previousState">The state it had before, or null if it is not about Geo.</param>
    public void OnChangeElsewhere(ushort index, byte? previousState) {
        if (previousState.HasValue && !_states.ContainsKey(index) && !IsGeoShared.Invoke()) {
            _states[index] = previousState.Value;
        }
    }

    /// <summary>
    /// Another player hit a rock in the room of the local player. Normally the local player sees the hit and the rock reacts
    /// to it. If it did not, the local player gets their Geo now.
    /// </summary>
    public void OnRockHitByOther(ushort index, PersistentFsmData rock, int hitsLeft) {
        MonoBehaviourUtil.Instance.StartCoroutine(Check());
        return;

        IEnumerator Check() {
            yield return new WaitForSeconds(0.6f);

            if (!rock.Fsm || !_netClient.IsConnected) {
                yield break;
            }

            var current = rock.GetCurrentInt.Invoke();
            if (current > hitsLeft) {
                DropFromRock(rock.Fsm, current, hitsLeft);

                rock.SetCurrentInt.Invoke(hitsLeft);
                rock.LastIntValue = hitsLeft;

                if (hitsLeft <= 0) {
                    rock.Fsm.SetState("Broken");
                }
            }

            OnChangeHere(index, hitsLeft);
        }
    }

    /// <summary>
    /// Check whether the local player still has to get Geo from an object in the room that they entered.
    /// </summary>
    public void OnEnterRoom(PersistentFsmData data) {
        var isRock = data.IsInt;
        var isChanged = isRock ? data.KnownInt.HasValue : data.KnownBool == true;

        var mapping = SaveDataMapping.Instance;
        if (!isChanged ||
            !(isRock ? mapping.GeoRockIndices : mapping.PersistentBoolIndices)
                .TryGetValue(data.PersistentItemKey, out var index) ||
            !_states.TryGetValue(index, out var state)) {
            return;
        }

        var currentState = isRock ? data.KnownInt!.Value : 0;
        if (currentState >= state) {
            return;
        }

        MonoBehaviourUtil.Instance.StartCoroutine(Drop());
        return;

        IEnumerator Drop() {
            // Wait until the player can see it
            while (data.Fsm && global::GameManager.instance.gameState != GlobalEnums.GameState.PLAYING) {
                yield return null;
            }

            yield return new WaitForSeconds(0.4f);

            if (!data.Fsm || !_netClient.IsConnected) {
                yield break;
            }

            // Mark it first, so it can never drop twice
            OnChangeHere(index, currentState);

            if (IsGeoShared.Invoke()) {
                yield break;
            }

            Logger.Info($"Dropping own share of Geo from {data.PersistentItemKey}");

            if (isRock) {
                DropFromRock(data.Fsm, state, currentState);
            } else if (IsGeoChest(data)) {
                DropFromChest(data.Fsm);
            }
        }
    }

    /// <summary>
    /// Whether the given object is a chest that contains Geo.
    /// </summary>
    public static bool IsGeoChest(PersistentFsmData data) =>
        data.Fsm && data.Fsm.FsmName == "Chest Control" && data.Fsm.FsmVariables.GetFsmBool("Geo Chest").Value;

    /// <summary>
    /// Drop the Geo for hits on a rock.
    /// </summary>
    private static void DropFromRock(PlayMakerFSM fsm, int from, int to) {
        var hit = GetGeoAction(fsm, "Hit").FirstOrDefault();
        if (hit != null) {
            Fling(fsm, hit, (from - to) * fsm.FsmVariables.GetFsmInt("Geo Per Hit").Value);
        }

        var destroy = GetGeoAction(fsm, "Destroy").FirstOrDefault();
        if (destroy != null && to <= 0) {
            Fling(fsm, destroy, fsm.FsmVariables.GetFsmInt("Final Payout").Value);
        }
    }

    /// <summary>
    /// Drop the Geo from a chest.
    /// </summary>
    private static void DropFromChest(PlayMakerFSM fsm) {
        foreach (var action in GetGeoAction(fsm, "Spawn Items")) {
            Fling(fsm, action, action.spawnMin.Value);
        }
    }

    /// <summary>
    /// Get the actions in a state of an FSM that drop Geo.
    /// </summary>
    private static IEnumerable<FlingObjectsFromGlobalPool> GetGeoAction(PlayMakerFSM fsm, string stateName) =>
        fsm.GetState(stateName)?.Actions
            .OfType<FlingObjectsFromGlobalPool>()
            .Where(action => action.gameObject.Value && action.gameObject.Value.GetComponent<GeoControl>()) ?? [];

    /// <summary>
    /// Drop pieces of Geo in the same way as the given action.
    /// </summary>
    private static void Fling(PlayMakerFSM fsm, FlingObjectsFromGlobalPool action, int amount) {
        for (var i = 0; i < amount; i++) {
            var offset = new Vector3(
                Random.Range(-action.originVariationX.Value, action.originVariationX.Value),
                Random.Range(-action.originVariationY.Value, action.originVariationY.Value)
            );
            var piece = action.gameObject.Value.Spawn(fsm.transform.position + action.position.Value + offset);

            var speed = Random.Range(action.speedMin.Value, action.speedMax.Value);
            var angle = Random.Range(action.angleMin.Value, action.angleMax.Value) * Mathf.Deg2Rad;

            var body = piece.GetComponent<Rigidbody2D>();
            if (body) {
                body.velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed;
            }
        }
    }
}
