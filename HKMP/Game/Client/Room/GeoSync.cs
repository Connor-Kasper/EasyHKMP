// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The client side of the rule Shared Geo: all players have the same amount of Geo, and see the same pieces of Geo in the same
/// spots, which only one of them can pick up. See SharedGeo for the server side. Does nothing while the rule is off.
/// </summary>
internal class GeoSync {
    /// <summary>
    /// The number of values for each piece in a <see cref="RoomEventType.GeoSpawn"/> event, and the most pieces in one event.
    /// </summary>
    public const int SpawnValues = 5;
    public const int MaxPieces = 40;

    /// <summary>
    /// How long to wait in seconds for another game to send Geo that also dropped here, before using what dropped here.
    /// </summary>
    private const float WaitTime = 1.5f;

    /// <summary>
    /// How far apart in seconds and units Geo can drop in two games to still be from the same thing.
    /// </summary>
    private const float SameTime = 2f;
    private const float SameDistance = 10f;

    /// <summary>
    /// A piece of Geo that dropped.
    /// </summary>
    private struct Piece {
        public int Size { get; set; }
        public Vector2 Position { get; set; }
        public Vector2 Velocity { get; set; }
    }

    /// <summary>
    /// Pieces of Geo that dropped at the same moment.
    /// </summary>
    private class Drop {
        public List<Piece> Pieces { get; set; } = [];
        public Vector2 Position { get; set; }
        public float Time { get; set; }
    }

    private static readonly FieldInfo ActivatedField = GetField("activated");
    private static readonly FieldInfo AttractedField = GetField("attracted");

    private readonly Action<RoomEvent> _send;
    private readonly Func<IEnumerable<ushort>> _getPlayersInRoom;

    /// <summary>
    /// The shared pieces in the room by ID, and the ID of each piece.
    /// </summary>
    private readonly Dictionary<int, GeoControl> _pieces = new();
    private readonly Dictionary<GeoControl, int> _ids = new();

    /// <summary>
    /// The pieces that this game sent and since when they lie still. The others get the spot where they end up.
    /// </summary>
    private readonly Dictionary<int, float> _moving = new();

    /// <summary>
    /// The pieces that this game sent, to tell the others when they are gone.
    /// </summary>
    private readonly HashSet<int> _sent = [];

    /// <summary>
    /// Pieces that the game just dropped, with whether only this game has the thing that dropped them.
    /// </summary>
    private readonly List<KeyValuePair<GeoControl, bool>> _new = [];

    /// <summary>
    /// Geo that dropped here, but that another game should send.
    /// </summary>
    private readonly List<Drop> _expected = [];

    /// <summary>
    /// Geo that was sent by other games recently.
    /// </summary>
    private readonly List<Drop> _received = [];

    /// <summary>
    /// Changes of the amount of Geo that the server did not confirm yet.
    /// </summary>
    private readonly Dictionary<int, int> _unconfirmed = new();

    private readonly Dictionary<int, GameObject> _prefabs = new();

    /// <summary>
    /// The amount of Geo of the local player that the server knows about or will know about.
    /// </summary>
    private int _known;

    private float _lastSequence;
    private int _lastPieceId;
    private int _lastChangeId;
    private bool _knowsPlayers;
    private bool _isCreating;
    private bool _isOwnEnemyDying;

    /// <summary>
    /// The ID of the local player.
    /// </summary>
    public ushort LocalId { get; set; }

    /// <summary>
    /// Whether all players share their Geo.
    /// </summary>
    public bool IsShared { get; private set; }

    /// <summary>
    /// Whether dying does not take the shared Geo.
    /// </summary>
    public Func<bool> KeepsGeoOnDeath { get; set; } = () => false;

    /// <summary>
    /// Whether an enemy only exists in this game.
    /// </summary>
    public Func<GameObject, bool> IsOwnEnemy { get; set; } = _ => false;

    public GeoSync(Action<RoomEvent> send, Func<IEnumerable<ushort>> getPlayersInRoom) {
        _send = send;
        _getPlayersInRoom = getPlayersInRoom;
    }

