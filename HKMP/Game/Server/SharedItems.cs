// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Save;
using Hkmp.Game.Server.Save;
using Hkmp.Logging;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;

namespace Hkmp.Game.Server;

/// <summary>
/// The server side of the rules Shared Items and Shared Essence: what one player picks up, all players of the world get once.
/// Also those who are not connected, when they come back. Only used while the save data is locked.
/// </summary>
internal class SharedItems {
    /// <summary>
    /// The most objects in one <see cref="RoomEventType.ItemsGone"/> event.
    /// </summary>
    private const int MaxGone = 200;

    /// <summary>
    /// What is known about a connected player.
    /// </summary>
    private class Connection {
        public HashSet<int> Sent { get; } = [];
        public string Scene { get; set; } = "";
        public string PreviousScene { get; set; } = "";
    }

    private readonly Func<IEnumerable<ServerPlayerData>> _getPlayers;
    private readonly Action<ushort, RoomEvent> _send;
    private readonly Func<ServerSaveData> _getSaveData;
    private readonly Func<bool, bool> _hasOwnEnemies;

    private readonly Dictionary<ushort, Connection> _connections = new();

    /// <summary>
    /// Entries of the log by what they came from.
    /// </summary>
    private readonly Dictionary<string, SharedItemEntry> _entries = new();

    /// <summary>
    /// Objects that a player took before the rule for them was on. What was in them is not shared.
    /// </summary>
    private readonly HashSet<ushort> _takenBefore = [];

    /// <summary>
    /// Whether the rule Shared Items is on.
    /// </summary>
    private bool _areItemsOn;

    /// <summary>
    /// Whether the rule Shared Essence is on.
    /// </summary>
    private bool _isEssenceOn;

    private SharedItemLog Log => _getSaveData.Invoke().SharedItems;

    private static SaveDataMapping Mapping => SaveDataMapping.Instance;

    public SharedItems(
        Func<IEnumerable<ServerPlayerData>> getPlayers,
        Action<ushort, RoomEvent> send,
        Func<ServerSaveData> getSaveData,
        Func<bool, bool> hasOwnEnemies
    ) {
        _getPlayers = getPlayers;
        _send = send;
        _getSaveData = getSaveData;
        _hasOwnEnemies = hasOwnEnemies;
    }

    /// <summary>
    /// Read the log of the world when the server starts.
    /// </summary>
    /// <param name="areItemsOn">Whether the rule Shared Items is on.</param>
    /// <param name="isEssenceOn">Whether the rule Shared Essence is on.</param>
    public void Start(bool areItemsOn, bool isEssenceOn) {
        _areItemsOn = areItemsOn;
        _isEssenceOn = isEssenceOn;
        _connections.Clear();
        _entries.Clear();

        foreach (var entry in Log.Entries) {
            _entries[entry.Source] = entry;
        }

        MergeWorld();
    }

    /// <summary>
    /// Turn the rules on or off. Turning them off changes nothing that players already have.
    /// </summary>
    public void SetOn(bool areItemsOn, bool isEssenceOn) {
        var isTurnedOn = areItemsOn && !_areItemsOn || isEssenceOn && !_isEssenceOn;
        _areItemsOn = areItemsOn;
        _isEssenceOn = isEssenceOn;

        if (isTurnedOn) {
            MergeWorld();

            foreach (var player in _getPlayers.Invoke().Where(player => _connections.ContainsKey(player.Id))) {
                Update(player);
            }
        }
    }

    /// <summary>
    /// Whether something that is counted is shared.
    /// </summary>
    private bool IsCounterOn(string counter) => counter == SharedItemTable.Essence ? _isEssenceOn : _areItemsOn;

    /// <summary>
    /// Whether what is in an object is shared.
    /// </summary>
    private bool IsObjectOn(ushort index) =>
        Mapping.PersistentBoolIndices.TryGetValue(index, out var item) && SharedItemTable.IsEssenceObject(item.Id)
            ? _isEssenceOn
            : _areItemsOn;

