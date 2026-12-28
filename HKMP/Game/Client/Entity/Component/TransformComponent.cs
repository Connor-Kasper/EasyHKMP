// Written for Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component keeps what decides how an entity is drawn and what it collides with the same for everyone, beyond the
/// position in the plane that every entity sends: the layer of its game object, its depth (z) and whether its body is
/// kinematic, so that nothing pulls it down. The game changes them in
/// ways that are not sent as actions. For example, a Watcher Knight moves to the layer of enemies when it wakes up, and the
/// nails of the Radiance and the summons of the Vengefly King get their depth from their FSM, which decides which of them
/// is drawn in front.
/// All values are sent together, only when one changes and at most 20 times a second, so the server can keep the last
/// state for players who arrive later. Spawned entities also send it once at the start, because their copy is made from
/// what the spawning copy holds on the other computer.
internal class TransformComponent : EntityComponent {
    /// <summary>
    /// The least time between two updates, for depths that the game changes in every frame.
    /// </summary>
    private const float MinInterval = 0.05f;

    /// <summary>
    /// Added to the layer, which is less than 32, if the body is kinematic.
    /// </summary>
    private const int KinematicFlag = 0x80;

    /// <summary>
    /// The body of the host object, or null if it has none.
    /// </summary>
    private readonly Rigidbody2D _body;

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
    /// Whether the body of the entity is kinematic for the player that simulates it. Bosses that wait above their arena are,
    /// such as the Hive Knight, who would fall through the floor otherwise.
    /// </summary>
    public bool IsKinematic { get; private set; }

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

        _body = gameObject.Host.GetComponent<Rigidbody2D>();
        IsKinematic = _body && _body.isKinematic;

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
        var isSame = layer == _lastLayer && (_body && _body.isKinematic) == IsKinematic;
        if (isSame && Mathf.Abs(z - _lastZ) < 0.001f) {
            return;
        }

        // Other changes are sent at once, a depth that keeps changing a bit later with its newest value
        if (isSame && Time.unscaledTime - _lastSendTime < MinInterval) {
            return;
        }

        Send(layer, z);
    }

    /// <summary>
    /// Send the given layer and depth and the kind of body, and remember them.
    /// </summary>
    private void Send(int layer, float z) {
        _lastLayer = layer;
        _lastZ = z;
        _lastSendTime = Time.unscaledTime;
        IsKinematic = _body && _body.isKinematic;

        var data = new EntityNetworkData {
            Type = EntityComponentType.Transform
        };
        data.Packet.Write((byte) (IsKinematic ? layer | KinematicFlag : layer));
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
        var flags = data.Packet.ReadByte();
        var layer = flags & ~KinematicFlag;
        var z = data.Packet.ReadFloat();
        if (!IsControlled) {
            return;
        }

        _lastLayer = layer;
        _lastZ = z;
        IsKinematic = (flags & KinematicFlag) != 0;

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
