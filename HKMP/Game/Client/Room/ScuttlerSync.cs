// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Animation;
using Hkmp.Fsm;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Shows the same lifeblood creatures to everyone. The game of the player that opened the cocoon lets them run around and
/// sends where they are. When anyone pops one, it pops for everyone and everyone in the room gets its mask.
/// </summary>
internal class ScuttlerSync {
    /// <summary>
    /// The time in seconds between two positions.
    /// </summary>
    private const float SendInterval = 1f / 30f;

    /// <summary>
    /// The number of values that describe a creature, see <see cref="GetState" />.
    /// </summary>
    private const int StateLength = 6;

    /// <summary>
    /// The game does not give a mask to a player that is further away than this.
    /// </summary>
    private const float HealDistance = 40f;

    /// <summary>
    /// A lifeblood creature in the current room.
    /// </summary>
    private class Scuttler {
        public int Key { get; set; }
        public ScuttlerControl Control { get; set; }

        /// <summary>
        /// The player whose game moves it, or null for the local player.
        /// </summary>
        public ushort? Owner { get; set; }
    }

    private readonly Action<RoomEvent> _send;
    private readonly RoomObjects _roomObjects;
    private readonly List<Scuttler> _scuttlers = [];

    /// <summary>
    /// The creatures that come out of the cocoon that is being opened here.
    /// </summary>
    private List<ScuttlerControl> _opened;

    /// <summary>
    /// Whether an event of another player is being applied, which should not be sent again.
    /// </summary>
    private bool _isApplying;

    private float _nextSend;

    public ScuttlerSync(Action<RoomEvent> send, RoomObjects roomObjects) {
        _send = send;
        _roomObjects = roomObjects;
    }

    public void RegisterHooks() {
        On.HealthCocoon.OnTriggerEnter2D += OnHitCocoon;
        On.HealthCocoon.FlingObjects += OnFlingObjects;
        On.ScuttlerControl.Hit += OnHitScuttler;
    }

    public void DeregisterHooks() {
        On.HealthCocoon.OnTriggerEnter2D -= OnHitCocoon;
        On.HealthCocoon.FlingObjects -= OnFlingObjects;
        On.ScuttlerControl.Hit -= OnHitScuttler;

        Clear();
    }

    /// <summary>
    /// Forget the creatures of the previous room.
    /// </summary>
    public void Clear() => _scuttlers.Clear();

    private void OnHitCocoon(On.HealthCocoon.orig_OnTriggerEnter2D orig, HealthCocoon self, Collider2D collision) {
        // Only the game of the player that opens the cocoon decides what comes out
        if (!_isApplying && collision.GetComponentInParent<RemoteNail>()) {
            return;
        }

        _opened = [];
        orig(self, collision);

        if (_isApplying || _opened.Count == 0 || !_roomObjects.TryGetKey(self, out var cocoonKey)) {
            return;
        }

        for (var i = 0; i < _opened.Count; i++) {
            _scuttlers.Add(new Scuttler { Key = unchecked(cocoonKey + i + 1), Control = _opened[i] });
        }

        _send.Invoke(new RoomEvent {
            Type = RoomEventType.CocoonOpen,
            Key = cocoonKey,
            Values = _opened.SelectMany(GetState).ToArray()
        });
    }

    private void OnFlingObjects(On.HealthCocoon.orig_FlingObjects orig, HealthCocoon self, HealthCocoon.FlingPrefab fling) {
        var before = new HashSet<ScuttlerControl>(Object.FindObjectsOfType<ScuttlerControl>());

        orig(self, fling);

        _opened?.AddRange(Object.FindObjectsOfType<ScuttlerControl>()
            .Where(scuttler => scuttler.healthScuttler && !before.Contains(scuttler)));
    }

