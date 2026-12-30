using System.Collections.Generic;
using Hkmp.Game.Client.Room;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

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
    /// The bit of the second byte of a part of each player's own that says that it was taken out of the entity, as the
    /// Hollow Knight's FSM takes his body out of him when he dies. Such parts have no damage or facing to send.
    /// </summary>
    private const byte ReleasedBit = 0x01;

    /// <summary>
    /// A child of the host object and the same child of the client object, with the components that are followed.
    /// </summary>
    private class Part {
        public HostClientPair<GameObject> Object;
        public HostClientPair<Renderer> Renderer;
        public HostClientPair<Collider2D[]> Colliders;
        public HostClientPair<DamageHero> DamageHero;
        /// <summary>
        /// Whether the part runs in each player's own game (see <see cref="TakesPlayerAway"/>), so that only whether it is
        /// active and its colliders are enabled is followed.
        /// </summary>
        public bool IsOwn;
        /// <summary>
        /// Whether a part of each player's own was taken out of the entity by the player who simulates it. It stays set, so
        /// that a player who takes over the entity, whose host object still holds the part, keeps saying so.
        /// </summary>
        public bool Released;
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

    /// <summary>
    /// Whether data with another number of parts than ours was received and logged, so that it is logged only once.
    /// </summary>
    private bool _loggedOtherLength;

    public ChildVisibilityComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        ICollection<Transform> hostPartsWithoutCopy
    ) : base(netClient, entityId, gameObject) {
        _hostPartsWithoutCopy = hostPartsWithoutCopy;
        AddOwnParts(gameObject.Host.transform, gameObject.Client.transform);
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
    /// Collect the parts that take the player to another scene (see <see cref="TakesPlayerAway"/>), first so that the limit
    /// of parts never leaves them out. They run in each player's own game, with their own sprite, animation and children,
    /// so only whether they are there and can be touched follows the player who simulates the entity. The server keeps that
    /// for players who come in later, and the host object gets it for whoever takes over the entity. The place where the
    /// Hollow Knight is dream nailed is turned on when Hornet holds him and can't be touched anymore when he breaks free:
    /// without this, a player who came in after Hornet caught him, or who took him over, had no way into the dream.
    /// </summary>
    private void AddOwnParts(Transform host, Transform client) {
        var clientIndex = 0;
        for (var i = 0; i < host.childCount; i++) {
            var hostChild = host.GetChild(i);
            if (_hostPartsWithoutCopy.Contains(hostChild) || !TakesPlayerAway(hostChild)) {
                continue;
            }

            var clientChild = FindSameChild(client, hostChild.name, ref clientIndex);
            if (clientChild == null) {
                continue;
            }

            _parts.Add(new Part {
                Object = new HostClientPair<GameObject> { Host = hostChild.gameObject, Client = clientChild.gameObject },
                Renderer = new HostClientPair<Renderer>(),
                Colliders = new HostClientPair<Collider2D[]> {
                    Host = hostChild.GetComponents<Collider2D>(), Client = clientChild.GetComponents<Collider2D>()
                },
                DamageHero = new HostClientPair<DamageHero>(),
                IsOwn = true
            });
        }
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
            if (EntityRegistry.TryGetEntry(hostChild.gameObject, out _) || _hostPartsWithoutCopy.Contains(hostChild) ||
                TakesPlayerAway(hostChild) || TrialSync.IsReward(hostChild)) {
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
    /// Whether the given part is one of the parts of the Hollow Knight with an FSM that takes the player to another scene:
    /// his body, which the player takes in to start the ending, and the place where the player dream nails him to fight
    /// the Radiance. These parts run in each player's own game with their own player, so the game ends for every player in
    /// the room. Following the scene host's part instead left the other players without a body to take in, stuck in the
    /// room. Only the Hollow Knight's parts count: the same kind of FSM is also on parts that were never tested this way,
    /// such as the corpse of White Defender and every item that Shiny Control gives (the reward of the Colosseum, the key of
    /// Pale Lurker), whose FSM has a scene change that items don't use.
    /// </summary>
    public static bool TakesPlayerAway(Transform part) {
        var parent = part.parent;
        if (parent == null || part.GetComponent<PlayMakerFSM>() == null ||
            !EntityRegistry.TryGetEntry(parent.gameObject, out var entry) || entry.Type != EntityType.HollowKnight) {
            return false;
        }

        foreach (var fsm in part.GetComponents<PlayMakerFSM>()) {
            if (ChangesScene(fsm)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the given FSM takes the player to another scene in one of its actions. Actions that are turned off don't
    /// count, such as the unused direct scene change next to the dream transition of the Hollow Knight's dream entry.
    /// </summary>
    public static bool ChangesScene(PlayMakerFSM fsm) {
        if (fsm.Fsm?.States == null) {
            return false;
        }

        foreach (var state in fsm.Fsm.States) {
            foreach (var action in state.Actions) {
                if (action.Enabled &&
                    action is BeginSceneTransition or CallMethodProper { methodName.Value: "ChangeToScene" }) {
                    return true;
                }
            }
        }

        return false;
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
            if (part.IsOwn) {
                // The Hollow Knight's FSM takes his body out of him and then turns him off, which resets his FSMs, so
                // the state that did it can't tell players who come in later to take the body out of their copy
                if (host.transform.parent != GameObject.Host.transform) {
                    part.Released = true;
                }

                state[i * 2 + 1] = part.Released ? ReleasedBit : (byte) 0;
                continue;
            }

            var damage = part.DamageHero.Host != null ? part.DamageHero.Host.damageDealt & ~FlippedBit : 0;
            var flipped = host.transform.localScale.x < 0f;
            state[i * 2 + 1] = (byte) (flipped ? damage | FlippedBit : damage);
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
            if (client != null && client.activeSelf && !_parts[i].IsOwn) {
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
        if (length != _lastState.Length && !_loggedOtherLength) {
            // The rooms of the two players differ, so no part can be matched. The dream entry and body of the Hollow
            // Knight depend on this
            _loggedOtherLength = true;
            Logger.Warn($"Child visibility of '{GameObject.Client?.name}' has {length / 2} parts, ours has {_parts.Count}");
        }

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

            if (part.IsOwn && (damage & ReleasedBit) != 0) {
                part.Released = true;
                Release(part.Object.Client);
            }

            // The host object gets it too, for when this player takes over the entity
            Apply(part, part.Object.Host, part.Renderer.Host, part.Colliders.Host, part.DamageHero.Host, flags, damage);
            Apply(part, part.Object.Client, part.Renderer.Client, part.Colliders.Client, part.DamageHero.Client, flags, damage);
        }
    }

    /// <summary>
    /// Takes the given part of each player's own out of the client object, as the player who simulates the entity did, if
    /// it is still in it. The copy of the Hollow Knight is turned off after his death, and his body would stay off in it.
    /// The action that does it is only sent to players who are there and to those who come in within a few seconds, and
    /// even then it is left out once the state that did it is over. The part of the host object stays in it: that object is
    /// off, and the part only runs when this player takes over the entity before it dies.
    /// </summary>
    private void Release(GameObject part) {
        if (part == null || GameObject.Client == null || part.transform.parent != GameObject.Client.transform) {
            return;
        }

        Logger.Info($"Taking own part '{part.name}' out of '{GameObject.Client.name}', as the scene host did");
        part.transform.SetParent(null, true);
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

        if (!part.IsOwn) {
            SetFlipped(gameObject, (damage & FlippedBit) != 0);
        }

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
