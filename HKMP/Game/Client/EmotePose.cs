// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Networking.Packet.Data;
using UnityEngine;

namespace Hkmp.Game.Client;

/// <summary>
/// A player who acts out an emote with animations of the knight.
/// </summary>
internal class EmotePose {
    /// <summary>
    /// The animations of each emote, one after the other. Those with a time are shown that long, the others until they end.
    /// </summary>
    private static readonly Dictionary<Emote, (string Clip, float Time)[]> Poses = new() {
        { Emote.Happy, [("Collect Heart Piece End", 0.45f), ("Collect Heart Piece End", 0.45f), ("Collect Heart Piece End", 0.45f)] },
        { Emote.Laugh, [("Roar Lock", 2f)] },
        { Emote.Love, [("Sit Lean", 3f)] },
        { Emote.Surprised, [("Stun", 1f)] },
        { Emote.Help, [("Prostrate", 2.5f), ("Prostrate Rise", 0f)] },
        { Emote.Here, [("Lantern Idle", 3f)] },
        { Emote.Sad, [("LookDown", 3f), ("LookDownEnd", 0f)] },
        { Emote.Angry, [("Challenge Start", 2.2f), ("Challenge End", 0f)] },
        { Emote.Sleep, [("Sit Fall Asleep", 1.2f), ("Sitting Asleep", float.MaxValue)] }
    };

    private readonly tk2dSpriteAnimator _animator;
    private readonly (string Clip, float Time)[] _steps;
    private int _step = -1;
    private float _time;

    private EmotePose(tk2dSpriteAnimator animator, (string Clip, float Time)[] steps) {
        _animator = animator;
        _steps = steps;
    }

    /// <summary>
    /// Let a player act out an emote.
    /// </summary>
    /// <param name="player">The object with the knight.</param>
    /// <param name="emote">The emote.</param>
    /// <returns>The pose, or null if there is none for the emote.</returns>
    public static EmotePose Start(GameObject player, Emote emote) {
        var animator = player ? player.GetComponent<tk2dSpriteAnimator>() : null;
        if (!animator || !Poses.TryGetValue(emote, out var steps)) {
            return null;
        }

        var pose = new EmotePose(animator, steps);
        pose.Next();
        return pose;
    }

    /// <summary>
    /// Whether the knight still shows the animation of the emote, and not another one that was started since.
    /// </summary>
    public bool IsShown => _animator && _animator.CurrentClip != null && _animator.CurrentClip.name == _steps[_step].Clip;

    /// <summary>
    /// Continue with the animations.
    /// </summary>
    /// <returns>Whether it goes on.</returns>
    public bool Update() {
        if (!IsShown) {
            return false;
        }

        _time += Time.deltaTime;
        var time = _steps[_step].Time;
        return (time > 0f ? _time < time : _animator.Playing) || _step + 1 < _steps.Length && Next();
    }

    /// <summary>
    /// Let the knight stand again.
    /// </summary>
    public void Stop() {
        if (IsShown) {
            _animator.Play("Idle");
        }
    }

    private bool Next() {
        _step++;
        _time = 0f;
        if (_animator.GetClipByName(_steps[_step].Clip) == null) {
            return false;
        }

        _animator.PlayFromFrame(_steps[_step].Clip, 0);
        return true;
    }
}
