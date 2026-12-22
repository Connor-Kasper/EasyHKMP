using System.Collections.Generic;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component keeps the animations of the children of an entity the same for everyone. Only the animation of the
/// entity's own object is sent with each clip, and the actions of its FSMs that play a clip on a child are not repeated
/// for a player who arrives later. Examples are the vines of Flukemarm, which stayed calm for the other player for the
/// whole fight, and children that play their clips from their own FSMs.
/// For each child with a sprite animator: the clip it plays and a bit that changes each time a clip that plays once
/// starts again. It is sent only when that changes, and the server keeps the last state for players who arrive later.
/// Children that are entities themselves are left out.
internal class ChildAnimationComponent : EntityComponent {
    /// <summary>
    /// More animated children than this are not followed, to keep the check of each frame short.
    /// </summary>
    private const int MaxAnimators = 64;
    /// <summary>
    /// The value for an animator without a clip, or with a clip that does not fit in the value.
    /// </summary>
    private const byte NoClip = 0x7F;
    /// <summary>
    /// The bit that changes each time a clip that plays once starts again.
    /// </summary>
    private const byte RestartBit = 0x80;

    /// <summary>
    /// The sprite animators of the children of the host and client object, in the same order for everyone.
    /// </summary>
    private readonly List<HostClientPair<tk2dSpriteAnimator>> _animators = new();

    /// <summary>
    /// What was last sent or received: one byte for each animator, see <see cref="GetState"/>.
    /// </summary>
    private readonly byte[] _lastState;
    /// <summary>
    /// The frame that each animator of the host object was on at the last check, to see when a clip starts again.
    /// </summary>
    private readonly int[] _lastFrames;

    /// <summary>
    /// Whether the entity has animated children to follow.
    /// </summary>
    public bool HasAnimators => _animators.Count > 0;

    /// <summary>
    /// Children of the host object whose copies were taken out of the client object, which are left out.
    /// </summary>
    private readonly ICollection<Transform> _hostPartsWithoutCopy;

