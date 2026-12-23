// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Entity.Component;
using Hkmp.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity; 

/// <summary>
/// Static class that manages loading and storing of entity data. Such as names of game objects, names of FSMs and
/// corresponding types.
/// </summary>
internal static class EntityRegistry {
    /// <summary>
    /// The file path of the embedded resource file for the entity registry.
    /// </summary>
    private const string EntityRegistryFilePath = "Hkmp.Resource.entity-registry.json";
    
    /// <summary>
    /// List of all entity registry entries that are loaded from the embedded file.
    /// </summary>
    private static List<EntityRegistryEntry> Entries { get; }

    static EntityRegistry() {
        Entries = FileUtil.LoadObjectFromEmbeddedJson<List<EntityRegistryEntry>>(EntityRegistryFilePath);
        if (Entries == null) {
            Logger.Warn("Could not load entity registry");
        }
    }

    /// <summary>
    /// Try to get the corresponding entry from the given enumerable of entries and the given game object.
    /// </summary>
    /// <param name="gameObject">The game object to find the entry for.</param>
    /// <param name="foundEntry">The entry if it was found; otherwise null.</param>
    /// <returns>true if the entry was found; otherwise false.</returns>
    public static bool TryGetEntry(
        GameObject gameObject,
        out EntityRegistryEntry foundEntry
    ) {
        return TryGetEntry(Entries, gameObject, out foundEntry);
    }

    /// <summary>
    /// Try to get the corresponding entry from the given enumerable of entries and the given game object.
    /// </summary>
    /// <param name="entries">The enumerable of entries to check for.</param>
    /// <param name="gameObject">The game object to find the entry for.</param>
    /// <param name="foundEntry">The entry if it was found; otherwise null.</param>
    /// <returns>true if the entry was found; otherwise false.</returns>
    public static bool TryGetEntry(
        IEnumerable<EntityRegistryEntry> entries, 
        GameObject gameObject, 
        out EntityRegistryEntry foundEntry
    ) {
        var longestBaseName = 0;
        foundEntry = null;

        if (!gameObject) {
            return false;
        }

        // Asked once, because each time the game makes a new copy, and this is done for every spawned object
        var name = gameObject.name;
        PlayMakerFSM[] fsms = null;

        foreach (var entry in entries) {
            if (!name.Contains(entry.BaseObjectName)) {
                continue;
            }

            // If the entry has an FSM name defined and the child object does not have any FSM components
            // that match this name, we continue
            fsms ??= entry.FsmName == null ? null : gameObject.GetComponents<PlayMakerFSM>();
            if (entry.FsmName != null && !fsms.Any(
                    childFsm => childFsm.Fsm.Name.Equals(entry.FsmName)
            )) {
                continue;
            }

            // If the entry has a parent name defined, we need to check if the parent of the game object matches it
            if (entry.ParentName != null) {
                var parent = gameObject.transform.parent;
                // No parent at all, so it trivially doesn't match the name
                if (!parent) {
                    continue;
                }

                if (!parent.gameObject.name.Contains(entry.ParentName)) {
                    continue;
                }
            }

            // If the entry has a scene name defined, the scene of the object needs to start with it
            if (entry.SceneName != null && gameObject.scene.name?.StartsWith(entry.SceneName) != true) {
                continue;
            }

            // Specifically check for entries that don't have a defined FSM whether they contain the
            // correct component(s)
            if (entry.Type == EntityType.CameraLockArea) {
                if (!gameObject.GetComponent<CameraLockArea>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.DreamPlatform) {
                if (!gameObject.GetComponent<DreamPlatform>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.Tiktik) {
                if (!gameObject.GetComponent<Climber>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.VengeflySummon) {
                if (!gameObject.GetComponent<EnemySpawner>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.CollectorJar) {
                if (!gameObject.GetComponent<SpawnJarControl>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.Garpede) {
                if (!gameObject.GetComponent<BigCentipede>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.ShadowCreeper) {
                if (!gameObject.GetComponent<Crawler>()) {
                    continue;
                }
            } else if (entry.Type == EntityType.GrimmFireball) {
                if (!gameObject.GetComponent<GrimmballControl>()) {
                    continue;
                }
            }

            var baseNameLength = entry.BaseObjectName.Length;
            if (baseNameLength > longestBaseName) {
                longestBaseName = baseNameLength;
                foundEntry = entry;
            }
        }

        if (longestBaseName == 0) {
            foundEntry = null;
            return false;
        }

        return true;
    }
}

/// <summary>
/// Class representing a single entry in the entity registry that contains the relevant data for an entity type.
/// </summary>
internal class EntityRegistryEntry {
    /// <summary>
    /// The base of the game object name of the entity.
    /// For example: "Zombie Leaper", which in-game can be represented as "Zombie Leaper (Clone) (1)"
    /// </summary>
    [JsonProperty("base_object_name")]
    public string BaseObjectName { get; set; }
    
    /// <summary>
    /// The type of the entity.
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    [JsonProperty("type")]
    public EntityType Type { get; set; }
    
    /// <summary>
    /// The name of the FSM that this entity has. Can be empty if the entity does not have a FSM.
    /// </summary>
    [JsonProperty("fsm_name")]
    public string FsmName { get; set; }
    
    /// <summary>
    /// The name of the parent of this object. Can be empty if there is no parent or it is not relevant.
    /// </summary>
    [JsonProperty("parent_name")]
    public string ParentName { get; set; }

    /// <summary>
    /// The start of the name of the scene that the object is in. Can be empty if it is not relevant. For example, only in
    /// Godhome do all objects with a certain name belong to a fight, instead of to something that one player does.
    /// </summary>
    [JsonProperty("scene_name")]
    public string SceneName { get; set; }

    /// <summary>
    /// Array of additional entity component that should be initialized for the entity.
    /// </summary>
    [JsonProperty("components")]
    public EntityComponentType[] ComponentTypes { get; set; }

    /// <summary>
    /// List of entries that are children of this entry.
    /// </summary>
    [JsonProperty("children")]
    public List<EntityRegistryEntry> Children { get; set; }
}
