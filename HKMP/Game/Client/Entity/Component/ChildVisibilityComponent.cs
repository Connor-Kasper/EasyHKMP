using System.Collections.Generic;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component keeps the children of an entity the same for everyone: the parts that are drawn and the parts that hurt
/// the player. The FSMs of a copy don't run, so a child that the game changes in another way than the actions that are
/// sent, or that was changed before another player arrived (the start of a fight), would otherwise stay as it was when
/// the room was loaded. Examples are the knight that Nosk pretends to be, which stayed visible, and the body of Gruz Mother,
/// which could not hurt a player who entered later.
/// For each such child: whether it is active, whether its renderer and colliders are enabled, the damage it deals and
/// which way it faces (the sign of its horizontal scale, which its own FSM can choose at random, as the spikes of Grimm do).
/// Children that are entities themselves are left out. The server keeps the last state for players who arrive later.
internal class ChildVisibilityComponent : EntityComponent {
    /// <summary>
    /// More parts than this are not followed, to keep the check of each frame short.
    /// </summary>
    private const int MaxParts = 120;
    /// <summary>
    /// More colliders of a part than this are not followed, so that its flags fit in a byte.
    /// </summary>
    private const int MaxColliders = 6;
    /// <summary>
    /// The bit of the second byte of a part that says that it faces the other way. The rest is the damage it deals, which
    /// is never this high.
    /// </summary>
    private const byte FlippedBit = 0x80;

    /// <summary>
    /// A child of the host object and the same child of the client object, with the components that are followed.
    /// </summary>
    private class Part {
        public HostClientPair<GameObject> Object;
        public HostClientPair<Renderer> Renderer;
        public HostClientPair<Collider2D[]> Colliders;
        public HostClientPair<DamageHero> DamageHero;
    }

    /// <summary>
    /// The parts, in the same order for everyone, because the client object is a copy of the host object.
    /// </summary>
    private readonly List<Part> _parts = new();

    /// <summary>
    /// What was last sent: two bytes for each part, see <see cref="GetState"/>. At first it is how the room was loaded,
    /// which is also how the copies of the other players start.
    /// </summary>
    private byte[] _lastState;
    private byte[] _newState;

    /// <summary>
    /// Whether the entity has parts to follow.
    /// </summary>
    public bool HasParts => _parts.Count > 0;

    /// <summary>
    /// Children of the host object whose copies were taken out of the client object, which are left out.
    /// </summary>
    private readonly ICollection<Transform> _hostPartsWithoutCopy;