    /// <summary>
    /// Give everyone the things that any player has and that do not count up, and remember which objects are already taken.
    /// </summary>
    private void MergeWorld() {
        _takenBefore.Clear();
        _takenBefore.UnionWith(GetTakenObjects().Where(index => !_entries.ContainsKey(GetObjectSource(index))));

        // Players who did not take the Essence of a boss yet can still do that
        if (!_areItemsOn) {
            return;
        }

        var saves = _getSaveData.Invoke().PlayerSaveData;

        // Players who joined for the first time while the rule was off do get these now. Counted things stay with who has them
        foreach (var skipped in Log.Skipped.Values) {
            skipped.RemoveWhere(id =>
                Log.Entries.Find(entry => entry.Id == id)?.Items.Keys.Any(SharedItemTable.Counters.Contains) != true
            );
        }

        foreach (var name in SharedItemTable.OneTime.Concat(SharedItemTable.Marks.Keys)) {
            if (saves.Values.Any(save => HasValue(save, name, 1))) {
                AddEntry(name, "", new Dictionary<string, int> { [name] = 1 });
            }
        }

        foreach (var pair in SharedItemTable.Levels) {
            var highest = saves.Values.Where(save => IsReal(save, pair.Key)).Select(save => GetNumber(save, pair.Key)).Concat([0]).Max();
            for (var level = pair.Value; level <= highest; level++) {
                AddEntry(GetLevelSource(pair.Key, level), "", new Dictionary<string, int> { [pair.Key] = level });
            }
        }
    }

    /// <summary>
    /// Get the objects with items that any player took.
    /// </summary>
    private IEnumerable<ushort> GetTakenObjects() => _getSaveData.Invoke().PlayerSaveData.Values
        .SelectMany(save => save)
        .Where(data => IsItemObject(data.Key) && IsTrue(data.Value))
        .Select(data => data.Key)
        .Distinct();

    /// <summary>
    /// Whether an object holds an item and every player has their own without this rule.
    /// </summary>
    private static bool IsItemObject(ushort index) =>
        Mapping.PersistentBoolIndices.TryGetValue(index, out var item) && SharedItemTable.IsItem(item.Id) &&
        Mapping.PersistentBoolVarProperties.TryGetValue(item, out var props) &&
        props.SyncType == SaveDataMapping.SyncType.Player;

    private static string GetObjectSource(ushort index) =>
        Mapping.PersistentBoolIndices.TryGetValue(index, out var item) ? $"{item.Id}|{item.SceneName}" : "";

    private static string GetLevelSource(string name, int level) => $"{name}#{level}";

    private static bool IsTrue(byte[] value) => value is { Length: > 0 } && value[0] == 1;

    /// <summary>
    /// Get a whole number, or 1 for something that a player has and 0 if they do not.
    /// </summary>
    private static int GetNumber(Dictionary<ushort, byte[]> save, string name) =>
        SharedItemTable.TryGetIndex(name, out var index) && save.TryGetValue(index, out var value) ? ToNumber(value) : 0;

    private static int ToNumber(byte[] value) => value?.Length switch {
        4 => BitConverter.ToInt32(value, 0),
        1 => value[0],
        _ => 0
    };

    /// <summary>
    /// Whether the stored level of something means that the player has it. The game says that charm 36 would be Void Heart for
    /// everyone in a world where someone got it, also for players without the charm.
    /// </summary>
    private static bool IsReal(Dictionary<ushort, byte[]> save, string name) =>
        name != SharedItemTable.RoyalCharmState || GetNumber(save, "gotCharm_36") == 1;

    /// <summary>
    /// Whether a player has something, or had it and gave it away.
    /// </summary>
    private static bool HasValue(Dictionary<ushort, byte[]> save, string name, int value) =>
        GetNumber(save, name) >= value && IsReal(save, name) ||
        SharedItemTable.GivenAway.TryGetValue(name, out var givenName) && GetNumber(save, givenName) == 1;

    /// <summary>
    /// Store something that everyone gets, unless what it came from already counted. Players who have it already are marked.
    /// </summary>
    /// <returns>The entry for what it came from.</returns>
    private SharedItemEntry AddEntry(string source, string finder, Dictionary<string, int> items) {
        if (_entries.TryGetValue(source, out var entry)) {
            return entry;
        }

        entry = new SharedItemEntry {
            Id = Log.Entries.Count == 0 ? 1 : Log.Entries[Log.Entries.Count - 1].Id + 1,
            Source = source,
            Finder = finder,
            Items = items
        };
        Log.Entries.Add(entry);
        _entries[source] = entry;

        foreach (var save in _getSaveData.Invoke().PlayerSaveData) {
            if (items.Any(item => !SharedItemTable.Counters.Contains(item.Key) && HasValue(save.Value, item.Key, item.Value))) {
                SharedItemLog.Get(Log.Received, save.Key).Add(entry.Id);
            }
        }

        return entry;
    }

    /// <summary>
    /// A player got something. Give it to the others, unless it already counted.
    /// </summary>
    private void Share(ServerPlayerData player, string source, Dictionary<string, int> items) {
        var isNew = !_entries.ContainsKey(source);
        var entry = AddEntry(source, player.Username, items);
        SharedItemLog.Get(Log.Received, player.AuthKey).Add(entry.Id);

        if (!isNew) {
            return;
        }

        Logger.Info($"Shared item from {player.Username}: {source}, {string.Join(", ", items)}");

        foreach (var other in _getPlayers.Invoke()) {
            SendMissing(other);
        }
    }

