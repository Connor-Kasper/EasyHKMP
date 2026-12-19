// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Room;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Server.Save;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;

namespace Hkmp.Game.Server;

/// <summary>
/// The server side of the rule Shared Geo: keeps how much Geo the players have together and which pieces lie in each room, and
/// decides who picked up a piece first.
/// </summary>
internal class SharedGeo {
    private const string GeoName = "geo";
    private const int MaxGeo = 9999999;

    /// <summary>
    /// A piece of Geo that lies in a room.
    /// </summary>
    private class Piece {
        public string Scene { get; set; }
        public float Size { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
    }

    private readonly object _lock = new();

    private readonly Func<IEnumerable<ServerPlayerData>> _getPlayers;
    private readonly Action<ushort, RoomEvent> _send;
    private readonly Func<ServerSaveData> _getSaveData;

    private readonly SortedDictionary<int, Piece> _pieces = new();

    /// <summary>
    /// The player ID and number of the changes and drops that were already handled, because a message can arrive twice.
    /// </summary>
    private readonly HashSet<(ushort, int)> _changes = [];

    private int _sequence;

    /// <summary>
    /// The key of the player whose Geo everyone uses, which is the host, or an empty string for a server without a host.
    /// </summary>
    public string OwnerKey { get; set; } = "";

    /// <summary>
    /// Whether the rule is on.
    /// </summary>
    public bool IsOn { get; private set; }

    /// <summary>
    /// The index of the amount of Geo in the save data.
    /// </summary>
    public static ushort GeoIndex { get; } =
        SaveDataMapping.Instance.PlayerDataIndices.TryGetValue(GeoName, out var index) ? index : ushort.MaxValue;

    public SharedGeo(
        Func<IEnumerable<ServerPlayerData>> getPlayers,
        Action<ushort, RoomEvent> send,
        Func<ServerSaveData> getSaveData
    ) {
        _getPlayers = getPlayers;
        _send = send;
        _getSaveData = getSaveData;
    }

    /// <summary>
    /// Forget everything when the server starts.
    /// </summary>
    /// <param name="isOn">Whether the rule is on.</param>
    public void Start(bool isOn) {
        lock (_lock) {
            IsOn = isOn;
            _sequence = 0;
            _pieces.Clear();
            _changes.Clear();
        }
    }

    /// <summary>
    /// Turn the rule on or off, and tell all players if that changed.
    /// </summary>
    public void SetOn(bool isOn) {
        lock (_lock) {
            if (IsOn == isOn) {
                return;
            }

            IsOn = isOn;
            _pieces.Clear();
            SendTotal();
        }
    }

    /// <summary>
    /// Get a number of Geo that a player sent, or 0 if it is impossible. Such numbers would otherwise overflow the total.
    /// </summary>
    private static int ToGeo(float value) => System.Math.Abs(value) <= MaxGeo ? (int) value : 0;

    private int GetGeo(string authKey) {
        if (_getSaveData.Invoke().PlayerSaveData.TryGetValue(authKey, out var saveData) &&
            saveData.TryGetValue(GeoIndex, out var value) && value.Length == 4) {
            return BitConverter.ToInt32(value, 0);
        }

        return -1;
    }

    /// <summary>
    /// How much Geo the players have together.
    /// </summary>
    private int Total {
        get {
            var total = GetGeo(OwnerKey);
            if (total < 0) {
                // Without a host, start with the Geo of the richest player
                total = _getSaveData.Invoke().PlayerSaveData.Keys.ToList()
                    .Select(GetGeo)
                    .Concat([0])
                    .Max();
                Total = total;
            }

            return total;
        }
        set {
            var saves = _getSaveData.Invoke().PlayerSaveData;
            if (!saves.TryGetValue(OwnerKey, out var saveData)) {
                saves[OwnerKey] = saveData = new Dictionary<ushort, byte[]>();
            }

            saveData[GeoIndex] = EncodeUtil.EncodeSaveDataValue(
                System.Math.Max(0, System.Math.Min(MaxGeo, value))
            );
        }
    }

    /// <summary>
    /// Send the total to all players, with which change of which player it confirms.
    /// </summary>
    private void SendTotal(int playerId = -1, int key = 0) {
        _sequence++;

        foreach (var player in _getPlayers.Invoke()) {
            SendTotal(player, playerId, key);
        }
    }

