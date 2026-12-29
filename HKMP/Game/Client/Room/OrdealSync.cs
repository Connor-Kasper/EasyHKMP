// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Game.Client.Entity;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using HutongGames.PlayMaker;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The kill counter of the Eternal Ordeal. The Zotes tell it that they died from their own scripts, which only run for the
/// player that simulates them. That player sends the number to the others, also to those who enter later.
/// </summary>
internal class OrdealSync {
    /// <summary>
    /// The scene of the Eternal Ordeal.
    /// </summary>
    private const string Scene = "GG_Mighty_Zote";

    /// <summary>
    /// The name of the FSM that shows the number. It is on the same object as the FSM that has the number.
    /// </summary>
    private const string CounterName = "Kill Counter";

    /// <summary>
    /// The event that makes the number go up.
    /// </summary>
    private const string KillEvent = "ZOTE WARRIOR KILLED";

    /// <summary>
    /// The number of kills from which the counter is gold.
    /// </summary>
    private const int GoldKills = 57;

    /// <summary>
    /// The time in seconds after taking over the Zotes from another player until they have continued.
    /// </summary>
    private const float TakeOverTime = 0.5f;

    private readonly Action<RoomEvent> _send;
    private readonly EntityManager _entityManager;
    private readonly Func<bool> _areBossesShared;

    private PlayMakerFSM _counter;
    private FsmInt _kills;

    /// <summary>
    /// The last number that we sent, or null if the others need it again.
    /// </summary>
    private int? _sent;

    /// <summary>
    /// The last number that we received, or null if there was none in this room.
    /// </summary>
    private int? _received;

    /// <summary>
    /// Whether another player simulated the Zotes until now.
    /// </summary>
    private bool _isTakingOver;

    /// <summary>
    /// When we took over the Zotes from another player.
    /// </summary>
    private float _takeOverStart;

    public OrdealSync(Action<RoomEvent> send, EntityManager entityManager, Func<bool> areBossesShared) {
        _send = send;
        _entityManager = entityManager;
        _areBossesShared = areBossesShared;
    }

    /// <summary>
    /// Forget the previous room.
    /// </summary>
    public void Clear() {
        _counter = null;
        _kills = null;
        _sent = null;
        _received = null;
        _isTakingOver = false;
    }

    /// <summary>
    /// Another player entered the room and does not know the number yet.
    /// </summary>
    public void OnPlayerEnter() => _sent = null;

    /// <summary>
    /// The number of the player that simulates the Zotes. It can still arrive from the room before.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        if (roomEvent.Values.Length > 0 && roomEvent.Values[0] is >= 0 and <= 1000000 &&
            EntityManager.IsForCurrentScene((ushort) roomEvent.Key, "Kills of the Eternal Ordeal")) {
            // A message that was lost arrives after newer ones
            _received = System.Math.Max(_received ?? 0, (int) roomEvent.Values[0]);
        }
    }

    public void Update() {
        if (SceneUtil.GetCurrentSceneName() != Scene || !_areBossesShared.Invoke() ||
            !_entityManager.IsSceneHostDetermined || !FindCounter()) {
            return;
        }

        if (!_entityManager.IsSceneHost) {
            _sent = null;
            _isTakingOver = true;
            _takeOverStart = Time.time;
            if (_received is { } received && received != _kills.Value) {
                Show(received);
            }

            return;
        }

        // The player that simulated the Zotes until now left
        if (_received is { } last) {
            _received = null;
            if (last > _kills.Value) {
                Show(last);
            }
        }

        if (_isTakingOver && Time.time - _takeOverStart > TakeOverTime) {
            _isTakingOver = false;
            LetNextZotesIn();
        }

        if (_sent != _kills.Value) {
            _sent = _kills.Value;
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.OrdealKills, Key = SceneTag.Get(Scene), Values = [_kills.Value]
            });
        }
    }

    /// <summary>
    /// Find the counter of the room, which can be there later than the player.
    /// </summary>
    private bool FindCounter() {
        if (_counter && _kills != null) {
            return _counter.ActiveStateName == "Idle";
        }

        _counter = Object.FindObjectsOfType<PlayMakerFSM>()
            .FirstOrDefault(fsm => fsm.FsmName == CounterName && fsm.gameObject.scene.name == Scene);
        _kills = _counter ? _counter.gameObject.LocateMyFSM("Control")?.FsmVariables.FindFsmInt("Kills") : null;

        return false;
    }

    /// <summary>
    /// The game keeps the Zotes that wait under one object and those that fight under another, and lets the next one in if
    /// there are not too many of the latter. While another player simulates them, copies get there too and Zotes that never
    /// came in count as fighting. Without this, no Zotes would come anymore when that player dies or leaves.
    /// </summary>
    private void LetNextZotesIn() {
        var room = _counter.transform;
        var waiting = room.Find("Dormant Warriors");
        var fighting = room.Find("Active Warriors");
        var extra = room.Find("Extra Zotes");
        if (!waiting || !fighting || !extra) {
            Logger.Warn("Could not find where the Zotes of the Eternal Ordeal wait");
            return;
        }

        foreach (var group in new[] { waiting, fighting, extra }) {
            foreach (var zote in group.Cast<Transform>().ToList()) {
                if (Entity.Entity.IsClientObject(zote.gameObject)) {
                    zote.SetParent(null);
                }
            }
        }

        foreach (var zote in fighting.Cast<Transform>().Where(IsWaiting).ToList()) {
            zote.SetParent(waiting);
        }

        foreach (var zote in waiting.Cast<Transform>().Where(zote => !IsWaiting(zote)).ToList()) {
            zote.SetParent(fighting);
        }

        // The special ones come one at a time, and the next one waits until the last one is gone
        var specials = extra.Cast<Transform>().Where(zote => !IsWaiting(zote)).ToList();
        foreach (var zote in specials) {
            zote.SetParent(null);
        }

        var extraFsm = extra.gameObject.LocateMyFSM("Control");
        if (extraFsm && extraFsm.ActiveStateName == "Send" && specials.Count == 0) {
            extraFsm.SendEvent("RETURN");
        }

        Logger.Info($"Took over the Eternal Ordeal at {_kills.Value} kills: {fighting.childCount} fight, {waiting.childCount} wait");
    }

    /// <summary>
    /// Whether a Zote is not in the fight at the moment.
    /// </summary>
    private static bool IsWaiting(Transform zote) =>
        zote.gameObject.LocateMyFSM("Control")?.ActiveStateName is null or "" or "Init" or "Dormant" or "Death" or
            "Death Reset" or "Death Pause" or "Sleeping" or "Wait";

    /// <summary>
    /// Show a number of kills. The game only counts up by one, so it counts up to the number.
    /// </summary>
    private void Show(int kills) {
        // The first time, the counter only appears, and does not turn gold
        var isShown = _counter.FsmVariables.FindFsmBool("Counter Activated")?.Value ?? true;

        _kills.Value = kills - 1;
        _counter.SendEvent(KillEvent);

        if (!isShown && kills >= GoldKills) {
            _kills.Value = kills - 1;
            _counter.SendEvent(KillEvent);
        }
    }
}