    /// <summary>
    /// Send a player everything that they still have to get.
    /// </summary>
    private void SendMissing(ServerPlayerData player) {
        if (!_connections.TryGetValue(player.Id, out var connection)) {
            return;
        }

        foreach (var entry in Log.Entries) {
            if (!Log.IsMissing(player.AuthKey, entry.Id) || !connection.Sent.Add(entry.Id)) {
                continue;
            }

            var values = new List<float> { GetSourceIndex(entry.Source) };
            foreach (var item in entry.Items) {
                if (SharedItemTable.TryGetIndex(item.Key, out var index)) {
                    values.AddRange([index, item.Value]);
                }
            }

            _send.Invoke(player.Id, new RoomEvent {
                Type = RoomEventType.ItemGrant,
                Key = entry.Id,
                Text = entry.Finder,
                Values = values.ToArray()
            });
        }
    }

    /// <summary>
    /// Get the index of the object or value that an entry came from, or -1.
    /// </summary>
    private static int GetSourceIndex(string source) {
        var separator = source.LastIndexOf('|');
        if (separator < 0) {
            return SharedItemTable.TryGetIndex(source.Split('#')[0], out var index) ? index : -1;
        }

        return Mapping.PersistentBoolIndices.TryGetValue(new PersistentItemKey {
            Id = source.Substring(0, separator),
            SceneName = source.Substring(separator + 1)
        }, out var objectIndex)
            ? objectIndex
            : -1;
    }

    /// <summary>
    /// Tell a player what they have to get, and which objects other players already took.
    /// </summary>
    private void Update(ServerPlayerData player) {
        SendMissing(player);

        // A player without save data is new in this world, so do not make it here
        _getSaveData.Invoke().PlayerSaveData.TryGetValue(player.AuthKey, out var save);
        SendGone(player, GetTakenObjects()
            .Where(index => IsObjectOn(index) &&
                            !(save != null && save.TryGetValue(index, out var value) && IsTrue(value)))
            .ToList()
        );
    }

    private Dictionary<ushort, byte[]> GetSave(ServerPlayerData player) =>
        _getSaveData.Invoke().GetPlayerSaveData(player.AuthKey);

    /// <summary>
    /// Tell a player that objects are gone, and store that.
    /// </summary>
    private void SendGone(ServerPlayerData player, List<ushort> indices) {
        if (indices.Count == 0) {
            return;
        }

        var save = GetSave(player);
        foreach (var index in indices) {
            save[index] = [1];
        }

        for (var i = 0; i < indices.Count; i += MaxGone) {
            _send.Invoke(player.Id, new RoomEvent {
                Type = RoomEventType.ItemsGone,
                Values = indices.Skip(i).Take(MaxGone).Select(index => (float) index).ToArray()
            });
        }
    }

    /// <summary>
    /// A player connects to the server.
    /// </summary>
    /// <param name="authKey">The authentication key of the player.</param>
    /// <param name="isNew">Whether the player starts from the beginning in this world.</param>
    public void OnConnect(string authKey, bool isNew) {
        if (!isNew) {
            return;
        }

        Log.Received.Remove(authKey);
        Log.Skipped.Remove(authKey);

        var skipped = Log.Entries
            .Where(entry => !(entry.Items.ContainsKey(SharedItemTable.Essence) ? _isEssenceOn : _areItemsOn))
            .Select(entry => entry.Id)
            .ToList();
        if (skipped.Count > 0) {
            SharedItemLog.Get(Log.Skipped, authKey).UnionWith(skipped);
        }
    }

    /// <summary>
    /// A player entered a room. The first time, they get what they missed.
    /// </summary>
    public void OnEnterScene(ServerPlayerData player) {
        if (_connections.TryGetValue(player.Id, out var connection)) {
            connection.PreviousScene = connection.Scene;
            connection.Scene = player.CurrentScene;
            return;
        }

        _connections[player.Id] = new Connection { Scene = player.CurrentScene };
        Update(player);
    }

    /// <summary>
    /// A player left the server. Another player can get the same ID.
    /// </summary>
    public void OnDisconnect(ushort id) => _connections.Remove(id);