    private void SendTotal(ServerPlayerData player, int playerId, int key) => _send.Invoke(player.Id, new RoomEvent {
        Type = RoomEventType.GeoTotal,
        Key = key,
        Values = [IsOn ? Total : -1, _sequence, playerId, System.Math.Max(0, GetGeo(player.AuthKey))]
    });

    /// <summary>
    /// Send the total and the pieces of Geo in the room to a player that entered it.
    /// </summary>
    public void OnEnterScene(ServerPlayerData player) {
        lock (_lock) {
            if (!IsOn) {
                return;
            }

            _sequence++;
            SendTotal(player, -1, 0);

            // Pieces with successive IDs fit in one message
            var firstId = 0;
            var count = 0;
            var values = new List<float>();

            foreach (var pair in _pieces.Where(pair => pair.Value.Scene == player.CurrentScene)) {
                if (count == GeoSync.MaxPieces || count > 0 && pair.Key != firstId + count) {
                    Send();
                }

                if (count == 0) {
                    firstId = pair.Key;

                    // These are not dropped by something that can also drop them in the game of the player
                    values.Add(1);
                }

                values.AddRange([pair.Value.Size, pair.Value.X, pair.Value.Y, 0, 0]);
                count++;
            }

            if (count > 0) {
                Send();
            }

            return;

            void Send() {
                _send.Invoke(player.Id, new RoomEvent {
                    Type = RoomEventType.GeoSpawn,
                    Key = firstId,
                    Text = player.CurrentScene,
                    Values = values.ToArray()
                });
                values.Clear();
                count = 0;
            }
        }
    }

    /// <summary>
    /// The last player left a room. Like in the normal game, Geo that is still there is gone.
    /// </summary>
    public void OnSceneEmpty(string scene) {
        lock (_lock) {
            foreach (var id in _pieces.Where(pair => pair.Value.Scene == scene).Select(pair => pair.Key).ToList()) {
                _pieces.Remove(id);
            }
        }
    }

    /// <summary>
    /// Handle an event from a player.
    /// </summary>
    /// <returns>Whether the event should also go to the other players in the room.</returns>
    public bool Handle(ServerPlayerData player, RoomEvent roomEvent) {
        var values = roomEvent.Values;

        lock (_lock) {
            if (!IsOn) {
                return false;
            }

            switch (roomEvent.Type) {
                case RoomEventType.GeoSpawn:
                    // A late message can be about a room that everyone left, and a repeated one about pieces that were taken
                    if (_getPlayers.Invoke().All(other => other.CurrentScene != roomEvent.Text) ||
                        !_changes.Add((player.Id, roomEvent.Key))) {
                        return false;
                    }

                    for (var i = 1; i + GeoSync.SpawnValues <= values.Length; i += GeoSync.SpawnValues) {
                        _pieces[roomEvent.Key + (i - 1) / GeoSync.SpawnValues] = new Piece {
                            Scene = roomEvent.Text,
                            Size = values[i],
                            X = values[i + 1],
                            Y = values[i + 2]
                        };
                    }

                    return true;
                case RoomEventType.GeoRest:
                    for (var i = 0; i + 3 <= values.Length; i += 3) {
                        if (_pieces.TryGetValue(roomEvent.Key + (int) values[i], out var piece)) {
                            piece.X = values[i + 1];
                            piece.Y = values[i + 2];
                        }
                    }

                    return true;
                case RoomEventType.GeoGone:
                    return _pieces.Remove(roomEvent.Key);
                case RoomEventType.GeoTake:
                    // Only the first player that touched it gets it
                    var isFirst = values.Length > 0 && _pieces.Remove(roomEvent.Key);
                    if (isFirst) {
                        Total += System.Math.Max(0, ToGeo(values[0]));
                    }

                    SendTotal(player.Id, roomEvent.Key);

                    roomEvent.Type = RoomEventType.GeoGone;
                    return isFirst;
                case RoomEventType.GeoChange:
                    if (values.Length > 0 && _changes.Add((player.Id, roomEvent.Key))) {
                        Total += ToGeo(values[0]);
                    }

                    SendTotal(player.Id, roomEvent.Key);
                    return false;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// A player left the server. Another player can get the same ID.
    /// </summary>
    public void OnDisconnect(ushort id) {
        lock (_lock) {
            _changes.RemoveWhere(change => change.Item1 == id);
        }
    }
}
