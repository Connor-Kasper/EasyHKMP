// Written for Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component keeps what decides how an entity is drawn and what it collides with the same for everyone, beyond the
/// position in the plane that every entity sends: the layer of its game object and its depth (z). The game changes them in
/// ways that are not sent as actions. For example, a Watcher Knight moves to the layer of enemies when it wakes up, and the
/// nails of the Radiance and the summons of the Vengefly King get their depth from their FSM, which decides which of them
/// is drawn in front.
/// Both values are sent together, only when one changes and at most 20 times a second, so the server can keep the last
/// state for players who arrive later. Spawned entities also send it once at the start, because their copy is made from
/// what the spawning copy holds on the other computer.
internal class TransformComponent : EntityComponent {
    /// <summary>
    /// The least time between two updates, for depths that the game changes in every frame.
    /// </summary>
    private const float MinInterval = 0.05f;

    /// <summary>
    /// Whether the depth is local to the parent, because the parent of the client object is the copy of the parent.
    /// </summary>
    private readonly bool _hasParent;

    /// <summary>
    /// Whether the depth is sent, which is not needed if the entity has a <see cref="ZPositionComponent"/>.
    /// </summary>
    private readonly bool _syncZ;

    /// <summary>
    /// The last layer and depth that were sent or received.
    /// </summary>
    private int _lastLayer;
    private float _lastZ;

    /// <summary>
    /// The time of the last update that was sent.
    /// </summary>
    private float _lastSendTime;

    public TransformComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        bool hasParent,
        bool syncZ
    ) : base(netClient, entityId, gameObject) {
        _hasParent = hasParent;
        _syncZ = syncZ;

        _lastLayer = gameObject.Host.layer;
        _lastZ = GetZ(gameObject.Host);

        MonoBehaviourUtil.Instance.OnLateUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// The depth of the given object, local for entities that have a parent entity, like their positions.
    /// </summary>
    private float GetZ(GameObject gameObject) {
        return _hasParent ? gameObject.transform.localPosition.z : gameObject.transform.position.z;
    }

    private void OnUpdate() {
        if (IsControlled || GameObject.Host == null) {
            return;
        }

        var layer = GameObject.Host.layer;
        var z = _syncZ ? GetZ(GameObject.Host) : _lastZ;
        if (layer == _lastLayer && Mathf.Abs(z - _lastZ) < 0.001f) {
            return;
        }

        // A change of layer is sent at once, a depth that keeps changing a bit later with its newest value
        if (layer == _lastLayer && Time.unscaledTime - _lastSendTime < MinInterval) {
            return;
        }

        Send(layer, z);
    }

    /// <summary>
    /// Send the given layer and depth, and remember them.
    /// </summary>
    private void Send(int layer, float z) {
        _lastLayer = layer;
        _lastZ = z;
        _lastSendTime = Time.unscaledTime;

        var data = new EntityNetworkData {
            Type = EntityComponentType.Transform
        };
        data.Packet.Write((byte) layer);
        data.Packet.Write(z);

        SendData(data);
    }

    /// <summary>
    /// Send the current state once, for a spawned entity, whose copy can start with another depth or layer.
    /// </summary>
    public void SendInitial() {
        if (GameObject.Host != null) {
            Send(GameObject.Host.layer, _syncZ ? GetZ(GameObject.Host) : _lastZ);
        }
    }

    public override void InitializeHost() {
    }

    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        var layer = data.Packet.ReadByte();
        var z = data.Packet.ReadFloat();
        if (!IsControlled) {
            return;
        }

        _lastLayer = layer;
        _lastZ = z;

        // The host object gets it too, for the positions that are received later and for when this player takes over
        Apply(GameObject.Host);
        Apply(GameObject.Client);

        void Apply(GameObject gameObject) {
            if (gameObject == null) {
                return;
            }

            gameObject.layer = layer;
            if (!_syncZ) {
                return;
            }

            var transform = gameObject.transform;
            if (_hasParent) {
                var position = transform.localPosition;
                transform.localPosition = new Vector3(position.x, position.y, z);
            } else {
                var position = transform.position;
                transform.position = new Vector3(position.x, position.y, z);
            }
        }
    }

    public override void Destroy() {
        MonoBehaviourUtil.Instance.OnLateUpdateEvent -= OnUpdate;
    }
}
