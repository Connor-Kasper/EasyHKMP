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
    /// The gates in dreams, such as those of the Lost Kin, are a different object with their own event.
    /// </summary>
    private const string DreamGateFsmName = "Control";
    private const string DreamCloseEvent = "DREAM GATE CLOSE";

    /// <summary>
    /// The floor of the dream of the Soul Tyrant closes again above the first player who drops down to the second part.
    /// </summary>
    private const string FloorGateFsmName = "Control2";
    private const string FloorCloseEvent = "PHASE 2";

    /// <summary>
    /// The Mantis Lords have no gates, but a cage that comes down over the whole arena, with a wall on each side and a roof.
    /// </summary>
    private const string CageFsmName = "Cage Control";
    private const string CageCloseEvent = "MLORD CAGE DOWN";

    /// <summary>
    /// How far the bars of a cage can be from the wall that they belong to.
    /// </summary>
    private const float CageBarDistance = 2f;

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
        /// The bars of a wall of a cage, with how visible they normally are.
        /// </summary>
        public List<KeyValuePair<SpriteRenderer, float>> Bars { get; set; } = [];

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
    /// The objects of all gates at the last search, also of those that are not the gate of a fight.
    /// </summary>
    private readonly HashSet<GameObject> _found = [];

    /// <summary>
    /// The positions of the locked doors that have opened.
    /// </summary>
    private readonly List<Vector2> _unlocked = [];

    /// <summary>
    /// The number of seconds between looking for other gates.
    /// </summary>
    private const float SearchInterval = 0.5f;

    /// <summary>
    /// How long to look for other gates after something happened that can switch them on.
    /// </summary>
    private const float SearchTime = 15f;

    private float _nextSearch;
    private float _searchEnd;

    /// <summary>
    /// Forget the gates, so they are searched for again.
    /// </summary>
    public void Clear() {
        _gates = null;
        _unlocked.Clear();
    }

    /// <summary>
    /// Make all gates solid again when disconnecting.
    /// </summary>
    public void Stop() {
        OnSceneLoaded();
        Clear();
    }

    /// <summary>
    /// Forget the gates but not which doors have opened, because the player can still be in the same room.
    /// </summary>
    public void OnSceneLoaded() {
        var hero = HeroController.SilentInstance;
        MakeSolid(hero ? hero.GetComponent<Collider2D>() : null);
        _gates = null;
    }

    /// <summary>
    /// Look for the gates again, because others can be there now.
    /// </summary>
    public void SearchAgain() => _searchEnd = Time.time + SearchTime;

    private void MakeSolid(Collider2D heroCollider) {
        foreach (var gate in (_gates ?? []).Where(gate => gate.Object && gate.Collider && heroCollider)) {
            SetPassable(gate, heroCollider, false);
        }
    }

    public void Update() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.instance;

        // Before the player has control, the objects of the new room are not all there yet
        if (!hero || gameManager.IsInSceneTransition || gameManager.gameState != GlobalEnums.GameState.PLAYING) {
            return;
        }

        // During a shadow dash, the body of the player is switched off and has no position
        var heroCollider = hero.GetComponent<Collider2D>();
        if (!heroCollider.enabled) {
            return;
        }

        if (_gates == null) {
            _gates = FindGates();
            SearchAgain();
            _nextSearch = Time.time + SearchInterval;
        } else if (Time.time < _searchEnd && Time.time >= _nextSearch) {
            _nextSearch = Time.time + SearchInterval;

            // The gates are switched off until the server says who simulates the room, which can take longer than entering it.
            // When someone else takes over the room, another object replaces each gate
            if (HasOtherGates()) {
                MakeSolid(heroCollider);
                _gates = FindGates();
            }
        }

        if (_gates.Count == 0) {
            return;
        }

        foreach (var gate in _gates.Where(gate => IsActive(gate) && gate.Collider)) {
            if (!gate.Collider.enabled) {
                // Once open, it closes like the gate of any other fight
                if (gate.IsLocked) {
                    gate.IsLocked = false;
                    _unlocked.Add(gate.Object.transform.position);
                }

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
                SetPassable(gate, heroCollider, distance <= Mathf.Abs(Vector2.Dot(size, gate.Inside)));
            }
        }
    }

    private static void SetPassable(Gate gate, Collider2D heroCollider, bool isPassable) {
        // The game forgets this when a collider is turned off, such as that of the player in a shadow dash
        if (Physics2D.GetIgnoreCollision(gate.Collider, heroCollider) != isPassable) {
            Physics2D.IgnoreCollision(gate.Collider, heroCollider, isPassable);
        }

        if (gate.IsPassable == isPassable) {
            return;
        }

        gate.IsPassable = isPassable;

        if (gate.Sprite) {
            var color = gate.Sprite.color;
            color.a = isPassable ? OpenAlpha : 1f;
            gate.Sprite.color = color;
        }

        foreach (var bar in gate.Bars.Where(bar => bar.Key)) {
            var color = bar.Key.color;
            color.a = isPassable ? bar.Value * OpenAlpha : bar.Value;
            bar.Key.color = color;
        }
    }

    private static bool IsActive(Gate gate) => gate.Object && gate.Object.activeInHierarchy;

    /// <summary>
    /// Whether there are gates that were not there at the last search.
    /// </summary>
    private bool HasOtherGates() =>
        Object.FindObjectsOfType<PlayMakerFSM>().Any(fsm => !_found.Contains(fsm.gameObject) && (IsGate(fsm) || IsCage(fsm)));

    /// <summary>
    /// Find all gates in the room, and on which side of them the arena is.
    /// </summary>
    private List<Gate> FindGates() {
        var fsms = Object.FindObjectsOfType<PlayMakerFSM>();
        var gateFsms = fsms.Where(IsGate).ToList();
        var cages = fsms.Where(IsCage).ToList();
        _found.Clear();
        _found.UnionWith(gateFsms.Concat(cages).Select(fsm => fsm.gameObject));

        var gates = cages.SelectMany(GetCageWalls).ToList();

        // The second part of the fight is always below them
        foreach (var fsm in gateFsms.Where(IsFloorGate)) {
            var collider = fsm.GetComponent<Collider2D>();
            if (!collider) {
                continue;
            }

            gates.Add(new Gate {
                Object = fsm.gameObject,
                Collider = collider,
                Sprite = fsm.GetComponent<tk2dSprite>(),
                Inside = Vector2.down
            });

            Logger.Info($"Found floor gate '{fsm.name}' at {(Vector2) fsm.transform.position}");
        }

        gateFsms.RemoveAll(IsFloorGate);
        if (gateFsms.Count == 0) {
            return gates;
        }

        // The objects that close the gates are in the arena: the area that starts the fight, or the boss. They can still be
        // inactive, such as a boss that appears later
        var starts = Resources.FindObjectsOfTypeAll<PlayMakerFSM>()
            .Where(fsm => fsm.gameObject.scene.IsValid() && !IsGate(fsm) && ClosesGates(fsm))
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
                IsLocked = fsm.FsmVariables.FindFsmBool(StartClosedVariable)?.Value == true &&
                           !_unlocked.Any(other => (other - position).sqrMagnitude < 0.01f)
            });

            Logger.Info($"Found arena gate '{fsm.name}' at {position}, arena: {inside}, flat: {isFlat}, start: {start}, locked: {gates[gates.Count - 1].IsLocked}");
        }

        return gates;
    }

    /// <summary>
    /// Get the walls and the roof of a cage. They are switched off until the cage is down.
    /// </summary>
    private static List<Gate> GetCageWalls(PlayMakerFSM cage) {
        // A collider that is switched off has no bounds, so this uses where it is on its object
        var walls = cage.GetComponentsInChildren<BoxCollider2D>(true)
            .Where(wall => !wall.isTrigger)
            .Select(wall => new { Collider = wall, Center = (Vector2) wall.transform.TransformPoint(wall.offset) })
            .ToList();
        if (walls.Count < 2) {
            return [];
        }

        // The arena is in the middle of the cage
        var middle = new Vector2(
            (walls.Min(wall => wall.Center.x) + walls.Max(wall => wall.Center.x)) / 2f,
            (walls.Min(wall => wall.Center.y) + walls.Max(wall => wall.Center.y)) / 2f
        );
        var bars = cage.GetComponentsInChildren<SpriteRenderer>(true);

        return walls.Select(wall => {
            var isRoof = wall.Collider.size.x > wall.Collider.size.y;
            var inside = isRoof
                ? new Vector2(0, Mathf.Sign(middle.y - wall.Center.y))
                : new Vector2(Mathf.Sign(middle.x - wall.Center.x), 0);

            Logger.Info($"Found wall of cage '{cage.name}' at {wall.Center}, arena: {inside}");

            return new Gate {
                Object = wall.Collider.gameObject,
                Collider = wall.Collider,
                Inside = inside,
                Bars = bars
                    .Where(bar => Mathf.Abs(Vector2.Dot((Vector2) bar.transform.position - wall.Center, inside)) < CageBarDistance)
                    .Select(bar => new KeyValuePair<SpriteRenderer, float>(bar, bar.color.a))
                    .ToList()
            };
        }).ToList();
    }

    private static bool IsFlat(PlayMakerFSM gate) => Mathf.Abs(gate.transform.up.x) > 0.7f;

    private static bool ClosesGates(PlayMakerFSM fsm) => fsm.Fsm.States.Any(state => {
        return state.Actions.Any(action =>
            action is SendEventByName byName && byName.sendEvent?.Value is (CloseEvent or DreamCloseEvent) ||
            action is SendEvent { sendEvent: not null } send && send.sendEvent.Name is (CloseEvent or DreamCloseEvent)
        );
    });

    private static bool IsGate(PlayMakerFSM fsm) =>
        fsm.FsmName == GateFsmName ||
        fsm.FsmName == DreamGateFsmName && fsm.Fsm.States.Any(state =>
            state.Transitions.Any(transition => transition.EventName == DreamCloseEvent)
        ) ||
        IsFloorGate(fsm);

    private static bool IsFloorGate(PlayMakerFSM fsm) =>
        fsm.FsmName == FloorGateFsmName && fsm.Fsm.States.Any(state =>
            state.Transitions.Any(transition => transition.EventName == FloorCloseEvent)
        );

    private static bool IsCage(PlayMakerFSM fsm) =>
        fsm.FsmName == CageFsmName && fsm.Fsm.States.Any(state =>
            state.Transitions.Any(transition => transition.EventName == CageCloseEvent)
        );

    private static Vector2 GetCenter(PlayMakerFSM fsm) {
        var collider = fsm.GetComponent<Collider2D>();
        return collider && collider.enabled && fsm.gameObject.activeInHierarchy
            ? collider.bounds.center
            : fsm.transform.position;
    }
}