    public ChildVisibilityComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        ICollection<Transform> hostPartsWithoutCopy
    ) : base(netClient, entityId, gameObject) {
        _hostPartsWithoutCopy = hostPartsWithoutCopy;
        AddParts(gameObject.Host.transform, gameObject.Client.transform);
        if (!HasParts) {
            return;
        }

        _lastState = new byte[_parts.Count * 2];
        _newState = new byte[_parts.Count * 2];
        GetState(_lastState);

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Collect the children of the host and client object together that draw something or hurt the player, and the
    /// children that contain such children. The client object is a copy, so its children are in the same order.
    /// </summary>
    /// <returns>Whether something under the given objects was collected.</returns>
    private bool AddParts(Transform host, Transform client) {
        var any = false;
        var clientIndex = 0;
        for (var i = 0; i < host.childCount && _parts.Count < MaxParts; i++) {
            var hostChild = host.GetChild(i);
            if (EntityRegistry.TryGetEntry(hostChild.gameObject, out _) || _hostPartsWithoutCopy.Contains(hostChild)) {
                continue;
            }

            var clientChild = FindSameChild(client, hostChild.name, ref clientIndex);
            if (clientChild == null) {
                continue;
            }

            var index = _parts.Count;
            var part = new Part {
                Object = new HostClientPair<GameObject> { Host = hostChild.gameObject, Client = clientChild.gameObject },
                Renderer = new HostClientPair<Renderer> { Host = GetRenderer(hostChild), Client = GetRenderer(clientChild) },
                Colliders = new HostClientPair<Collider2D[]> {
                    Host = hostChild.GetComponents<Collider2D>(), Client = clientChild.GetComponents<Collider2D>()
                },
                DamageHero = new HostClientPair<DamageHero> {
                    Host = hostChild.GetComponent<DamageHero>(), Client = clientChild.GetComponent<DamageHero>()
                }
            };
            _parts.Add(part);

            var hurts = part.DamageHero.Host != null || FSMUtility.ContainsFSM(hostChild.gameObject, "damages_hero");
            if (AddParts(hostChild, clientChild) | part.Renderer.Host != null | hurts) {
                any = true;
            } else {
                // Nothing to see or to be hurt by in it, and nothing under it was kept
                _parts.RemoveAt(index);
            }
        }

        return any;
    }

    /// <summary>
    /// The child of the client object with the given name, looking from the given index on, which is moved past it. The
    /// children of the copy are in the same order as those of the host object, but the copy can lack some, such as
    /// one that an FSM of the copy took out when it was made (the camera lock of Soul Tyrant), and have more at the end,
    /// such as a corpse that its pool made right away. Matching by place only would then pair the wrong children.
    /// </summary>
    /// <returns>The child, or null if there is no such child.</returns>
    public static Transform FindSameChild(Transform client, string name, ref int index) {
        for (var j = index; j < client.childCount; j++) {
            var child = client.GetChild(j);
            if (child.name == name) {
                index = j + 1;
                return child;
            }
        }

        return null;
    }

    /// <summary>
    /// The renderer of a sprite on the given object, if any. Particles are left out.
    /// </summary>
    private static Renderer GetRenderer(Transform transform) {
        var renderer = transform.GetComponent<Renderer>();
        return renderer is MeshRenderer or SpriteRenderer ? renderer : null;
    }

    /// <summary>
    /// Writes the state of the parts of the host object into the given array, two bytes for each. The first has flags:
    /// active, renderer enabled and each collider enabled. The second is the damage it deals, and whether it is flipped.
    /// </summary>
    private void GetState(byte[] state) {
        for (var i = 0; i < _parts.Count; i++) {
            var part = _parts[i];
            var host = part.Object.Host;
            if (host == null) {
                // A destroyed part is gone, so it counts as hidden: inactive, nothing enabled, no damage. Leaving its slot
                // as it was would let the two arrays, which are swapped after each send, differ in it forever, and its last
                // two states would then be sent each frame
                state[i * 2] = 0;
                state[i * 2 + 1] = 0;
                continue;
            }

            var flags = host.activeSelf ? 1 : 0;
            if (part.Renderer.Host != null && part.Renderer.Host.enabled) {
                flags |= 2;
            }

            var colliders = part.Colliders.Host;
            for (var j = 0; j < colliders.Length && j < MaxColliders; j++) {
                if (colliders[j] != null && colliders[j].enabled) {
                    flags |= 4 << j;
                }
            }

            state[i * 2] = (byte) flags;
            var damage = part.DamageHero.Host != null ? part.DamageHero.Host.damageDealt & ~FlippedBit : 0;
            state[i * 2 + 1] = (byte) (host.transform.localScale.x < 0f ? damage | FlippedBit : damage);
        }
    }

    /// <summary>
    /// Callback method to check for changes of the parts each frame.
    /// </summary>
    private void OnUpdate() {
        if (IsControlled) {
            KeepFacing();
            return;
        }

        if (GameObject.Host == null) {
            return;
        }

        GetState(_newState);
        var changed = false;
        for (var i = 0; i < _newState.Length && !changed; i++) {
            changed = _newState[i] != _lastState[i];
        }

        if (!changed) {
            return;
        }

        (_lastState, _newState) = (_newState, _lastState);

        var data = new EntityNetworkData {
            Type = EntityComponentType.ChildVisibility
        };
        data.Packet.Write((ushort) _lastState.Length);
        foreach (var value in _lastState) {
            data.Packet.Write(value);
        }

        SendData(data);
    }

    /// <inheritdoc />
    /// <summary>
    /// Turns the parts of the client object back if their own FSMs turned them the other way than they face on the computer
    /// that simulates the entity.
    /// </summary>
    private void KeepFacing() {
        for (var i = 0; i < _parts.Count; i++) {
            var client = _parts[i].Object.Client;
            if (client != null && client.activeSelf) {
                SetFlipped(client, (_lastState[i * 2 + 1] & FlippedBit) != 0);
            }
        }
    }

    /// <summary>
    /// Makes the given object face the other way than its scale says by default, or not.
    /// </summary>
    private static void SetFlipped(GameObject gameObject, bool flipped) {
        var scale = gameObject.transform.localScale;
        if (scale.x < 0f != flipped && scale.x != 0f) {
            gameObject.transform.localScale = new Vector3(-scale.x, scale.y, scale.z);
        }
    }

    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        var length = data.Packet.ReadUShort();
        if (!IsControlled || length != _lastState.Length) {
            return;
        }

        for (var i = 0; i < length; i++) {
            _lastState[i] = data.Packet.ReadByte();
        }

        for (var i = 0; i < _parts.Count; i++) {
            var part = _parts[i];
            var flags = _lastState[i * 2];
            var damage = _lastState[i * 2 + 1];

            // The host object gets it too, for when this player takes over the entity
            Apply(part, part.Object.Host, part.Renderer.Host, part.Colliders.Host, part.DamageHero.Host, flags, damage);
            Apply(part, part.Object.Client, part.Renderer.Client, part.Colliders.Client, part.DamageHero.Client, flags, damage);
        }
    }

    /// <summary>
    /// Gives one object of a part the state that was received for it, see <see cref="GetState"/>. Only the components that
    /// the host object of the part has are changed.
    /// </summary>
    private static void Apply(
        Part part,
        GameObject gameObject,
        Renderer renderer,
        Collider2D[] colliders,
        DamageHero damageHero,
        byte flags,
        byte damage
    ) {
        if (gameObject == null) {
            return;
        }

        if (part.Renderer.Host != null && renderer != null) {
            renderer.enabled = (flags & 2) != 0;
        }

        for (var j = 0; j < colliders.Length && j < part.Colliders.Host.Length && j < MaxColliders; j++) {
            if (colliders[j] != null) {
                colliders[j].enabled = (flags & (4 << j)) != 0;
            }
        }

        if (part.DamageHero.Host != null && damageHero != null) {
            damageHero.damageDealt = damage & ~FlippedBit;
        }

        SetFlipped(gameObject, (damage & FlippedBit) != 0);

        var active = (flags & 1) != 0;
        if (gameObject.activeSelf != active) {
            gameObject.SetActive(active);
        }
    }

    /// <inheritdoc />
    public override void Destroy() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }
}
