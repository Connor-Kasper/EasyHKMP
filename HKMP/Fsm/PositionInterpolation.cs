// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
// Rewritten for Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using UnityEngine;

namespace Hkmp.Fsm;

/// <summary>
/// MonoBehaviour that moves an object smoothly between the positions that are received. Positions arrive at a different
/// pace than the game draws frames, so the object is shown a few hundredths of a second in the past, where the positions
/// before and after are both known.
/// </summary>
internal class PositionInterpolation : MonoBehaviour {
    /// <summary>
    /// A position further away than this is a teleport or a new room, so the object jumps there immediately.
    /// </summary>
    private const float TeleportDistance = 6f;

    /// <summary>
    /// The shortest and longest time in seconds that the object is behind.
    /// </summary>
    private const float MinDelay = 0.02f;
    private const float MaxDelay = 0.12f;

    /// <summary>
    /// If no position arrives for this many seconds, the object stood still.
    /// </summary>
    private const float StillTime = 0.15f;

    /// <summary>
    /// How many seconds after the last position the object can still be taken over with its velocity.
    /// </summary>
    private const float MaxVelocityAge = 5f;

    /// <summary>
    /// The received positions with the time at which they arrived.
    /// </summary>
    private readonly List<(float Time, Vector3 Position)> _positions = [];

    /// <summary>
    /// The average time between two positions, and how much that varies.
    /// </summary>
    private float _interval = 1f / 60f;
    private float _variation;

    /// <summary>
    /// The latest position that was received, which the object may still be on its way to.
    /// </summary>
    public Vector3 Target => _positions.Count > 0 ? _positions[_positions.Count - 1].Position : transform.localPosition;

    /// <summary>
    /// How fast the object moved when the latest position arrived, and when that was.
    /// </summary>
    private Vector3 _velocity;
    private float _velocityTime;

    /// <summary>
    /// How fast the object moves, from the latest positions that were received. The last position arrives a second time when
    /// the object stops. If that didn't happen, it was still moving when the player who simulated it left, even if that is a
    /// moment ago.
    /// </summary>
    public Vector3 Velocity => Time.unscaledTime - _velocityTime > MaxVelocityAge ? Vector3.zero : _velocity;

    public void OnDisable() {
        if (_positions.Count > 0) {
            MoveTo(Target);
        }

        _positions.Clear();
        _velocity = Vector3.zero;
    }

    /// <summary>
    /// Set the new position to move to.
    /// </summary>
    /// <param name="newPosition">The new position as Vector3.</param>
    public void SetNewPosition(Vector3 newPosition) {
        var now = Time.unscaledTime;

        // The same position again means that the object stopped there
        if (_positions.Count > 0 && (Vector2) newPosition == (Vector2) Target) {
            _velocity = Vector3.zero;
            return;
        }

        if (!isActiveAndEnabled || ((Vector2) (newPosition - Target)).sqrMagnitude > TeleportDistance * TeleportDistance) {
            _positions.Clear();
            _velocity = Vector3.zero;
            transform.localPosition = newPosition;

            if (isActiveAndEnabled) {
                _positions.Add((now, newPosition));
            }

            return;
        }

        // Only the movement in the plane is smooth, the depth changes at once
        var current = transform.localPosition;
        transform.localPosition = new Vector3(current.x, current.y, newPosition.z);

        if (_positions.Count == 0) {
            _positions.Add((now - _interval, transform.localPosition));
        } else {
            var last = _positions[_positions.Count - 1];
            var elapsed = now - last.Time;

            if (elapsed > StillTime) {
                // Positions are only sent when they change. Start moving from now instead of from long ago
                _positions.Add((now - _interval, last.Position));
            } else if (elapsed > 0f) {
                _variation = Mathf.Lerp(_variation, Mathf.Abs(elapsed - _interval), 0.1f);
                _interval = Mathf.Lerp(_interval, elapsed, 0.1f);
            }
        }

        _positions.Add((now, newPosition));

        var first = _positions[0];
        if (now > first.Time) {
            _velocity = (newPosition - first.Position) / (now - first.Time);
            _velocityTime = now;
        }
    }

    public void Update() {
        if (_positions.Count == 0) {
            return;
        }

        var time = Time.unscaledTime - Mathf.Clamp(_interval + _variation * 2f, MinDelay, MaxDelay);

        // Drop what lies in the past, but keep the position to come from
        while (_positions.Count > 1 && _positions[1].Time <= time) {
            _positions.RemoveAt(0);
        }

        var from = _positions[0];
        if (_positions.Count == 1) {
            MoveTo(from.Position);
            return;
        }

        var to = _positions[1];
        MoveTo(Vector3.Lerp(
            from.Position,
            to.Position,
            Mathf.InverseLerp(from.Time, to.Time, time)
        ));
    }

    /// <summary>
    /// Move the object, but keep its depth, which something else can have changed since the position arrived.
    /// </summary>
    private void MoveTo(Vector3 position) =>
        transform.localPosition = new Vector3(position.x, position.y, transform.localPosition.z);
}
