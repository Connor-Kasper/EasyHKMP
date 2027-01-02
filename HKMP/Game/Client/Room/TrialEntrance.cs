// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The gate to the trials in the lobby of the Colosseum of Fools. It only opened for the player who chose a trial at a board, so
/// the others had to choose the same one again, also after dying, and ended up alone if they chose another one. Now it opens
/// for everyone in the lobby, and for everyone who comes there while another player is in a trial.
/// </summary>
internal class TrialEntrance {
    private const string LobbyScene = "Room_Colosseum_01";

    private const string GateName = "Colosseum Gate";
    private const string GateFsmName = "Control";
    private const string OpenState = "Open";
    private const string OpenEvent = "GATE OPEN";

    /// <summary>
    /// The states in which the gate waits for the event that opens it.
    /// </summary>
    private static readonly string[] ClosedStates = ["Closed", "Close"];

    /// <summary>
    /// The way from the lobby to the trial. The board sets where it goes.
    /// </summary>
    private const string PassageName = "right1";

    /// <summary>
    /// The number of seconds between checks.
    /// </summary>
    private const float Interval = 0.25f;

    private readonly Action<RoomEvent> _send;
    private readonly Func<bool> _areBossesShared;

    private float _nextTime;
    private PlayMakerFSM _gate;
    private TransitionPoint _passage;

    /// <summary>
    /// The trial that the gate leads to as far as the others know, or null if it is closed.
    /// </summary>
    private string _trial;

    /// <summary>
    /// The trial that another player opened, until our gate is ready for it.
    /// </summary>
    private string _wanted;

    /// <summary>
    /// Whether the others were asked if they are in a trial.
    /// </summary>
    private bool _hasAsked;

    public TrialEntrance(Action<RoomEvent> send, Func<bool> areBossesShared) {
        _send = send;
        _areBossesShared = areBossesShared;
    }

    /// <summary>
    /// Forget the previous room.
    /// </summary>
    public void Clear() {
        _nextTime = 0f;
        _gate = null;
        _passage = null;
        _trial = null;
        _wanted = null;
        _hasAsked = false;
    }

    /// <summary>
    /// A player in the lobby asks whether someone is in a trial.
    /// </summary>
    public void ApplyRequest() {
        if (!_areBossesShared.Invoke()) {
            return;
        }

        var scene = SceneUtil.GetCurrentSceneName();
        var trial = TrialSync.IsTrial(scene) ? scene : scene == LobbyScene ? _trial : null;
        if (trial != null) {
            Send(trial, false);
        }
    }

    /// <summary>
    /// Another player opened the gate, or is in a trial.
    /// </summary>
    public void ApplyOpen(RoomEvent roomEvent) {
        if (SceneUtil.GetCurrentSceneName() != LobbyScene || !_areBossesShared.Invoke()) {
            return;
        }

        // If our gate is open already, only a new choice at a board changes where it goes
        var isChosen = roomEvent.Values.Length > 0 && roomEvent.Values[0] > 0f;
        var trial = TrialSync.FindTrial(roomEvent.Key);
        if (trial != null && (isChosen || _trial == null && _wanted == null)) {
            _wanted = trial;
            _nextTime = 0f;
        }
    }

    public void Update() {
        if (Time.time < _nextTime) {
            return;
        }

        _nextTime = Time.time + Interval;
        if (SceneUtil.GetCurrentSceneName() != LobbyScene || !HeroController.SilentInstance || !_areBossesShared.Invoke() ||
            global::GameManager.instance.IsInSceneTransition || !FindGate()) {
            return;
        }

        var isOpen = _gate.ActiveStateName == OpenState;
        if (_wanted != null) {
            if (!isOpen && !ClosedStates.Contains(_gate.ActiveStateName)) {
                return;
            }

            Logger.Info($"Another player opened {_wanted}");
            _trial = _wanted;
            _wanted = null;
            _passage.SetTargetScene(_trial);
            if (!isOpen) {
                _gate.SendEvent(OpenEvent);
            }

            return;
        }

        if (!_hasAsked) {
            _hasAsked = true;
            _send.Invoke(new RoomEvent { Type = RoomEventType.TrialRequest });
        }

        if (isOpen && _passage.targetScene != _trial && TrialSync.IsTrial(_passage.targetScene)) {
            _trial = _passage.targetScene;
            Send(_trial, true);
        }
    }

    private void Send(string trial, bool isChosen) => _send.Invoke(new RoomEvent {
        Type = RoomEventType.TrialOpen, Key = SceneTag.Get(trial), Values = [isChosen ? 1f : 0f]
    });

    private bool FindGate() {
        if (!_gate) {
            _gate = Object.FindObjectsOfType<PlayMakerFSM>()
                .FirstOrDefault(fsm => fsm.name == GateName && fsm.FsmName == GateFsmName);
        }

        if (!_passage) {
            _passage = Object.FindObjectsOfType<TransitionPoint>().FirstOrDefault(passage => passage.name == PassageName);
        }

        return _gate && _passage;
    }
}
