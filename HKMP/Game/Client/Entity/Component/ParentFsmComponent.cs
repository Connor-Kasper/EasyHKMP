// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component keeps the FSMs of the objects that hold an entity in step with the player who simulates it. Such an
/// object is not an entity itself, so its FSMs run in each player's own game, from the moment that player entered the
/// room. An example is the entrance of the God Tamer, which carries the Tamer and the Beast into the room, roars and
/// lets them go: for a player who entered later, all of it happened later, after the Tamer had already jumped off.
/// The player who simulates the entity sends the state of these FSMs and how often each state was entered. The others
/// go to that state if their FSM did not get there by itself yet, so the actions of each state are done once.
internal class ParentFsmComponent : EntityComponent {
    /// <summary>
    /// The FSMs that a component follows, so that entities in the same object don't follow them twice.
    /// </summary>
    private static readonly HashSet<PlayMakerFSM> FollowedFsms = new();

    /// <summary>
    /// The FSMs of the objects above the host object.
    /// </summary>
    private readonly List<PlayMakerFSM> _fsms = new();

    /// <summary>
    /// For each FSM: the state it was in at the last check, and how often each state was entered here.
    /// </summary>
    private readonly string[] _lastStates;
    private readonly byte[][] _counts;

    /// <summary>
    /// For each FSM: the state of the player who simulates the entity, and how often they entered it, or -1 if unknown.
    /// </summary>
    private readonly int[] _hostStates;
    private readonly byte[] _hostCounts;

    /// <summary>
    /// Whether the entity is held by objects with FSMs to follow.
    /// </summary>
    public bool HasFsms => _fsms.Count > 0;

    public ParentFsmComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject
    ) : base(netClient, entityId, gameObject) {
        for (var parent = gameObject.Host.transform.parent; parent != null; parent = parent.parent) {
            // An entity has its own FSMs followed
            if (EntityRegistry.TryGetEntry(parent.gameObject, out _)) {
                break;
            }

            foreach (var fsm in parent.GetComponents<PlayMakerFSM>()) {
                if (_fsms.Count < 4 && fsm.FsmStates.Length <= byte.MaxValue && FollowedFsms.Add(fsm)) {
                    _fsms.Add(fsm);
                }
            }
        }

        _lastStates = new string[_fsms.Count];
        _counts = new byte[_fsms.Count][];
        _hostStates = new int[_fsms.Count];
        _hostCounts = new byte[_fsms.Count];
        for (var i = 0; i < _fsms.Count; i++) {
            _lastStates[i] = _fsms[i].ActiveStateName;
            _counts[i] = new byte[_fsms[i].FsmStates.Length];
            _hostStates[i] = -1;
        }

        if (HasFsms) {
            MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        }
    }

    /// <summary>
    /// Count the states that the FSMs enter, send them if we simulate the entity, or catch up with the player who does.
    /// </summary>
    private void OnUpdate() {
        var changed = false;
        for (var i = 0; i < _fsms.Count; i++) {
            var fsm = _fsms[i];
            if (fsm == null) {
                continue;
            }

            if (IsControlled) {
                CatchUp(i);
            }

            var stateName = fsm.ActiveStateName;
            if (stateName == _lastStates[i]) {
                continue;
            }

            _lastStates[i] = stateName;
            var stateIndex = IndexOf(fsm, stateName);
            if (stateIndex >= 0) {
                _counts[i][stateIndex]++;
                changed = true;
            }
        }

        if (changed && !IsControlled) {
            var data = new EntityNetworkData { Type = EntityComponentType.ParentFsm };
            data.Packet.Write((byte) _fsms.Count);
            for (var i = 0; i < _fsms.Count; i++) {
                var stateIndex = _fsms[i] == null ? -1 : IndexOf(_fsms[i], _lastStates[i]);
                data.Packet.Write((byte) (stateIndex < 0 ? byte.MaxValue : stateIndex));
                data.Packet.Write(stateIndex < 0 ? (byte) 0 : _counts[i][stateIndex]);
            }

            SendData(data);
        }
    }

    /// <summary>
    /// Go to the state of the player who simulates the entity, if our FSM entered it less often than theirs. An FSM
    /// that already got there by itself, or went on from there, is left alone.
    /// </summary>
    private void CatchUp(int i) {
        var fsm = _fsms[i];
        var stateIndex = _hostStates[i];
        if (stateIndex < 0 || !fsm.enabled || !fsm.gameObject.activeInHierarchy || !fsm.Fsm.Started) {
            return;
        }

        // The counts can go past 255 in a long fight
        var count = _counts[i][stateIndex];
        if ((sbyte) (_hostCounts[i] - count) <= 0) {
            return;
        }

        var stateName = fsm.FsmStates[stateIndex].Name;
        _counts[i][stateIndex] = _hostCounts[i];
        _lastStates[i] = stateName;
        if (fsm.ActiveStateName != stateName) {
            fsm.SetState(stateName);
        }
    }

    private static int IndexOf(PlayMakerFSM fsm, string stateName) {
        var states = fsm.FsmStates;
        for (var i = 0; i < states.Length; i++) {
            if (states[i].Name == stateName) {
                return i;
            }
        }

        return -1;
    }

    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        if (data.Packet.Length < 1) {
            return;
        }

        var count = data.Packet.ReadByte();
        for (var i = 0; i < count; i++) {
            var stateIndex = data.Packet.ReadByte();
            var stateCount = data.Packet.ReadByte();
            if (i >= _fsms.Count || _fsms[i] == null || stateIndex >= _fsms[i].FsmStates.Length) {
                continue;
            }

            _hostStates[i] = stateIndex;
            _hostCounts[i] = stateCount;
        }
    }

    /// <inheritdoc />
    public override void Destroy() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        foreach (var fsm in _fsms) {
            FollowedFsms.Remove(fsm);
        }
    }
}
