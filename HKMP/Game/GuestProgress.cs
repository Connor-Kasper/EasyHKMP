// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Game;

/// <summary>
/// Counters that normally only the player who simulates a room may change, because the same thing happens in every game
/// there. In some rooms only the player who does something counts it, such as taking Brumm's flame or handing over
/// flames to Grimm. Without this, it would be lost if another player simulates that room.
/// </summary>
internal static class GuestProgress {
    /// <summary>
    /// Whether any player may change the counter with the given name in the given room.
    /// </summary>
    /// <param name="name">The name of the PlayerData variable.</param>
    /// <param name="scene">The name of the room of the player.</param>
    public static bool IsAllowed(string name, string scene) => name switch {
        // Brumm's flame, and handing over the flames in Grimm's tent
        "flamesCollected" => scene is "Room_spider_small" or "Grimm_Main_Tent",
        // The spirits that are freed with the Dream Nail. Each of them is saved too, so it can't be counted twice
        "gladeGhostsKilled" => scene is "Cliffs_05" or "Fungus1_24" or "Fungus3_23" or "Hive_05" or "RestingGrounds_08" or "Ruins_Bathhouse" or "Ruins_Elevator" or "Town",
        // The locks of the pantheon doors break for the player who walks up to them. Pantheons are completed in other rooms
        "bossDoorStateTier1" or "bossDoorStateTier2" or "bossDoorStateTier3" or "bossDoorStateTier4" or "bossDoorStateTier5" => scene is "GG_Atrium" or "GG_Atrium_Roof",
        // Anyone can start a tram from inside, or call it from its stations
        "tramLowerPosition" => scene is "Room_Tram" or "Abyss_03" or "Abyss_03_b" or "Abyss_03_c",
        "tramRestingGroundsPosition" => scene is "Room_Tram_RG" or "Crossroads_46" or "Crossroads_46b",
        _ => false
    };
}
