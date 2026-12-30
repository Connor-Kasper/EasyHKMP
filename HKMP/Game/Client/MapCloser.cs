// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client;

/// <summary>
/// Closes the map if it stays on the screen after the player let go of its key. The knight and the picture of the map each have
/// their own FSM, and the picture only closes if both agree. For example, the picture forgets that it is open when a scene is
/// loaded, and does not listen to the knight any more. Alone the game pauses or stops the player at most of these moments,
/// but with other players it goes on.
/// </summary>
internal class MapCloser {
    /// <summary>
    /// The number of seconds between checks.
    /// </summary>
    private const float Interval = 0.2f;

    /// <summary>
    /// How long the map can stay without its key being held. The game needs less than half a second to close it.
    /// </summary>
    private const float MaxTime = 1f;

    /// <summary>
    /// The states in which the knight holds the map.
    /// </summary>
    private static readonly HashSet<string> HoldStates = [
        "Open Map", "Map Idle", "Turn L?", "Turn R?", "Walk Left", "Walk Right"
    ];

    /// <summary>
    /// The states in which the picture of the map is closed.
    /// </summary>
    private static readonly HashSet<string> ClosedStates = [
        "", "Pause", "Init", "Globalise", "Idle", "Close", "Reset Override"
    ];

    private float _nextTime;
    private float _nextSearch;

    /// <summary>
    /// Since when the map is open without its key being held, or null.
    /// </summary>
    private float? _start;

    private PlayMakerFSM _knightFsm;
    private PlayMakerFSM _pictureFsm;

    public void Update() {
        if (Time.unscaledTime < _nextTime) {
            return;
        }

        _nextTime = Time.unscaledTime + Interval;

        if (!IsStuck(out var gameMap)) {
            _start = null;
            return;
        }

        _start ??= Time.unscaledTime;
        if (Time.unscaledTime - _start < MaxTime) {
            return;
        }

        _start = null;
        Logger.Warn($"The map stayed open (knight: {_knightFsm.ActiveStateName}, picture: {_pictureFsm.ActiveStateName}), closing it");

        if (HoldStates.Contains(_knightFsm.ActiveStateName)) {
            _knightFsm.SendEvent("BUTTON UP");
        } else if (_knightFsm.ActiveStateName == "Close Map") {
            // Waiting for the end of an animation that something else replaced
            _knightFsm.SendEvent("ANIM END");
        }

        if (IsShown(gameMap)) {
            _pictureFsm.SetState("Close");
        }
    }

    /// <summary>
    /// Whether the map is open although nobody holds it open.
    /// </summary>
    private bool IsStuck(out GameMap gameMap) {
        gameMap = null;

        var gm = global::GameManager.instance;
        var hero = HeroController.SilentInstance;
        if (!gm || !hero || hero.cState.dead || gm.gameState != GameState.PLAYING || gm.IsInSceneTransition || !gm.gameMap ||
            InputHandler.Instance.inputActions.quickMap.IsPressed ||
            // The big map in the inventory
            !gm.inventoryFSM || gm.inventoryFSM.ActiveStateName != "Closed") {
            return false;
        }

        if (!_knightFsm || !_pictureFsm) {
            if (Time.unscaledTime < _nextSearch) {
                return false;
            }

            _nextSearch = Time.unscaledTime + 5f;
            _knightFsm = hero.GetComponents<PlayMakerFSM>().FirstOrDefault(fsm => fsm.FsmName == "Map Control");
            _pictureFsm = Resources.FindObjectsOfTypeAll<PlayMakerFSM>()
                .FirstOrDefault(fsm => fsm.FsmName == "Quick Map" && fsm.gameObject.scene.IsValid());
            if (!_knightFsm || !_pictureFsm) {
                return false;
            }
        }

        gameMap = gm.gameMap.GetComponent<GameMap>();
        return gameMap && (IsShown(gameMap) || HoldStates.Contains(_knightFsm.ActiveStateName) ||
                           _knightFsm.ActiveStateName == "Close Map");
    }

    private bool IsShown(GameMap map) =>
        !ClosedStates.Contains(_pictureFsm.ActiveStateName) ||
        new[] {
            map.areaAncientBasin, map.areaCity, map.areaCliffs, map.areaCrossroads, map.areaCrystalPeak, map.areaDeepnest,
            map.areaDirtmouth, map.areaFogCanyon, map.areaFungalWastes, map.areaGreenpath, map.areaKingdomsEdge,
            map.areaQueensGardens, map.areaRestingGrounds, map.areaWaterways
        }.Any(area => area && area.activeInHierarchy);
}