    private void OnHitScuttler(On.ScuttlerControl.orig_Hit orig, ScuttlerControl self, HitInstance damageInstance) {
        var wasAlive = RoomObjects.Get<bool>(self, "alive");

        orig(self, damageInstance);

        var scuttler = _scuttlers.FirstOrDefault(s => s.Control == self);
        if (scuttler == null || !wasAlive || RoomObjects.Get<bool>(self, "alive")) {
            return;
        }

        _scuttlers.Remove(scuttler);

        if (!_isApplying) {
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.ScuttlerPop,
                Key = scuttler.Key,
                Values = [damageInstance.Direction, (int) damageInstance.AttackType]
            });
        }
    }

    /// <summary>
    /// Another player opened a cocoon.
    /// </summary>
    public void ApplyOpen(RoomEvent roomEvent) {
        if (!_roomObjects.TryGet(roomEvent.Key, out var component) || component is not HealthCocoon cocoon ||
            RoomObjects.Get<bool>(cocoon, "activated")) {
            return;
        }

        // Open it here as well, with the number of creatures that came out there
        var amount = roomEvent.Values.Length / StateLength;
        foreach (var fling in cocoon.flingPrefabs) {
            if (fling.prefab && fling.prefab.GetComponent<ScuttlerControl>()) {
                fling.minAmount = fling.maxAmount = amount;
                amount = 0;
            }
        }

        _isApplying = true;
        try {
            RoomObjects.Call(cocoon, "OnTriggerEnter2D", RoomObjects.GetSlash());
        } finally {
            _isApplying = false;
        }

        for (var i = 0; i < _opened.Count; i++) {
            var control = _opened[i];
            if ((i + 1) * StateLength > roomEvent.Values.Length) {
                control.gameObject.SetActive(false);
                continue;
            }

            var scuttler = new Scuttler {
                Key = unchecked(roomEvent.Key + i + 1),
                Control = control,
                Owner = roomEvent.PlayerId
            };
            _scuttlers.Add(scuttler);

            SetControlled(scuttler, true);
            SetState(scuttler, roomEvent.Values, i * StateLength);
        }
    }

    /// <summary>
    /// Another player sent where their creature is.
    /// </summary>
    public void ApplyMove(RoomEvent roomEvent) {
        var scuttler = _scuttlers.FirstOrDefault(s => s.Key == roomEvent.Key);
        if (scuttler is { Owner: not null } && scuttler.Control && roomEvent.Values.Length >= StateLength) {
            SetState(scuttler, roomEvent.Values, 0);
        }
    }

    /// <summary>
    /// Another player popped a creature.
    /// </summary>
    public void ApplyPop(RoomEvent roomEvent) {
        var scuttler = _scuttlers.FirstOrDefault(s => s.Key == roomEvent.Key);
        if (scuttler == null || !scuttler.Control || roomEvent.Values.Length < 2) {
            return;
        }

        // New ones cannot be hit for a moment, but this one was
        RoomObjects.Set(scuttler.Control, "activateTime", 0f);

        var distance = Vector2.Distance(
            scuttler.Control.transform.position,
            HeroController.instance.transform.position
        );
        if (distance > HealDistance) {
            MonoBehaviourUtil.Instance.StartCoroutine(Heal());
        }

        _isApplying = true;
        try {
            scuttler.Control.Hit(new HitInstance {
                Source = scuttler.Control.gameObject,
                AttackType = (AttackTypes) (int) roomEvent.Values[1],
                Direction = roomEvent.Values[0],
                DamageDealt = 1,
                Multiplier = 1f,
                MagnitudeMultiplier = 1f
            });
        } finally {
            _isApplying = false;
        }

        return;

        static IEnumerator Heal() {
            yield return new WaitForSeconds(1.2f);
            EventRegister.SendEvent("ADD BLUE HEALTH");
        }
    }

    /// <summary>
    /// If the player whose game moves creatures leaves, they run by themselves for everyone that is left.
    /// </summary>
    public void OnPlayerLeave(ushort id) {
        foreach (var scuttler in _scuttlers.Where(s => s.Owner == id && s.Control)) {
            scuttler.Owner = null;
            SetControlled(scuttler, false);
        }
    }

    /// <summary>
    /// Send the positions of the creatures that this game moves.
    /// </summary>
    public void Update() {
        if (_scuttlers.Count == 0 || Time.unscaledTime < _nextSend) {
            return;
        }

        _nextSend = Time.unscaledTime + SendInterval;
        _scuttlers.RemoveAll(s => !s.Control || !s.Control.gameObject.activeSelf);

        foreach (var scuttler in _scuttlers.Where(s => s.Owner == null)) {
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.ScuttlerMove,
                Key = scuttler.Key,
                Values = GetState(scuttler.Control)
            });
        }
    }

    /// <summary>
    /// Get the position, size, rotation and animation of a creature.
    /// </summary>
    private static float[] GetState(ScuttlerControl control) {
        var transform = control.transform;
        var position = transform.position;
        var scale = transform.localScale;
        var animator = control.GetComponent<tk2dSpriteAnimator>();

        return [
            position.x,
            position.y,
            scale.x,
            scale.y,
            transform.eulerAngles.z,
            animator && animator.CurrentClip != null ? animator.GetClipIdByName(animator.CurrentClip.name) : -1f
        ];
    }

    /// <summary>
    /// Apply the values of <see cref="GetState" />.
    /// </summary>
    private static void SetState(Scuttler scuttler, float[] values, int start) {
        var transform = scuttler.Control.transform;

        // The creatures belong to the cocoon, and the interpolation uses the position in relation to that
        var position = new Vector3(values[start], values[start + 1], transform.position.z);
        transform.GetComponent<PositionInterpolation>().SetNewPosition(
            transform.parent ? transform.parent.InverseTransformPoint(position) : position
        );
        transform.localScale = new Vector3(values[start + 2], values[start + 3], transform.localScale.z);
        transform.eulerAngles = new Vector3(0f, 0f, values[start + 4]);

        var clip = (int) values[start + 5];
        var animator = scuttler.Control.GetComponent<tk2dSpriteAnimator>();
        if (!animator || clip < 0 || clip >= animator.Library.clips.Length) {
            return;
        }

        var name = animator.Library.clips[clip].name;
        if (animator.CurrentClip == null || animator.CurrentClip.name != name) {
            animator.Play(name);
        }
    }

    /// <summary>
    /// Set whether a creature is moved by another player.
    /// </summary>
    private static void SetControlled(Scuttler scuttler, bool isControlled) {
        var control = scuttler.Control;

        if (isControlled) {
            control.gameObject.AddComponent<PositionInterpolation>();
        } else {
            Object.Destroy(control.GetComponent<PositionInterpolation>());
        }

        control.enabled = !isControlled;

        var body = control.GetComponent<Rigidbody2D>();
        if (body) {
            body.velocity = Vector2.zero;
            body.isKinematic = isControlled;
        }
    }
}
