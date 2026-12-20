// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Hkmp.Networking.Packet.Data;
using UnityEngine;

namespace Hkmp.Game.Client;

/// <summary>
/// A player who acts out an emote with animations of the knight.
/// </summary>
internal class EmotePose {
    /// <summary>
    /// The name of the animation in which the knight jumps for joy. The game does not have it, it is made by <see cref="MakeCheer"/>.
    /// </summary>
    private const string Cheer = "HKMP Cheer";

    /// <summary>
    /// The animations of each emote, one after the other. Those with a time are shown that long, the others until they end.
    /// </summary>
    private static readonly Dictionary<Emote, (string Clip, float Time)[]> Poses = new() {
        { Emote.Happy, [(Cheer, 0f)] },
        { Emote.Laugh, [("Roar Lock", 2f)] },
        { Emote.Love, [("Sit Lean", 3f)] },
        { Emote.Surprised, [("Stun", 1f)] },
        { Emote.Help, [("Prostrate", 2.5f), ("Prostrate Rise", 0f)] },
        { Emote.Here, [("Lantern Idle", 3f)] },
        { Emote.Sad, [("LookDown", 3f), ("LookDownEnd", 0f)] },
        { Emote.Angry, [("Challenge Start", 2.2f), ("Challenge End", 0f)] },
        { Emote.Sleep, [("Sit Fall Asleep", 1.2f), ("Sitting Asleep", float.MaxValue)] }
    };

    /// <summary>
    /// How much lower each picture of an animation has to be for the feet to touch the ground. Some are made for a bench.
    /// </summary>
    private static readonly Dictionary<string, float[]> Heights = new() {
        { "Sit Lean", [0f, 0.31f, 0.22f] },
        { "Sit Fall Asleep", [0.25f, 0.25f] },
        { "Sitting Asleep", [0.25f] },
        { "Stun", [0.09f] }
    };

    /// <summary>
    /// The lowered copies of the animations.
    /// </summary>
    private static readonly ConditionalWeakTable<tk2dSpriteAnimationClip, tk2dSpriteAnimationClip> LoweredClips = new();

    /// <summary>
    /// The animations in which the knight jumps for joy, by the standing animation of the same knight.
    /// </summary>
    private static readonly ConditionalWeakTable<tk2dSpriteAnimationClip, tk2dSpriteAnimationClip> CheerClips = new();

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
        var name = _steps[_step].Clip;
        var clip = _animator.GetClipByName(name == Cheer ? "Idle" : name);
        if (clip == null) {
            return false;
        }

        if (name == Cheer) {
            clip = CheerClips.GetValue(clip, idle => MakeCheer(idle, _animator));
        } else if (Heights.ContainsKey(name)) {
            clip = LoweredClips.GetValue(clip, Lower);
        }

