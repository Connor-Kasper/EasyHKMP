// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Logging;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Game.Server;

/// <summary>
/// The server side of the mode Shared Health: owns one shared pool of masks for all players in the world,
/// capped at the smallest maximum among connected players, and wipes everyone once when the pool runs out.
/// </summary>
internal class SharedHealth {
    /// <summary>
    /// Why a <see cref="RoomEventType.HealthState"/> event was sent.
    /// </summary>
    public const int CauseSync = 0;
    public const int CauseDamage = 1;
    public const int CauseHeal = 2;
    public const int CauseRest = 3;
    public const int CauseWipe = 4;
    public const int CauseDreamWipe = 5;
    public const int CauseRadiantWipe = 6;

    /// <summary>
    /// Kind of death carried on <see cref="RoomEventType.HealthChange"/>.
    /// </summary>
    public const int DeathNormal = 0;
    public const int DeathDream = 1;
    public const int DeathRadiant = 2;

    /// <summary>
    /// Upper bound on a player's mask count or single change, so bad data cannot overflow the pool.
    /// </summary>
    public const int MaxAllowedHealth = 50;

    private class PlayerState {
        public int MaxHealth { get; set; }
        public int LastHealth { get; set; }
        public int LastMaxKey { get; set; }
    }

    private readonly object _lock = new();
    private readonly Action<ushort, RoomEvent> _send;

    /// <summary>
    /// Known maximum and last reported masks per player ID, also tracked while the mode is off so turning it on
    /// mid-game immediately has everyone's maximum.
    /// </summary>
    private readonly Dictionary<ushort, PlayerState> _players = new();

    /// <summary>
    /// Player ID and change ID pairs already applied, since reliable messages can arrive more than once.
    /// </summary>
    private readonly HashSet<(ushort, int)> _changes = [];

    private int _health;
    private int _maxHealth;
    private int _sequence;
    private int _generation;
    private int _wipeGeneration;
    private int _realWipeGeneration;
    private int _radiantWipe;
    private bool _isFullAfterWipe;

    /// <summary>
    /// Whether Shared Health is currently on.
    /// </summary>
    public bool IsOn { get; private set; }

    public SharedHealth(
        Func<IEnumerable<ServerPlayerData>> getPlayers,
        Action<ushort, RoomEvent> send
    ) {
        _send = send;
    }

    /// <summary>
    /// Reset all state when the server starts.
    /// </summary>
    public void Start(bool isOn) {
        lock (_lock) {
            IsOn = isOn;
            _players.Clear();
            _changes.Clear();
            _health = 0;
            _maxHealth = 0;
            _sequence = 0;
            _generation = 1;
            _wipeGeneration = 0;
            _realWipeGeneration = 0;
            _radiantWipe = 0;
            _isFullAfterWipe = false;
        }
    }

    /// <summary>
    /// Turn Shared Health on or off and broadcast the new state to all players.
    /// </summary>
    public void SetOn(bool isOn) {
        lock (_lock) {
            if (IsOn == isOn) {
                return;
            }

            IsOn = isOn;
            _changes.Clear();
            _generation++;
            _isFullAfterWipe = false;

            if (!IsOn) {
                if (_health > 0) {
                    foreach (var state in _players.Values) {
                        state.LastHealth = System.Math.Min(_health, state.MaxHealth);
                    }
                }

                _health = 0;
                Broadcast(CauseSync);
                return;
            }

            if (_players.Count > 0) {
                _maxHealth = _players.Values.Min(state => state.MaxHealth);
                var alive = _players.Values.Where(state => state.LastHealth > 0).ToList();
                var lowest = alive.Count > 0 ? alive.Min(state => state.LastHealth) : _maxHealth;
                _health = Clamp(lowest, 1, _maxHealth);
                Broadcast(CauseSync);
            } else {
                _maxHealth = 0;
                _health = 0;
            }
        }
    }

    /// <summary>
    /// Handle a shared health event from a player.
    /// </summary>
    public void Handle(ServerPlayerData player, RoomEvent roomEvent) {
        lock (_lock) {
            switch (roomEvent.Type) {
                case RoomEventType.HealthInfo:
                    HandleInfo(player, roomEvent);
                    break;
                case RoomEventType.HealthChange:
                    HandleChange(player, roomEvent);
                    break;
                case RoomEventType.HealthRest:
                    HandleRest(player, roomEvent);
                    break;
            }
        }
    }

    /// <summary>
    /// A player disconnected. Remove them and update the pool's maximum if they were holding it down.
    /// </summary>
    public void OnDisconnect(ushort id) {
        lock (_lock) {
            _changes.RemoveWhere(change => change.Item1 == id);
            if (!_players.Remove(id) || !IsOn) {
                return;
            }

            if (_players.Count == 0) {
                _health = 0;
                _maxHealth = 0;
                _isFullAfterWipe = false;
                return;
            }

            var newMax = _players.Values.Min(state => state.MaxHealth);
            if (newMax != _maxHealth) {
                _maxHealth = newMax;
                if (_isFullAfterWipe || _health > _maxHealth) {
                    _health = _maxHealth;
                }

                Broadcast(CauseSync);
            }
        }
    }

