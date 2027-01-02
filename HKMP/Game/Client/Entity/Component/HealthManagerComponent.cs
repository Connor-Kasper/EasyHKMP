// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Game.Client.Save;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using Modding;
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
    /// How often the enemy came back after it died, as far as we know. It is sent with its health and death, so that a late
    /// or resent health from before a death does not bring the copy back. Only a newer life does that.
    /// </summary>
    private byte _life;

    /// <summary>
    /// The life in which the copy died, see <see cref="_life"/>.
    /// </summary>
    private byte _deathLife;

    /// <summary>
    /// Whether the health manager of the host object was dead in the last update in which we simulated the enemy.
    /// </summary>
    private bool _hostWasDead;

    /// <summary>
    /// The frame in which we took the enemy over from the player who simulated it until then.
    /// </summary>
    private int _takeOverFrame = -10;

    /// <summary>
    /// Event for when we hear that the enemy died: while entering the room after it died there, or for a boss with its own
    /// death, which the game only reports through its FSM.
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
        On.HealthManager.SendDeathEvent += HealthManagerOnSendDeathEvent;
        On.SetHP.OnEnter += OnSetHealth;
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

        // The cages in the Colosseum tell their enemy which arena has to count its death. While another player simulates the
        // arena they only find its copy, so after we took over, the wave would never end
        var arena = ReflectionHelper.GetField<HealthManager, GameObject>(self, "battleScene");
        if (arena && Entity.GetHostObject(arena) is { } hostArena && hostArena) {
            self.SetBattleScene(hostArena);
        }

        // An enemy with a special death only goes on to its next phase. Some FSMs make the enemy alive again right away,
        // before the next update would see it dead, such as that of the Flukefeys
        if (!self.GetIsDead() && !ReflectionHelper.GetField<HealthManager, bool>(self, "hasSpecialDeath")) {
            _hostWasDead = true;
        }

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
        data.Packet.Write(_life);

        SendData(data);

        // The server does not keep the death for players that enter later, but it does keep the health. The object is often
        // gone before its last health is sent. Some bosses only go to their next phase instead of dying
        if (self.GetIsDead() && _lastHealth != DeadHealth) {
            _lastHealth = DeadHealth;

            var healthData = new EntityNetworkData {
                Type = EntityComponentType.Health
            };
            healthData.Packet.Write(DeadHealth);
            healthData.Packet.Write(_life);

            SendData(healthData);
        }
    }

    /// <summary>
    /// Bosses with their own death, such as Grimm, never call Die. Their FSM reports the death at the end of it, which also
    /// ends a fight in Godhome. The others hear it as the health of a dead enemy, also when they enter the room later.
    /// </summary>
    private void HealthManagerOnSendDeathEvent(On.HealthManager.orig_SendDeathEvent orig, HealthManager self) {
        orig(self);

        if (self != _healthManager.Host || IsControlled || _lastHealth == DeadHealth) {
            return;
        }

        _lastHealth = DeadHealth;

        var healthData = new EntityNetworkData {
            Type = EntityComponentType.Health
        };
        healthData.Packet.Write(DeadHealth);
        healthData.Packet.Write(_life);

        SendData(healthData);
    }

    /// <inheritdoc />
    public override void RestoreAfterTakeOver() {
        _takeOverFrame = Time.frameCount;

        if (_healthManager.Host != null && _lastHealth is { } health && health != DeadHealth) {
            _healthManager.Host.hp = health;
        }
    }

    /// <summary>
    /// Callback method for when an FSM sets the health of an enemy. The FSMs of the host object start when we take the enemy
    /// over. The state that they are in can be one that gave the enemy its full health at the start of the fight.
    /// </summary>
    private void OnSetHealth(On.SetHP.orig_OnEnter orig, SetHP self) {
        if (_lastHealth.HasValue && Time.frameCount <= _takeOverFrame + 1 && _healthManager.Host != null &&
            self.Fsm.GetOwnerDefaultTarget(self.target) == _healthManager.Host.gameObject) {
            Logger.Info("FSM sets the health of an enemy that we just took over, keeping the health it had");
            self.Finish();
            return;
        }

        orig(self);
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

        // Enemies that the game uses again after their death, such as the Flukefeys of Flukemarm, start a new life
        var isDead = _healthManager.Host.GetIsDead();
        if (isDead) {
            _hostWasDead = true;
        } else if (_hostWasDead) {
            _hostWasDead = false;
            _life++;
            _lastHealth = null;
        }

        var newHealth = _healthManager.Host.hp;
        if (newHealth != _lastHealth && !isDead) {
            _lastHealth = newHealth;

            var healthData = new EntityNetworkData {
                Type = EntityComponentType.Health
            };
            healthData.Packet.Write(newHealth);
            healthData.Packet.Write(_life);

            SendData(healthData);
        }

        var newInvincible = _healthManager.Host.IsInvincible;
        var newInvincibleFromDir = _healthManager.Host.InvincibleFromDirection;
        if (newInvincible == _lastInvincible && newInvincibleFromDir == _lastInvincibleFromDirection) {
            return;
        }

        _lastInvincible = newInvincible;
        _lastInvincibleFromDirection = newInvincibleFromDir;

        var data = new EntityNetworkData {
            Type = EntityComponentType.Invincibility
        };
        data.Packet.Write(newInvincible);
        data.Packet.Write((byte) newInvincibleFromDir);
        SendData(data);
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

            // A death from an earlier life that arrived after the enemy came back
            if (!ReadLife(data, attackDirection.HasValue ? 7 : 3)) {
                return;
            }

            _deathLife = _life;

            // Set a boolean to indicate that the client health manager is allowed to execute the Die method
            if (_healthManager.Client != null) {
                _allowDeath = true;
                _healthManager.Client.Die(attackDirection, attackType, ignoreEvasion);
            }

            RememberDeath();
        } else if (data.Type == EntityComponentType.Health) {
            var newHealth = data.Packet.ReadInt();
            if (!ReadLife(data, 4)) {
                return;
            }

            // Health is only sent while the enemy is alive, so a health of the life in which the copy died arrived late,
            // or was resent after it was lost
            var copyIsDead = _healthManager.Client != null && _healthManager.Client.GetIsDead();
            if (copyIsDead && _life == _deathLife && newHealth != DeadHealth) {
                return;
            }

            _lastHealth = newHealth;

            if (_healthManager.Host != null) {
                _healthManager.Host.hp = newHealth;
            }

            if (_healthManager.Client != null) {
                _healthManager.Client.hp = newHealth;
            }

            if (newHealth == DeadHealth) {
                DiedEarlierEvent?.Invoke();
            } else if (newHealth > 0 && copyIsDead) {
                // Enemies that the game uses again after their death, such as the Flukefeys of Flukemarm, are made alive
                // by their FSM, which the copy does not run. Still dead, the copy could not be hit
                _healthManager.Client.SetIsDead(false);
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
    /// Read the life that is sent after the other values of a health or death, if it is there.
    /// </summary>
    /// <param name="data">The data, read up to the life.</param>
    /// <param name="length">The length of the values in front of the life.</param>
    /// <returns>False if the data is from an earlier life than one we already heard of, and should be ignored.</returns>
    private bool ReadLife(EntityNetworkData data, int length) {
        if (data.Packet.Length <= length) {
            return true;
        }

        var life = data.Packet.ReadByte();
        if ((sbyte) (life - _life) < 0) {
            Logger.Info("  Data was from an earlier life of the enemy, ignoring it");
            return false;
        }

        _life = life;
        return true;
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

        var key = PersistentItemKey.Of(item);
        SceneData.instance.SaveMyState(new PersistentBoolData {
            id = key.Id,
            sceneName = key.SceneName,
            activated = true,
            semiPersistent = item.semiPersistent
        });
    }

    /// <inheritdoc />
    public override void Destroy() {
        On.HealthManager.Die -= HealthManagerOnDie;
        On.HealthManager.SendDeathEvent -= HealthManagerOnSendDeathEvent;
        On.SetHP.OnEnter -= OnSetHealth;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
    }
}
