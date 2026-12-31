// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Hkmp.Game.Randomizer;

/// <summary>
/// Which item lies at which place in a randomized world. The server stores it with the world and sends it to everyone who joins.
/// The places are stored one by one and not made from the seed again, so a later version with other places or rules does not
/// change a world that was started before.
/// </summary>
internal class RandomizerData {
    /// <summary>
    /// The version of the places and rules that this was made with.
    /// </summary>
    [JsonProperty("version")]
    public int Version { get; set; }

    /// <summary>
    /// The seed that this was made with, to find out what happened if something is wrong.
    /// </summary>
    [JsonProperty("seed")]
    public uint Seed { get; set; }

    /// <summary>
    /// The name of the item in PlayerData by its place, which is the ID of the object and its room: "Shiny Item|Crossroads_10".
    /// </summary>
    [JsonProperty("placements")]
    public Dictionary<string, string> Placements { get; set; } = new();

    /// <summary>
    /// Mix up the items for a new world.
    /// </summary>
    public static RandomizerData Create(uint seed) => new() {
        Version = RandomizerLogic.Version,
        Seed = seed,
        Placements = RandomizerGenerator.Generate(seed)
    };

    /// <summary>
    /// Get the name of a place.
    /// </summary>
    public static string GetPlace(string id, string sceneName) => $"{id}|{sceneName}";

    /// <summary>
    /// Get the item at a place.
    /// </summary>
    /// <returns>Whether the place is randomized.</returns>
    public bool TryGet(string id, string sceneName, out string item) => Placements.TryGetValue(GetPlace(id, sceneName), out item);

    /// <summary>
    /// Whether there is something in this that can be used. A damaged save file can have anything in it.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => Placements is { Count: > 0 } && Placements.Values.All(RandomizerLogic.IsItem);
}
