// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Hkmp.Game.Server.Save;

/// <summary>
/// Something that a player got while the rule Shared Items was on, so all players of the world get it.
/// </summary>
internal class SharedItemEntry {
    /// <summary>
    /// The number of this entry in the world.
    /// </summary>
    [JsonProperty("id")]
    public int Id { get; set; }

    /// <summary>
    /// What it came from, which counts once: "object|room", or the name of a value of PlayerData.
    /// </summary>
    [JsonProperty("source")]
    public string Source { get; set; }

    /// <summary>
    /// The name of the player that got it, or an empty string if players had it before the rule was on.
    /// </summary>
    [JsonProperty("by")]
    public string Finder { get; set; } = "";

    /// <summary>
    /// The names of the values of PlayerData with how much is added, or the new value for things that are not counted.
    /// What a player spent is added as a negative amount.
    /// </summary>
    [JsonProperty("items")]
    public Dictionary<string, int> Items { get; set; } = new();
}

/// <summary>
/// Everything that players got while the rule Shared Items was on, and who has which of it. Part of the save data of the
/// world, so players who were away get exactly what they missed.
/// </summary>
internal class SharedItemLog {
    [JsonProperty("entries")]
    public List<SharedItemEntry> Entries { get; set; } = [];

    /// <summary>
    /// The entries that each player has, by authentication key.
    /// </summary>
    [JsonProperty("received")]
    public Dictionary<string, HashSet<int>> Received { get; set; } = new();

    /// <summary>
    /// The entries that each player does not get, because they joined the world for the first time while the rule was off.
    /// </summary>
    [JsonProperty("skipped")]
    public Dictionary<string, HashSet<int>> Skipped { get; set; } = new();

    /// <summary>
    /// Get the entries of a player in one of the dictionaries.
    /// </summary>
    public static HashSet<int> Get(Dictionary<string, HashSet<int>> entries, string authKey) {
        if (!entries.TryGetValue(authKey, out var ids)) {
            entries[authKey] = ids = [];
        }

        return ids;
    }

    /// <summary>
    /// Whether a player still has to get an entry.
    /// </summary>
    public bool IsMissing(string authKey, int id) =>
        !(Received.TryGetValue(authKey, out var received) && received.Contains(id)) &&
        !(Skipped.TryGetValue(authKey, out var skipped) && skipped.Contains(id));

    /// <summary>
    /// Let a player have the same entries as another one, whose save data they get.
    /// </summary>
    public void CopyPlayer(string fromKey, string toKey) {
        Received[toKey] = [..Get(Received, fromKey)];
        Skipped[toKey] = [..Get(Skipped, fromKey)];
    }

    /// <summary>
    /// Get a copy that does not change while it is written to a file.
    /// </summary>
    public SharedItemLog GetCopy() => new() {
        Entries = [..Entries],
        Received = Received.ToDictionary(pair => pair.Key, pair => new HashSet<int>(pair.Value)),
        Skipped = Skipped.ToDictionary(pair => pair.Key, pair => new HashSet<int>(pair.Value))
    };
}
