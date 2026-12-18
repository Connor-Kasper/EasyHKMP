// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Newtonsoft.Json;

namespace Hkmp.Game.Server.Save;

/// <summary>
/// The last place where a player stood still in a shared world, which is where they continue when they join again.
/// </summary>
internal class PlayerLocation {
    [JsonProperty("scene")]
    public string Scene { get; set; }

    [JsonProperty("x")]
    public float X { get; set; }

    [JsonProperty("y")]
    public float Y { get; set; }
}
