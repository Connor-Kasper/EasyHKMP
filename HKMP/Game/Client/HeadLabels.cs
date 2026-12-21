// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Ui;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client;

/// <summary>
/// Keeps what the mod shows above the heads of players readable. The names, masks and emotes of players who stand close
/// are stacked instead of drawn over each other, and all of it is hidden while the game hides its own HUD, such as in
/// its menus, so it is never drawn over them.
/// </summary>
internal class HeadLabels {
    /// <summary>
    /// The names of the objects that the mod puts above the head of a player.
    /// </summary>
    private static readonly string[] ItemNames = ["Username", "Health", "Emote"];

    /// <summary>
    /// The space between two stacked players.
    /// </summary>
    private const float Gap = 0.1f;

    /// <summary>
    /// How fast a stack moves to its place, in units per second.
    /// </summary>
    private const float Speed = 10f;

    private readonly Dictionary<ushort, ClientPlayerData> _playerData;

    /// <summary>
    /// How far the things above the head of each player are moved up.
    /// </summary>
    private readonly Dictionary<Transform, float> _lifts = new();

    /// <summary>
    /// The place of each thing above a head, before it was moved.
    /// </summary>
    private readonly Dictionary<Transform, Vector3> _origins = new();

    private readonly List<Renderer> _renderers = [];
    private readonly List<Stack> _stacks = [];
    private readonly List<Stack> _pool = [];

    /// <summary>
    /// Texts above things that are not players, such as shades. They are only hidden with the HUD.
    /// </summary>
    private static readonly List<GameObject> Others = [];

    public HeadLabels(Dictionary<ushort, ClientPlayerData> playerData) {
        _playerData = playerData;
    }

    public void RegisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        // Our own name is kept and used again after reconnecting, so it must not stay lifted
        foreach (var pair in _origins) {
            if (pair.Key) {
                pair.Key.localPosition = pair.Value;
            }
        }

        _lifts.Clear();
        _origins.Clear();
    }

    private void OnUpdate() {
        // Our own player first, so that its name stays in place when others stand on the same floor
        var count = 0;
        var hero = HeroController.SilentInstance;
        if (hero) {
            AddStack(hero.transform, count++);
        }

        foreach (var player in _playerData.Values) {
            if (player.IsInLocalScene && player.PlayerContainer) {
                AddStack(player.PlayerContainer.transform, player.Id + 1);
            }
        }

        var isHidden = HudVisibility.IsSlidOut();
        foreach (var stack in _stacks) {
            stack.Measure(_renderers, !isHidden);
        }

        Others.RemoveAll(label => !label);
        foreach (var label in Others) {
            label.GetComponentsInChildren(_renderers);
            foreach (var renderer in _renderers) {
                renderer.enabled = !isHidden;
            }
        }

        // Hidden renderers have no size, so the stacks stay where they are
        if (isHidden) {
            _stacks.Clear();
            return;
        }

        // From the lowest up: each one goes above those placed already that it would cover. Nearly the same height
        // counts as the same, so that the order doesn't change all the time
        _stacks.Sort(StackOrder);
        _lifts.Clear();
        for (var i = 0; i < _stacks.Count; i++) {
            var stack = _stacks[i];
            if (!stack.HasBounds) {
                continue;
            }

            for (var moved = true; moved;) {
                moved = false;
                for (var j = 0; j < i; j++) {
                    var other = _stacks[j];
                    if (other.HasBounds && stack.Left < other.Right && other.Left < stack.Right &&
                        stack.Bottom + stack.Target < other.Top + other.Target &&
                        other.Bottom + other.Target < stack.Top + stack.Target) {
                        stack.Target = other.Top + other.Target + Gap - stack.Bottom;
                        moved = true;
                    }
                }
            }

            var lift = Mathf.MoveTowards(stack.Lift, stack.Target, Speed * Time.unscaledDeltaTime);
            _lifts[stack.Root] = lift;
            foreach (var item in stack.Items) {
                if (!_origins.TryGetValue(item, out var origin)) {
                    _origins[item] = origin = item.localPosition;
                }

                item.position = stack.Root.TransformPoint(origin) + Vector3.up * lift;
            }
        }

        _stacks.Clear();
        if (_origins.Count > 50) {
            foreach (var item in _origins.Keys.Where(item => !item).ToList()) {
                _origins.Remove(item);
            }
        }
    }

    /// <summary>
    /// Hide a text above something that is not a player with the HUD too.
    /// </summary>
    public static void AddOther(GameObject label) => Others.Add(label);

    private void AddStack(Transform root, int order) {
        if (_stacks.Count == _pool.Count) {
            _pool.Add(new Stack());
        }

        var stack = _pool[_stacks.Count];
        stack.Reset(root, order, _lifts.TryGetValue(root, out var lift) ? lift : 0f);
        _stacks.Add(stack);
    }

    private static readonly Comparison<Stack> StackOrder = (a, b) => {
        var height = Mathf.Round(a.Bottom * 2f).CompareTo(Mathf.Round(b.Bottom * 2f));
        return height != 0 ? height : a.Order.CompareTo(b.Order);
    };

    /// <summary>
    /// The things above the head of one player, and the space they take without being moved.
    /// </summary>
    private class Stack {
        public readonly List<Transform> Items = [];
        public Transform Root;
        public int Order;
        public float Lift, Target;
        public bool HasBounds;
        public float Left, Right, Bottom, Top;

        public void Reset(Transform root, int order, float lift) {
            (Root, Order, Lift, Target, HasBounds) = (root, order, lift, 0f, false);
            Items.Clear();
            // Find instead of reading the name of every child, which would make a new string each time
            foreach (var name in ItemNames) {
                var child = root.Find(name);
                if (child && child.gameObject.activeSelf) {
                    Items.Add(child);
                }
            }
        }

        /// <summary>
        /// Show or hide the things and find the space they take.
        /// </summary>
        public void Measure(List<Renderer> renderers, bool isShown) {
            foreach (var item in Items) {
                item.GetComponentsInChildren(renderers);
                foreach (var renderer in renderers) {
                    renderer.enabled = isShown;
                    if (isShown) {
                        Add(renderer.bounds);
                    }
                }
            }
        }

        private void Add(Bounds bounds) {
            var bottom = bounds.min.y - Lift;
            var top = bounds.max.y - Lift;
            if (!HasBounds) {
                (Left, Right, Bottom, Top, HasBounds) = (bounds.min.x, bounds.max.x, bottom, top, true);
                return;
            }

            (Left, Right) = (Mathf.Min(Left, bounds.min.x), Mathf.Max(Right, bounds.max.x));
            (Bottom, Top) = (Mathf.Min(Bottom, bottom), Mathf.Max(Top, top));
        }
    }
}