    private static FieldInfo GetField(string name) =>
        typeof(GeoControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    public void RegisterHooks() {
        IsShared = false;
        _lastSequence = 0;
        _unconfirmed.Clear();
        OnLeaveRoom();

        On.GeoControl.OnEnable += OnGeoEnable;
        On.GeoControl.OnTriggerEnter2D += OnGeoTouch;
        On.HealthManager.Die += OnEnemyDie;
    }

    public void DeregisterHooks() {
        On.GeoControl.OnEnable -= OnGeoEnable;
        On.GeoControl.OnTriggerEnter2D -= OnGeoTouch;
        On.HealthManager.Die -= OnEnemyDie;

        IsShared = false;
        OnLeaveRoom();
    }

    /// <summary>
    /// Forget the pieces in the previous room.
    /// </summary>
    public void OnLeaveRoom() {
        _knowsPlayers = false;
        ForgetPieces();
    }

    private void ForgetPieces() {
        _pieces.Clear();
        _ids.Clear();
        _moving.Clear();
        _sent.Clear();
        _new.Clear();
        _expected.Clear();
        _received.Clear();
    }

    /// <summary>
    /// It is now known which other players are in the room.
    /// </summary>
    public void OnEnterRoom() => _knowsPlayers = true;

    private void OnEnemyDie(
        On.HealthManager.orig_Die orig,
        HealthManager self,
        float? attackDirection,
        AttackTypes attackType,
        bool ignoreEvasion
    ) {
        var wasOwnEnemyDying = _isOwnEnemyDying;
        _isOwnEnemyDying = IsOwnEnemy.Invoke(self.gameObject);
        try {
            orig(self, attackDirection, attackType, ignoreEvasion);
        } finally {
            _isOwnEnemyDying = wasOwnEnemyDying;
        }
    }

    private void OnGeoEnable(On.GeoControl.orig_OnEnable orig, GeoControl self) {
        orig(self);

        // The game uses the same objects again for new pieces
        Forget(self);

        if (IsShared && !_isCreating) {
            _new.Add(new KeyValuePair<GeoControl, bool>(self, _isOwnEnemyDying));
        }
    }

    private void Forget(GeoControl geo) {
        if (_ids.TryGetValue(geo, out var id)) {
            _ids.Remove(geo);
            _pieces.Remove(id);
            _moving.Remove(id);
        }
    }

    private void OnGeoTouch(On.GeoControl.orig_OnTriggerEnter2D orig, GeoControl self, Collider2D collision) {
        var isShared = IsShared && _ids.ContainsKey(self) && !(bool) ActivatedField.GetValue(self);
        var geo = PlayerData.instance.GetInt(nameof(PlayerData.geo));

        orig(self, collision);

        var value = PlayerData.instance.GetInt(nameof(PlayerData.geo)) - geo;
        if (!isShared || value <= 0) {
            return;
        }

        // The server decides who was first, if another player touched it at the same moment
        var id = _ids[self];
        Forget(self);
        _sent.Remove(id);
        _known += value;
        _unconfirmed[id] = value;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.GeoTake,
            Key = id,
            Values = [value]
        });
    }

    public void Update() {
        var hero = HeroController.SilentInstance;
        if (!IsShared || !hero) {
            _new.Clear();
            return;
        }

        // While leaving the room, the game already removes the pieces, which the other players can still pick up
        if (!global::GameManager.instance.IsInSceneTransition) {
            SendDrops();
            SendPositions();
        }

        SendChange(hero);
    }

    /// <summary>
    /// Handle Geo that dropped since the last frame. Things in the room break in the games of all players, but only one of them
    /// should send the Geo.
    /// </summary>
    private void SendDrops() {
        if (_new.Count > 0) {
            foreach (var group in _new.GroupBy(pair => pair.Value).ToList()) {
                var geos = group
                    .Select(pair => pair.Key)
                    .Where(IsThere)
                    .Distinct()
                    .ToList();
                if (geos.Count == 0) {
                    continue;
                }

                // The player that has been connected the longest sends it
                var isSender = _knowsPlayers && !_getPlayersInRoom.Invoke().Any(id => id < LocalId);
                if (group.Key || isSender) {
                    SendPieces(geos, group.Key);
                    continue;
                }

                var drop = new Drop {
                    Pieces = geos.Select(ToPiece).ToList(),
                    Time = Time.unscaledTime
                };
                drop.Position = GetCenter(drop.Pieces);

                foreach (var geo in geos) {
                    geo.gameObject.Recycle();
                }

                if (!_received.Any(received => IsSame(received, drop))) {
                    _expected.Add(drop);
                }
            }

            _new.Clear();
        }

        _received.RemoveAll(drop => Time.unscaledTime - drop.Time > SameTime);

        // The other game did not drop it, so use what dropped here
        foreach (var drop in _expected.Where(drop => Time.unscaledTime - drop.Time > WaitTime).ToList()) {
            Logger.Info($"No other player sent the Geo at {drop.Position}, sending {drop.Pieces.Count} pieces");

            _expected.Remove(drop);
            SendPieces(drop.Pieces.Select(Create).Where(geo => geo).ToList(), false);
        }
    }

    private static Piece ToPiece(GeoControl geo) => new() {
        Size = geo.type,
        Position = geo.transform.position,
        Velocity = geo.GetComponent<Rigidbody2D>().velocity
    };

    private static Vector2 GetCenter(List<Piece> pieces) => new(
        pieces.Average(piece => piece.Position.x),
        pieces.Average(piece => piece.Position.y)
    );

    private static bool IsSame(Drop a, Drop b) =>
        Mathf.Abs(a.Time - b.Time) < SameTime && Vector2.Distance(a.Position, b.Position) < SameDistance;

    /// <summary>
    /// Give pieces that are in the room an ID and send them to the others.
    /// </summary>
    private void SendPieces(List<GeoControl> geos, bool isOwn) {
        for (var start = 0; start < geos.Count; start += MaxPieces) {
            var values = new List<float> { isOwn ? 1 : 0 };
            var firstId = ((LocalId + 1) << 20) + _lastPieceId + 1;

            foreach (var geo in geos.Skip(start).Take(MaxPieces)) {
                var id = ((LocalId + 1) << 20) + ++_lastPieceId;

                Add(id, geo);
                _moving[id] = -1;
                _sent.Add(id);

                var piece = ToPiece(geo);
                values.AddRange([
                    piece.Size, piece.Position.x, piece.Position.y, piece.Velocity.x, piece.Velocity.y
                ]);
            }

            _send.Invoke(new RoomEvent {
                Type = RoomEventType.GeoSpawn,
                Key = firstId,
                Text = SceneUtil.GetCurrentSceneName(),
                Values = values.ToArray()
            });
        }
    }

    private void Add(int id, GeoControl geo) {
        _pieces[id] = geo;
        _ids[geo] = id;
    }

    /// <summary>
    /// Put a piece of Geo in the room.
    /// </summary>
    private GeoControl Create(Piece piece) {
        if (!_prefabs.TryGetValue(piece.Size, out var prefab) || !prefab) {
            prefab = Resources.FindObjectsOfTypeAll<GeoControl>()
                .Where(geo => geo.type == piece.Size && !geo.gameObject.scene.IsValid())
                .Select(geo => geo.gameObject)
                .FirstOrDefault();
            if (!prefab) {
                Logger.Warn($"Could not find Geo of size {piece.Size}");
                return null;
            }

            _prefabs[piece.Size] = prefab;
        }

        _isCreating = true;
        try {
            var gameObject = prefab.Spawn(piece.Position);
            gameObject.GetComponent<Rigidbody2D>().velocity = piece.Velocity;

            return gameObject.GetComponent<GeoControl>();
        } finally {
            _isCreating = false;
        }
    }

    /// <summary>
    /// Send where the pieces of this game came to rest, and which are gone, for example because they fell in acid.
    /// </summary>
    private void SendPositions() {
        foreach (var id in _sent.Where(id => !_pieces.TryGetValue(id, out var geo) || !IsThere(geo)).ToList()) {
            _sent.Remove(id);
            _moving.Remove(id);
            _send.Invoke(new RoomEvent { Type = RoomEventType.GeoGone, Key = id });
        }

        var firstId = 0;
        var values = new List<float>();

        foreach (var id in _moving.Keys.ToList()) {
            var geo = _pieces[id];
            if (geo.GetComponent<Rigidbody2D>().velocity.magnitude > 0.1f || (bool) AttractedField.GetValue(geo)) {
                _moving[id] = -1;
            } else if (_moving[id] < 0) {
                _moving[id] = Time.time;
            } else if (Time.time - _moving[id] > 0.3f && values.Count < MaxPieces * 3) {
                _moving.Remove(id);

                if (firstId == 0) {
                    firstId = id;
                }

                var position = geo.transform.position;
                values.AddRange([id - firstId, position.x, position.y]);
            }
        }

        if (values.Count > 0) {
            _send.Invoke(new RoomEvent {
                Type = RoomEventType.GeoRest,
                Key = firstId,
                Values = values.ToArray()
            });
        }
    }

    private static bool IsThere(GeoControl geo) =>
        geo && geo.gameObject.activeInHierarchy && !(bool) ActivatedField.GetValue(geo);

    /// <summary>
    /// Send if the amount of Geo changed for any other reason than shared pieces, such as buying something.
    /// </summary>
    private void SendChange(HeroController hero) {
        var playerData = PlayerData.instance;
        var geo = playerData.GetInt(nameof(PlayerData.geo));

        // Dying puts all Geo in the shade, which the others would lose as well
        if (hero.cState.dead && KeepsGeoOnDeath.Invoke()) {
            playerData.SetInt(nameof(PlayerData.geoPool), 0);

            if (geo < _known) {
                playerData.SetInt(nameof(PlayerData.geo), _known);
                return;
            }
        }

        if (geo == _known) {
            return;
        }

        var id = -++_lastChangeId;
        _unconfirmed[id] = geo - _known;
        _send.Invoke(new RoomEvent {
            Type = RoomEventType.GeoChange,
            Key = id,
            Values = [geo - _known]
        });
        _known = geo;
    }

    /// <summary>
    /// The server sent how much Geo the players have together.
    /// </summary>
    /// <param name="roomEvent">Has as values the total or -1 if it is not shared, the number of the update, the player whose
    /// change it confirms, and the own Geo of the player for when it is no longer shared.</param>
    public void ApplyTotal(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (values.Length < 4) {
            return;
        }

        if ((int) values[2] == LocalId) {
            _unconfirmed.Remove(roomEvent.Key);
        }

        // Messages can arrive in a different order
        if (values[1] <= _lastSequence) {
            return;
        }

        _lastSequence = values[1];

        var wasShared = IsShared;
        IsShared = values[0] >= 0;

        if (!IsShared) {
            _unconfirmed.Clear();
            ForgetPieces();

            if (wasShared) {
                SetGeo((int) values[3]);
            }

            return;
        }

        // Something can have changed in this frame
        var hero = HeroController.SilentInstance;
        if (wasShared && hero) {
            SendChange(hero);
        }

        SetGeo((int) values[0] + _unconfirmed.Values.Sum());
    }

    /// <summary>
    /// Set the amount of Geo of the local player and show the change.
    /// </summary>
    private void SetGeo(int geo) {
        var playerData = PlayerData.instance;
        var difference = Mathf.Max(0, geo) - playerData.GetInt(nameof(PlayerData.geo));

        _known = Mathf.Max(0, geo);
        playerData.SetInt(nameof(PlayerData.geo), _known);

        var hero = HeroController.SilentInstance;
        var counter = hero ? hero.geoCounter : null;
        if (!counter) {
            return;
        }

        if (difference > 0) {
            counter.AddGeo(difference);
        } else if (difference < 0) {
            counter.TakeGeo(-difference);
        }
    }

    /// <summary>
    /// Geo dropped in the game of another player, or was already in the room.
    /// </summary>
    public void ApplySpawn(RoomEvent roomEvent) {
        if (!IsShared || roomEvent.Text != SceneUtil.GetCurrentSceneName()) {
            return;
        }

        var drop = new Drop { Time = Time.unscaledTime };
        var values = roomEvent.Values;
        for (var i = 1; i + SpawnValues <= values.Length; i += SpawnValues) {
            var piece = new Piece {
                Size = (int) values[i],
                Position = new Vector2(values[i + 1], values[i + 2]),
                Velocity = new Vector2(values[i + 3], values[i + 4])
            };
            drop.Pieces.Add(piece);

            var id = roomEvent.Key + (i - 1) / SpawnValues;
            if (_pieces.ContainsKey(id)) {
                continue;
            }

            var geo = Create(piece);
            if (geo) {
                Add(id, geo);
            }
        }

        // The same thing can have dropped it here before or after this
        if (drop.Pieces.Count > 0 && values[0] == 0) {
            drop.Position = GetCenter(drop.Pieces);
            _expected.RemoveAll(expected => IsSame(expected, drop));
            _received.Add(drop);
        }
    }

    /// <summary>
    /// Pieces of Geo came to rest in the game of another player.
    /// </summary>
    public void ApplyRest(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        for (var i = 0; i + 3 <= values.Length; i += 3) {
            if (!_pieces.TryGetValue(roomEvent.Key + (int) values[i], out var geo) || !IsThere(geo) ||
                (bool) AttractedField.GetValue(geo)) {
                continue;
            }

            var position = new Vector3(values[i + 1], values[i + 2], geo.transform.position.z);
            if (Vector3.Distance(position, geo.transform.position) > 0.1f) {
                geo.transform.position = position;
                geo.GetComponent<Rigidbody2D>().velocity = Vector2.zero;
            }
        }
    }

    /// <summary>
    /// A piece of Geo was picked up by another player or is gone.
    /// </summary>
    public void ApplyGone(RoomEvent roomEvent) {
        _sent.Remove(roomEvent.Key);

        if (_pieces.TryGetValue(roomEvent.Key, out var geo)) {
            if (geo) {
                Forget(geo);
                geo.gameObject.Recycle();
            }

            _pieces.Remove(roomEvent.Key);
            _moving.Remove(roomEvent.Key);
        }
    }
}
