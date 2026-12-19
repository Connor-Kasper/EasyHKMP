using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component manages the <see cref="HealthManager"/> component of the entity.
internal class HealthManagerComponent : EntityComponent {
    /// <summary>
    /// The health that is sent for an enemy that died. The game never goes this low.
    /// </summary>
    private const int DeadHealth = -1000;

    /// <summary>
    /// Host-client pair of health manager components of the entity.
    /// </summary>
    private readonly HostClientPair<HealthManager> _healthManager;

    /// <summary>
    /// Boolean indicating whether the health manager of the client entity is allowed to die.
    /// </summary>
    private bool _allowDeath;

    /// <summary>
    /// The last value for the "invincible" variable of the health manager.
    /// </summary>
    private bool _lastInvincible;

    /// <summary>
    /// The last value for the "invincibleFromDirection" variable of the health manager.
    /// </summary>
    private int _lastInvincibleFromDirection;

    /// <summary>
    /// The last health that was sent or received, or null if it was not sent yet.
    /// </summary>
    private int? _lastHealth;

    /// <summary>
    /// Event for when we hear while entering the room that the enemy already died there.
    /// </summary>
    public event System.Action DiedEarlierEvent;

    public HealthManagerComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        HostClientPair<HealthManager> healthManager
    ) : base(netClient, entityId, gameObject) {
        _healthManager = healthManager;

        _lastInvincible = healthManager.Host.IsInvincible;
        _lastInvincibleFromDirection = healthManager.Host.InvincibleFromDirection;

        On.HealthManager.Die += HealthManagerOnDie;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Callback method for when the health manager dies.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The health manager instance.</param>
    /// <param name="attackDirection">The direction of the attack that caused the death.</param>
    /// <param name="attackType">The type of attack that caused the death.</param>
    /// <param name="ignoreEvasion">Whether to ignore evasion.</param>
    private void HealthManagerOnDie(
        On.HealthManager.orig_Die orig,
        HealthManager self,
        float? attackDirection,
        AttackTypes attackType,
        bool ignoreEvasion
    ) {
        if (self != _healthManager.Host && self != _healthManager.Client) {
            orig(self, attackDirection, attackType, ignoreEvasion);
            return;
        }

        if (self == _healthManager.Client) {
            if (!_allowDeath) {
                Logger.Info("HealthManager Die was called on client entity");
            } else {
                Logger.Info("HealthManager Die was called on client entity, but it is allowed death");

                orig(self, attackDirection, attackType, ignoreEvasion);

                _allowDeath = false;
            }

            return;
        }

        Logger.Info("HealthManager Die was called on host entity");

        orig(self, attackDirection, attackType, ignoreEvasion);

        var data = new EntityNetworkData {
            Type = EntityComponentType.Death
        };

        if (attackDirection.HasValue) {
            data.Packet.Write(true);
            data.Packet.Write(attackDirection.Value);
        } else {
            data.Packet.Write(false);
        }

        data.Packet.Write((byte)attackType);

        data.Packet.Write(ignoreEvasion);

        SendData(data);

        // The server does not keep the death for players that enter later, but it does keep the health. The object is often
        // gone before its last health is sent. Some bosses only go to their next phase instead of dying
        if (self.GetIsDead() && _lastHealth != DeadHealth) {
            _lastHealth = DeadHealth;

            var healthData = new EntityNetworkData {
                Type = EntityComponentType.Health
            };
            healthData.Packet.Write(DeadHealth);

            SendData(healthData);
        }
    }

    /// <summary>
    /// Callback method for updates to check whether health or invincibility changes.
    /// </summary>
    private void OnUpdate() {
        if (_healthManager.Host == null) {
            return;
        }

        // Only the player that simulates the enemy knows its state. If that becomes us, only later changes are sent
        if (IsControlled) {
            _lastInvincible = _healthManager.Host.IsInvincible;
            _lastInvincibleFromDirection = _healthManager.Host.InvincibleFromDirection;
            return;
        }

        var newHealth = _healthManager.Host.hp;
        if (newHealth != _lastHealth && !_healthManager.Host.GetIsDead()) {
            _lastHealth = newHealth;

            var healthData = new EntityNetworkData {
                Type = EntityComponentType.Health
            };
            healthData.Packet.Write(newHealth);

            SendData(healthData);
        }

        var data = new EntityNetworkData {
            Type = EntityComponentType.Invincibility
        };

        var shouldSend = false;
        
        var newInvincible = _healthManager.Host.IsInvincible;
        if (newInvincible != _lastInvincible) {
            _lastInvincible = newInvincible;
            shouldSend = true;
        }
        data.Packet.Write(newInvincible);

        var newInvincibleFromDir = _healthManager.Host.InvincibleFromDirection;
        if (newInvincibleFromDir != _lastInvincibleFromDirection) {
            _lastInvincibleFromDirection = newInvincibleFromDir;
            shouldSend = true;
        }
        data.Packet.Write((byte) newInvincibleFromDir);

        if (shouldSend) {
            SendData(data);
        }
    }
    
    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        Logger.Info("Received health manager update");

        if (!IsControlled) {
            Logger.Info("  Entity was not controlled");
            return;
        }

        if (data.Type == EntityComponentType.Death) {
            var attackDirection = new float?();
            if (data.Packet.ReadBool()) {
                attackDirection = data.Packet.ReadFloat();
            }

            var attackType = (AttackTypes) data.Packet.ReadByte();
            var ignoreEvasion = data.Packet.ReadBool();

            // Set a boolean to indicate that the client health manager is allowed to execute the Die method
            if (_healthManager.Client != null) {
                _allowDeath = true;
                _healthManager.Client.Die(attackDirection, attackType, ignoreEvasion);
            }

            RememberDeath();
        } else if (data.Type == EntityComponentType.Health) {
            var newHealth = data.Packet.ReadInt();
            _lastHealth = newHealth;

            if (_healthManager.Host != null) {
                _healthManager.Host.hp = newHealth;
            }

            if (_healthManager.Client != null) {
                _healthManager.Client.hp = newHealth;
            }

            if (alreadyInSceneUpdate && newHealth == DeadHealth) {
                DiedEarlierEvent?.Invoke();
            }
        } else if (data.Type == EntityComponentType.Invincibility) {
            var newInvincible = data.Packet.ReadBool();
            var newInvincibleFromDir = data.Packet.ReadByte();

            if (_healthManager.Host != null) {
                _healthManager.Host.IsInvincible = newInvincible;
                _healthManager.Host.InvincibleFromDirection = newInvincibleFromDir;
            }

            if (_healthManager.Client != null) {
                _healthManager.Client.IsInvincible = newInvincible;
                _healthManager.Client.InvincibleFromDirection = newInvincibleFromDir;
            }
        }
    }

    /// <summary>
    /// Store that the enemy is dead in the save data of the local player. The game does not do this itself for an enemy
    /// that another player simulates, in which case the enemy would be alive again when entering the room later.
    /// </summary>
    private void RememberDeath() {
        if (_healthManager.Host == null) {
            return;
        }

        var item = _healthManager.Host.GetComponent<PersistentBoolItem>();
        if (item == null) {
            return;
        }

        SceneData.instance.SaveMyState(new PersistentBoolData {
            id = string.IsNullOrEmpty(item.persistentBoolData?.id) ? item.name : item.persistentBoolData.id,
            sceneName = global::GameManager.GetBaseSceneName(item.gameObject.scene.name),
            activated = true,
            semiPersistent = item.semiPersistent
        });
    }

    /// <inheritdoc />
    public override void Destroy() {
        On.HealthManager.Die -= HealthManagerOnDie;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }
}