    private void HandleInfo(ServerPlayerData player, RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (values.Length < 2) {
            return;
        }

        if (_players.TryGetValue(player.Id, out var existing) && roomEvent.Key > 0 && roomEvent.Key <= existing.LastMaxKey) {
            return;
        }

        var maxHealth = Clamp((int) values[0], 1, MaxAllowedHealth);
        var health = Clamp((int) values[1], 0, maxHealth);
        _players[player.Id] = new PlayerState {
            MaxHealth = maxHealth,
            LastHealth = health,
            LastMaxKey = roomEvent.Key
        };

        if (!IsOn) {
            return;
        }

        var newMax = _players.Values.Min(state => state.MaxHealth);
        if (_health <= 0) {
            _maxHealth = newMax;
            _health = Clamp(health, 1, _maxHealth);
            _isFullAfterWipe = false;
            Broadcast(CauseSync);
        } else if (newMax != _maxHealth) {
            _maxHealth = newMax;
            if (_health > _maxHealth) {
                _health = _maxHealth;
            }

            Broadcast(CauseSync);
        } else {
            SendToOne(player.Id, CauseSync);
        }
    }

    private void HandleChange(ServerPlayerData player, RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (!IsOn || values.Length < 2) {
            return;
        }

        var delta = (int) values[0];
        var generation = (int) values[1];
        var deathKind = values.Length >= 3 ? (int) values[2] : DeathNormal;

        if (deathKind == DeathRadiant) {
            if (!_changes.Add((player.Id, roomEvent.Key))) {
                if (_health > 0) {
                    SendToOne(player.Id, CauseSync, player.Id, roomEvent.Key);
                }

                return;
            }

            if (_health <= 0) {
                return;
            }

            Logger.Info($"Radiant fight hit on {player.Username}, wiping Godhome fights");
            _radiantWipe++;
            Broadcast(CauseRadiantWipe, player.Id, roomEvent.Key);
            return;
        }

        if (delta is 0 or < -MaxAllowedHealth or > MaxAllowedHealth) {
            return;
        }

        if (!_changes.Add((player.Id, roomEvent.Key))) {
            if (_health > 0) {
                SendToOne(player.Id, CauseSync, player.Id, roomEvent.Key);
            }

            return;
        }

        if (generation != _generation || _health <= 0) {
            if (_health > 0) {
                SendToOne(player.Id, CauseSync, player.Id, roomEvent.Key);
            }

            return;
        }

        // Apply a newer max carried on this change in case its HealthInfo arrived in a dropped packet
        if (values.Length >= 4 && _players.TryGetValue(player.Id, out var state) && roomEvent.Key > state.LastMaxKey) {
            state.MaxHealth = Clamp((int) values[3], 1, MaxAllowedHealth);
            state.LastMaxKey = roomEvent.Key;
            var newMax = _players.Values.Min(s => s.MaxHealth);
            if (newMax != _maxHealth) {
                _maxHealth = newMax;
                if (_health > _maxHealth) {
                    _health = _maxHealth;
                }
            }
        }

        var newHealth = _health + delta;
        if (newHealth <= 0) {
            var isDream = deathKind == DeathDream;
            Logger.Info(
                $"Shared health pool emptied by {player.Username} (delta {delta}{(isDream ? ", dream/Godhome" : "")}), " +
                $"wiping generation {_generation}"
            );
            _wipeGeneration = _generation;
            if (!isDream) {
                _realWipeGeneration = _generation;
            }

            _generation++;
            _health = _maxHealth;
            _isFullAfterWipe = true;
            Broadcast(isDream ? CauseDreamWipe : CauseWipe, player.Id, roomEvent.Key);
            return;
        }

        _isFullAfterWipe = false;
        _health = System.Math.Min(_maxHealth, newHealth);
        Broadcast(delta < 0 ? CauseDamage : CauseHeal, player.Id, roomEvent.Key);
    }

    private void HandleRest(ServerPlayerData player, RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (!IsOn || values.Length < 1) {
            return;
        }

        var generation = (int) values[0];
        if (!_changes.Add((player.Id, roomEvent.Key)) || generation != _generation || _health <= 0) {
            if (_health > 0) {
                SendToOne(player.Id, CauseSync, player.Id, roomEvent.Key);
            }

            return;
        }

        Logger.Info($"Shared health pool filled by {player.Username} resting on a bench");
        _health = _maxHealth;
        Broadcast(CauseRest, player.Id, roomEvent.Key);
    }

    private void Broadcast(int cause, int sourceId = -1, int key = 0) {
        _sequence++;

        foreach (var id in _players.Keys) {
            SendState(id, cause, sourceId, key);
        }
    }

    private void SendToOne(ushort playerId, int cause, int sourceId = -1, int key = 0) {
        _sequence++;
        SendState(playerId, cause, sourceId, key);
    }

    private void SendState(ushort playerId, int cause, int sourceId, int key) => _send.Invoke(playerId, new RoomEvent {
        Type = RoomEventType.HealthState,
        Key = key,
        Values = [
            IsOn ? _health : -1,
            _maxHealth,
            _sequence,
            _generation,
            _wipeGeneration,
            cause,
            sourceId,
            _realWipeGeneration,
            _radiantWipe
        ]
    });

    private static int Clamp(int value, int min, int max) =>
        value < min ? min : value > max ? max : value;
}