        _animator.PlayFromFrame(clip, 0);
        return true;
    }

    /// <summary>
    /// Copy an animation so that the knight stands on the ground in it. The copied pictures use the same material, so that
    /// they also have the skin of the player.
    /// </summary>
    private static tk2dSpriteAnimationClip Lower(tk2dSpriteAnimationClip clip) {
        var heights = Heights[clip.name];
        var copy = new tk2dSpriteAnimationClip(clip);

        for (var i = 0; i < copy.frames.Length; i++) {
            var frame = copy.frames[i];
            var height = heights[System.Math.Min(i, heights.Length - 1)];
            if (height == 0f) {
                continue;
            }

            var collection = frame.spriteCollection.inst;
            var offset = new Vector3(0f, -height);
            var sprite = (tk2dSpriteDefinition) CloneMethod.Invoke(collection.spriteDefinitions[frame.spriteId], null);
            sprite.positions = sprite.positions.Select(position => position + offset).ToArray();
            sprite.boundsData = [sprite.boundsData[0] + offset, sprite.boundsData[1]];
            sprite.untrimmedBoundsData = [sprite.untrimmedBoundsData[0] + offset, sprite.untrimmedBoundsData[1]];

            frame.spriteId = collection.spriteDefinitions.Length;
            collection.spriteDefinitions = collection.spriteDefinitions.Append(sprite).ToArray();
        }

        return copy;
    }

    /// <summary>
    /// Make the animation of a knight who faces the player and hops three times with the cloak thrown open.
    /// </summary>
    private static tk2dSpriteAnimationClip MakeCheer(tk2dSpriteAnimationClip idle, tk2dSpriteAnimator animator) {
        const int hops = 3;
        const int airFrames = 22;
        const int landFrames = 5;
        const float height = 0.6f;

        var land = animator.GetClipByName("Collect Heart Piece End").frames;
        var air = animator.GetClipByName("Scream").frames;
        var ground = GetSprite(idle.frames[0]).positions.Min(position => position.y);
        var frames = new List<tk2dSpriteAnimationFrame>();
        var added = new Dictionary<(tk2dSpriteAnimationFrame, float, float), tk2dSpriteAnimationFrame>();
        var sprites = new Dictionary<tk2dSpriteCollectionData, List<tk2dSpriteDefinition>>();

        void Land(int count) {
            for (var i = 0; i < count; i++) {
                // Goes down and comes up again
                Add(land[0], 0f, 1f - 0.14f * Mathf.Sin(Mathf.PI * (i + 1f) / (count + 1f)));
            }
        }

        for (var hop = 0; hop < hops; hop++) {
            Land(landFrames);

            for (var i = 0; i < airFrames; i++) {
                var time = (i + 1f) / (airFrames + 1f);
                // The first picture of the animation is only a blur
                Add(air[1 + i / 4 % (air.Length - 1)], 4f * height * time * (1f - time), 1f);
            }
        }

        Land(landFrames);

        // Turn to the side again
        foreach (var frame in land.Skip(1)) {
            for (var i = 0; i < 5; i++) {
                Add(frame, 0f, 1f);
            }
        }

        foreach (var pair in sprites) {
            pair.Key.spriteDefinitions = pair.Key.spriteDefinitions.Concat(pair.Value).ToArray();
        }

        return new tk2dSpriteAnimationClip {
            name = Cheer,
            fps = 60f,
            wrapMode = tk2dSpriteAnimationClip.WrapMode.Once,
            frames = frames.ToArray()
        };

        // Show a picture with the feet at the given height, and that much taller. The hops share their pictures
        void Add(tk2dSpriteAnimationFrame source, float feet, float tall) {
            if (!added.TryGetValue((source, feet, tall), out var frame)) {
                var collection = source.spriteCollection.inst;
                var sprite = (tk2dSpriteDefinition) CloneMethod.Invoke(GetSprite(source), null);
                var bottom = sprite.positions.Min(position => position.y);
                Vector3 Move(Vector3 position) =>
                    new(position.x / tall, ground + feet + (position.y - bottom) * tall, position.z);

                sprite.positions = sprite.positions.Select(Move).ToArray();
                sprite.boundsData = MoveBounds(sprite.boundsData);
                sprite.untrimmedBoundsData = MoveBounds(sprite.untrimmedBoundsData);
                Vector3[] MoveBounds(Vector3[] bounds) =>
                    [Move(bounds[0]), new Vector3(bounds[1].x / tall, bounds[1].y * tall, bounds[1].z)];

                if (!sprites.TryGetValue(collection, out var list)) {
                    sprites[collection] = list = [];
                }

                frame = new tk2dSpriteAnimationFrame {
                    spriteCollection = source.spriteCollection,
                    spriteId = collection.spriteDefinitions.Length + list.Count
                };
                list.Add(sprite);
                added[(source, feet, tall)] = frame;
            }

            frames.Add(frame);
        }
    }

    private static tk2dSpriteDefinition GetSprite(tk2dSpriteAnimationFrame frame) =>
        frame.spriteCollection.inst.spriteDefinitions[frame.spriteId];

    private static readonly MethodInfo CloneMethod =
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
}