    /// <summary>
    /// A value that belongs to one player changed. Share it if it means that they got something.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="index">The index of the value.</param>
    /// <param name="oldValue">The value before, or null if there was none.</param>
    /// <param name="value">The new value.</param>
    public void OnSaveUpdate(ServerPlayerData player, ushort index, byte[] oldValue, byte[] value) {
        if (ToNumber(value) <= ToNumber(oldValue)) {
            return;
        }

        if (IsItemObject(index)) {
            if (!IsTrue(value) || !IsObjectOn(index)) {
                return;
            }

            foreach (var other in _getPlayers.Invoke()) {
                if (other.Id != player.Id && _connections.ContainsKey(other.Id) &&
                    !(GetSave(other).TryGetValue(index, out var otherValue) && IsTrue(otherValue))) {
                    SendGone(other, [index]);
                }
            }

            return;
        }

        if (!_areItemsOn || !Mapping.PlayerDataIndices.TryGetValue(index, out var name)) {
            return;
        }

        if (SharedItemTable.OneTime.Contains(name)) {
            if (IsTrue(value)) {
                Share(player, name, new Dictionary<string, int> { [name] = 1 });
            }
        } else if (SharedItemTable.Marks.TryGetValue(name, out var counter)) {
            if (IsTrue(value)) {
                Share(player, name, new Dictionary<string, int> { [name] = 1, [counter] = 1 });
            }
        } else if (SharedItemTable.Levels.TryGetValue(name, out var firstLevel)) {
            var level = ToNumber(value);
            if (level >= firstLevel && level <= 4 && IsReal(GetSave(player), name)) {
                Share(player, GetLevelSource(name, level), new Dictionary<string, int> { [name] = level });
            }
        }
    }

    /// <summary>
    /// Handle an event from a player. These never go to the other players.
    /// </summary>
    public void Handle(ServerPlayerData player, RoomEvent roomEvent) {
        switch (roomEvent.Type) {
            case RoomEventType.ItemFound:
                HandleFound(player, roomEvent);
                break;
            case RoomEventType.ItemReceived:
                HandleReceived(player, roomEvent.Key);
                break;
        }
    }

    /// <summary>
    /// A player took something that is counted out of an object, or took the Essence of a boss.
    /// </summary>
    private void HandleFound(ServerPlayerData player, RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (roomEvent.Key is < 0 or > ushort.MaxValue || values.Length != 2 ||
            values[0] is not (>= 0 and <= ushort.MaxValue) || values[1] is not (>= 1 and <= SharedItemTable.MaxBossEssence) ||
            !Mapping.PlayerDataIndices.TryGetValue((ushort) values[0], out var counter) ||
            !SharedItemTable.Counters.Contains(counter) || !IsCounterOn(counter)) {
            return;
        }

        var index = (ushort) roomEvent.Key;
        var amount = (int) values[1];
        if (amount != values[1]) {
            return;
        }

        var items = new Dictionary<string, int> { [counter] = amount };

        if (Mapping.PlayerDataIndices.TryGetValue(index, out var mark)) {
            if (counter != SharedItemTable.Essence || !SharedItemTable.EssenceMarks.TryGetValue(mark, out var markValue)) {
                Refuse();
                return;
            }

            // Everyone gets the Essence of the enemies that only they have
            var isEnemyValue = Mapping.TryGetVarProperties(index, out var markProps) && markProps.Enemy;
            if (isEnemyValue && _hasOwnEnemies.Invoke(markProps.Boss)) {
                return;
            }

            // The others do not get to take it too
            items[mark] = markValue;
            Share(player, mark, items);
            return;
        }

        if (!Mapping.PersistentBoolIndices.TryGetValue(index, out var item) ||
            !SharedItemTable.CanHold(item.Id, counter, amount) ||
            !Mapping.PersistentBoolVarProperties.TryGetValue(item, out var props) || props.Enemy || props.Reset ||
            !IsIn(player, item.SceneName) || _takenBefore.Contains(index)) {
            Refuse();
            return;
        }

        Share(player, GetObjectSource(index), items);
        return;

        void Refuse() => Logger.Info($"Refused shared item from {player.Username}: {roomEvent.Key}, {counter} {amount}");
    }

    /// <summary>
    /// Whether a player is in a room, or just left it. The name of the room can be followed by what is in it.
    /// </summary>
    private bool IsIn(ServerPlayerData player, string sceneName) =>
        _connections.TryGetValue(player.Id, out var connection) &&
        (connection.Scene.StartsWith(sceneName) || connection.PreviousScene.StartsWith(sceneName));

    /// <summary>
    /// A player has what the server sent.
    /// </summary>
    private void HandleReceived(ServerPlayerData player, int id) {
        if (!_connections.TryGetValue(player.Id, out var connection) || !connection.Sent.Contains(id) ||
            Log.Entries.Find(entry => entry.Id == id) is not { } received) {
            return;
        }

        SharedItemLog.Get(Log.Received, player.AuthKey).Add(id);

        // The game of the player sends the other values itself
        var index = GetSourceIndex(received.Source);
        if (index >= 0 && IsItemObject((ushort) index)) {
            GetSave(player)[(ushort) index] = [1];
        }
    }
}