    public ChildAnimationComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        ICollection<Transform> hostPartsWithoutCopy
    ) : base(netClient, entityId, gameObject) {
        _hostPartsWithoutCopy = hostPartsWithoutCopy;
        AddAnimators(gameObject.Host.transform, gameObject.Client.transform);
        if (!HasAnimators) {
            return;
        }

        _lastState = new byte[_animators.Count];
        _lastFrames = new int[_animators.Count];
        for (var i = 0; i < _animators.Count; i++) {
            _lastState[i] = GetClipIndex(_animators[i].Host);
        }

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Collect the sprite animators of the children of the host and client object together, the same way as
    /// <see cref="ChildVisibilityComponent"/> pairs the children.
    /// </summary>
    private void AddAnimators(Transform host, Transform client) {
        var clientIndex = 0;
        for (var i = 0; i < host.childCount && _animators.Count < MaxAnimators; i++) {
            var hostChild = host.GetChild(i);
            if (EntityRegistry.TryGetEntry(hostChild.gameObject, out _) || _hostPartsWithoutCopy.Contains(hostChild) ||
                ChildVisibilityComponent.TakesPlayerAway(hostChild)) {
                continue;
            }

            var clientChild = ChildVisibilityComponent.FindSameChild(client, hostChild.name, ref clientIndex);
            if (clientChild == null) {
                continue;
            }

            var hostAnimator = hostChild.GetComponent<tk2dSpriteAnimator>();
            var clientAnimator = clientChild.GetComponent<tk2dSpriteAnimator>();
            if (hostAnimator != null && clientAnimator != null && hostAnimator.Library != null) {
                _animators.Add(new HostClientPair<tk2dSpriteAnimator> { Host = hostAnimator, Client = clientAnimator });
            }

            AddAnimators(hostChild, clientChild);
        }
    }

    /// <summary>
    /// The index of the clip that the given animator plays in its library, or <see cref="NoClip"/>.
    /// </summary>
    private static byte GetClipIndex(tk2dSpriteAnimator animator) {
        if (animator == null || animator.CurrentClip == null || animator.Library == null) {
            return NoClip;
        }

        var index = animator.Library.GetClipIdByName(animator.CurrentClip.name);
        return index is >= 0 and < NoClip ? (byte) index : NoClip;
    }

    /// <summary>
    /// Callback method to check for changes of the animations each frame.
    /// </summary>
    private void OnUpdate() {
        if (IsControlled || GameObject.Host == null) {
            return;
        }

        var changed = false;
        for (var i = 0; i < _animators.Count; i++) {
            var animator = _animators[i].Host;
            if (animator == null) {
                continue;
            }

            var restartBit = (byte) (_lastState[i] & RestartBit);
            var clipIndex = GetClipIndex(animator);
            var clip = animator.CurrentClip;
            // The animator gives no frame without a clip
            var frame = clip != null ? animator.CurrentFrame : 0;

            // A clip that plays once and started again, such as an attack of a part that is repeated
            if (clipIndex == (_lastState[i] & ~RestartBit) && clip != null && animator.Playing &&
                frame < _lastFrames[i] && clip.wrapMode == tk2dSpriteAnimationClip.WrapMode.Once) {
                restartBit ^= RestartBit;
            }

            _lastFrames[i] = frame;

            var state = (byte) (clipIndex | restartBit);
            if (state != _lastState[i]) {
                _lastState[i] = state;
                changed = true;
            }
        }

        if (!changed) {
            return;
        }

        var data = new EntityNetworkData {
            Type = EntityComponentType.ChildAnimation
        };
        data.Packet.Write((byte) _lastState.Length);
        foreach (var value in _lastState) {
            data.Packet.Write(value);
        }

        SendData(data);
    }

    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <summary>
    /// Called when we start to simulate the entity after the scene host left. The children of the host object were hidden
    /// until now and play no clip or their first one, so they go on with the clips of the copies, which nobody sees change.
    /// Only what changes after this is sent.
    /// </summary>
    public void TakeOver() {
        if (!HasAnimators) {
            return;
        }

        for (var i = 0; i < _animators.Count; i++) {
            var animator = _animators[i].Host;
            if (animator == null) {
                continue;
            }

            var copy = _animators[i].Client;
            if (copy != null && copy.CurrentClip != null) {
                var frozen = !copy.Playing || copy.Paused;

                animator.playAutomatically = false;
                animator.PlayFromFrame(copy.CurrentClip.name, copy.CurrentFrame);
                if (frozen) {
                    animator.Stop();
                }
            }

            _lastState[i] = (byte) (GetClipIndex(animator) | (_lastState[i] & RestartBit));
            _lastFrames[i] = animator.CurrentClip != null ? animator.CurrentFrame : 0;
        }
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        var length = data.Packet.ReadByte();
        if (!IsControlled || length != _lastState.Length) {
            return;
        }

        for (var i = 0; i < length; i++) {
            var state = data.Packet.ReadByte();
            var animator = _animators[i].Client;
            var clipIndex = state & ~RestartBit;
            if (animator == null || clipIndex == NoClip) {
                _lastState[i] = state;
                continue;
            }

            var clip = animator.Library.GetClipById(clipIndex);
            if (clip == null) {
                continue;
            }

            // A copy that was not active yet would otherwise play its first clip when it becomes active
            animator.playAutomatically = false;

            // Only what changed is played, so that a clip that an FSM action already started goes on
            if (animator.CurrentClip != clip) {
                animator.Play(clip);
            } else if (!alreadyInSceneUpdate && (state & RestartBit) != (_lastState[i] & RestartBit)) {
                animator.PlayFromFrame(0);
            }

            _lastState[i] = state;
        }
    }

    /// <inheritdoc />
    public override void Destroy() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }
}
