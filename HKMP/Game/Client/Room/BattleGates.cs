// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Lets players walk into an arena while its gates are closed, so nobody is locked out when another player starts the fight or
/// when they come back after dying. Players inside still can't leave until the fight is over.
/// </summary>
internal class BattleGates {
    private const string GateFsmName = "BG Control";
    private const string CloseEvent = "BG CLOSE";

    /// <summary>
    /// The variable of gates that are closed from the start and only open when something else is done.
    /// </summary>
    private const string StartClosedVariable = "Start Closed";

    /// <summary>
    /// How visible a gate is for a player that can walk through it.
    /// </summary>
    private const float OpenAlpha = 0.45f;

    /// <summary>
    /// A gate of an arena.
    /// </summary>
    private class Gate {
        public GameObject Object { get; set; }
        public Collider2D Collider { get; set; }
        public tk2dSprite Sprite { get; set; }

        /// <summary>
        /// The direction from the gate to the arena.
        /// </summary>
        public Vector2 Inside { get; set; }

        /// <summary>
        /// Whether the local player can walk through it.
        /// </summary>
        public bool IsPassable { get; set; }

        /// <summary>
        /// Whether the gate was closed when the room loaded and has not opened since. Such a gate is not the gate of a fight
        /// but a locked door, like the two that close off the lever in Ruins2_01 until the Great Husk Sentry is killed, so
        /// nobody can walk through it.
        /// </summary>
        public bool IsLocked { get; set; }
    }

    /// <summary>
    /// The gates in the current room, or null if they were not searched for yet.
    /// </summary>
    private List<Gate> _gates;

    /// <summary>
    /// Forget the gates, so they are searched for again.
    /// </summary>
    public void Clear() => _gates = null;

    /// <summary>
    /// Make all gates solid again when disconnecting.
    /// </summary>
    public void Stop() {
        var hero = HeroController.SilentInstance;
        var heroCollider = hero ? hero.GetComponent<Collider2D>() : null;

        foreach (var gate in (_gates ?? []).Where(gate => gate.Object && heroCollider)) {
            SetPassable(gate, heroCollider, false);
        }

        Clear();
    }

    public void Update() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.instance;

        // Before the player has control, the objects of the new room are not all there yet
        if (!hero || gameManager.IsInSceneTransition || gameManager.gameState != GlobalEnums.GameState.PLAYING) {
            return;
        }

        _gates ??= FindGates();
        if (_gates.Count == 0) {
            return;
        }

        var heroCollider = hero.GetComponent<Collider2D>();
        foreach (var gate in _gates.Where(gate => gate.Object && gate.Collider)) {
            if (!gate.Collider.enabled) {
                // Once open, it closes like the gate of any other fight
                gate.IsLocked = false;
                SetPassable(gate, heroCollider, false);
                continue;
            }

            if (gate.IsLocked) {
                SetPassable(gate, heroCollider, false);
                continue;
            }

            // Positive if the player is on the side of the arena
            var distance = Vector2.Dot(heroCollider.bounds.center - gate.Collider.bounds.center, gate.Inside);
            if (distance < 0) {
                SetPassable(gate, heroCollider, true);
            } else if (gate.IsPassable) {
                // Only close behind the player after they are completely through
                var size = heroCollider.bounds.extents + gate.Collider.bounds.extents;
                if (distance > Mathf.Abs(Vector2.Dot(size, gate.Inside))) {
                    SetPassable(gate, heroCollider, false);
                }
            }
        }
    }

    private static void SetPassable(Gate gate, Collider2D heroCollider, bool isPassable) {
        if (gate.IsPassable == isPassable) {
            return;
        }

        gate.IsPassable = isPassable;
        Physics2D.IgnoreCollision(gate.Collider, heroCollider, isPassable);

        if (gate.Sprite) {
            var color = gate.Sprite.color;
            color.a = isPassable ? OpenAlpha : 1f;
            gate.Sprite.color = color;
        }
    }

    /// <summary>
    /// Find all gates in the room, and on which side of them the arena is.
    /// </summary>
    private static List<Gate> FindGates() {
        var fsms = Object.FindObjectsOfType<PlayMakerFSM>();
        var gateFsms = fsms.Where(fsm => fsm.FsmName == GateFsmName).ToList();
        if (gateFsms.Count == 0) {
            return [];
        }

        // The objects that close the gates are in the arena: the area that starts the fight, or the boss. They can still be
        // inactive, such as a boss that appears later
        var starts = Resources.FindObjectsOfTypeAll<PlayMakerFSM>()
            .Where(fsm => fsm.gameObject.scene.IsValid() && fsm.FsmName != GateFsmName && ClosesGates(fsm))
            .Select(GetCenter)
            .ToList();

        // With one gate on each side, the arena is between them
        var sideGates = gateFsms.Where(fsm => !IsFlat(fsm)).ToList();
        if (sideGates.Count == 2 &&
            Mathf.Abs(sideGates[0].transform.position.y - sideGates[1].transform.position.y) < 12f) {
            starts.Insert(0, (sideGates[0].transform.position + sideGates[1].transform.position) / 2f);
        } else {
            sideGates.Clear();
        }

        var gates = new List<Gate>();
        foreach (var fsm in gateFsms) {
            var collider = fsm.GetComponent<Collider2D>();
            if (!collider || starts.Count == 0) {
                continue;
            }

            var position = (Vector2) fsm.transform.position;
            var start = sideGates.Contains(fsm)
                ? starts[0]
                : starts.OrderBy(other => Vector2.Distance(position, other)).First();

            // Most gates close a path to the left or right, but some lie flat
            var isFlat = IsFlat(fsm);
            var inside = isFlat
                ? new Vector2(0, Mathf.Sign(start.y - position.y))
                : new Vector2(Mathf.Sign(start.x - position.x), 0);

            gates.Add(new Gate {
                Object = fsm.gameObject,
                Collider = collider,
                Sprite = fsm.GetComponent<tk2dSprite>(),
                Inside = inside,
                IsLocked = fsm.FsmVariables.FindFsmBool(StartClosedVariable)?.Value == true
            });

            Logger.Info($"Found arena gate '{fsm.name}' at {position}, arena: {inside}, flat: {isFlat}, start: {start}, locked: {gates[gates.Count - 1].IsLocked}");
        }

        return gates;
    }

    private static bool IsFlat(PlayMakerFSM gate) => Mathf.Abs(gate.transform.up.x) > 0.7f;

    private static bool ClosesGates(PlayMakerFSM fsm) => fsm.Fsm.States.Any(state => {
        return state.Actions.Any(action =>
            action is SendEventByName byName && byName.sendEvent?.Value == CloseEvent ||
            action is SendEvent { sendEvent: not null } send && send.sendEvent.Name == CloseEvent
        );
    });

    private static Vector2 GetCenter(PlayMakerFSM fsm) {
        var collider = fsm.GetComponent<Collider2D>();
        return collider && collider.enabled && fsm.gameObject.activeInHierarchy
            ? collider.bounds.center
            : fsm.transform.position;
    }
}
