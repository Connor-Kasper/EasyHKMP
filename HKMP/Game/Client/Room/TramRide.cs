// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Util;
using HutongGames.PlayMaker;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Everyone in a tram rides along when one player starts it, or calls it from a station. The game only expects one player:
/// the door of the tram kept leading to the old station, where the tram was gone, and entering that room never ended.
/// </summary>
internal class TramRide {
    /// <summary>
    /// The gate at a station through which players come out of the tram.
    /// </summary>
    private const string StationGate = "door_tram";

    /// <summary>
    /// The FSM variable with the position of the tram, of the tram itself and of the objects at the stations.
    /// </summary>
    private const string PositionVariable = "Tram Position";

    /// <summary>
    /// The FSM that moves the tram, or null if we are not in one.
    /// </summary>
    private PlayMakerFSM _control;

    /// <summary>
    /// The FSM that chooses the station outside the door.
    /// </summary>
    private PlayMakerFSM _door;

    /// <summary>
    /// Whether the tram was moving in the last frame.
    /// </summary>
    private bool _isMoving;

    /// <summary>
    /// The name of the PlayerData variable with the position of the tram that has the given room, or null.
    /// </summary>
    private static string GetPositionName(string scene) => scene switch {
        "Room_Tram" => "tramLowerPosition",
        "Room_Tram_RG" => "tramRestingGroundsPosition",
        _ => null
    };

    /// <summary>
    /// Look for the tram in the room that we entered.
    /// </summary>
    public void OnEnterRoom(string scene) {
        // The screen is dark during a part of the ride, and stays like that if we leave then
        if (_isMoving) {
            var hud = GameCameras.instance ? GameCameras.instance.hudCamera : null;
            var blanker = hud ? hud.transform.Find("Blanker") : null;
            if (blanker) {
                FSMUtility.SendEventToGameObject(blanker.gameObject, "FADE OUT");
            }
        }

        _isMoving = false;
        _control = null;
        _door = null;

        if (GetPositionName(scene) == null) {
            return;
        }

        _control = FSMUtility.LocateFSM(GameObject.Find("Tram Control"), "Control");
        _door = FSMUtility.LocateFSM(GameObject.Find("door1"), "Door Target");
        if (!_control || !_door) {
            Logger.Warn($"Could not find the tram in {scene}");
            _control = null;
        }
    }

    /// <summary>
    /// Forget the room when we disconnect. A ride that has started ends by itself.
    /// </summary>
    public void Clear() {
        _isMoving = false;
        _control = null;
        _door = null;
    }

    /// <summary>
    /// Start the ride if another player moved the tram.
    /// </summary>
    public void Update() {
        if (!_control) {
            return;
        }

        var state = _control.ActiveStateName;
        _isMoving = state is "Shake" or "Tween Out" or "Fade Out" or "Fade In" or "Audio Fade" or "Sound Fade";
        if (state != "Idle") {
            return;
        }

        var name = GetPositionName(_control.gameObject.scene.name);
        if (name == null) {
            return;
        }

        var oldPosition = _control.FsmVariables.GetFsmInt(PositionVariable).Value;
        var position = PlayerData.instance.GetIntInternal(name);
        if (position == oldPosition) {
            return;
        }

        Logger.Info($"Another player moved the tram from {oldPosition} to {position}, riding along");

        // This is what the game does itself when the ride starts, except for changing the position. That is known already
        _control.FsmVariables.GetFsmVector3("BG Tween Vector").Value = new Vector3(position > oldPosition ? -30 : 30, 0, 0);
        _control.SetState("Shake");
        _isMoving = true;

        // Unlike the player who started the ride, we can walk out before it ends. That leads to the new station
        _door.SendEvent("TRAM ARRIVE");
    }

    /// <summary>
    /// Make sure that the tram is at the station and open if we come out of it there. Another player can have called it away
    /// at that moment, and a player who never opened it can have been inside.
    /// </summary>
    public static void PatchStation(PlayMakerFSM fsm) {
        if (fsm.Fsm.Name == "Tram Control" && fsm.GetState("Check Opened") != null) {
            Patch(fsm, "Init");
        } else if (fsm.name == "Tram Call Box" && fsm.Fsm.Name == "Conversation Control") {
            Patch(fsm, "Check Tram");
        }
    }

    /// <summary>
    /// Change what the FSM of a station read from the save, before it uses that.
    /// </summary>
    private static void Patch(PlayMakerFSM fsm, string stateName) {
        var state = fsm.GetState(stateName);
        var index = state == null
            ? -1
            : System.Array.FindIndex(state.Actions, action => action is HutongGames.PlayMaker.Actions.IntCompare);
        if (index < 0) {
            Logger.Warn($"Could not patch '{fsm.Fsm.Name}' of '{fsm.name}', the check of the position is missing");
            return;
        }

        // Enabling the object again would patch it again
        if (index > 0 && state.Actions[index - 1] is ArrivalAction) {
            return;
        }

        fsm.InsertAction(stateName, new ArrivalAction(), index);
    }

    /// <summary>
    /// Whether the local player is coming out of the tram.
    /// </summary>
    private static bool IsArriving() {
        var gameManager = global::GameManager.instance;
        return gameManager.entryGateName == StationGate && !gameManager.RespawningHero &&
               gameManager.gameState != GlobalEnums.GameState.PLAYING;
    }

    /// <summary>
    /// Says that the tram is here and open if the local player is coming out of it.
    /// </summary>
    private class ArrivalAction : FsmStateAction {
        public override void OnEnter() {
            if (IsArriving()) {
                var here = Fsm.Variables.GetFsmInt("Station Position").Value;
                var position = Fsm.Variables.GetFsmInt(PositionVariable);
                if (position.Value != here) {
                    Logger.Info($"Coming out of a tram that is at {position.Value} now, showing it here at {here}");
                    position.Value = here;
                }

                var isOpened = Fsm.Variables.FindFsmBool("Tram Opened");
                if (isOpened != null) {
                    isOpened.Value = true;
                }
            }

            Finish();
        }
    }
}
