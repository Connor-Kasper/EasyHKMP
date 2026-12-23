// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;

namespace Hkmp.Game.Client.Save; 

/// <summary>
/// Class to identify a persistent item by its ID and scene name.
/// </summary>
internal class PersistentItemKey : IEquatable<PersistentItemKey> {
    /// <summary>
    /// The ID of the item.
    /// </summary>
    public string Id { get; init; }
    /// <summary>
    /// The name of the scene of the item.
    /// </summary>
    public string SceneName { get; init; }

    /// <inheritdoc />
    public bool Equals(PersistentItemKey other) {
        if (ReferenceEquals(null, other)) {
            return false;
        }

        if (ReferenceEquals(this, other)) {
            return true;
        }

        return Id == other.Id && SceneName == other.SceneName;
    }

    /// <inheritdoc />
    public override bool Equals(object obj) {
        if (ReferenceEquals(null, obj)) {
            return false;
        }

        if (ReferenceEquals(this, obj)) {
            return true;
        }

        if (obj.GetType() != GetType()) {
            return false;
        }

        return Equals((PersistentItemKey) obj);
    }

    /// <inheritdoc />
    public override int GetHashCode() {
        unchecked {
            return ((Id != null ? Id.GetHashCode() : 0) * 397) ^ (SceneName != null ? SceneName.GetHashCode() : 0);
        }
    }
    
    public static bool operator ==(PersistentItemKey left, PersistentItemKey right) {
        return Equals(left, right);
    }

    public static bool operator !=(PersistentItemKey left, PersistentItemKey right) {
        return !Equals(left, right);
    }

    /// <summary>
    /// The key under which the game saves the state of this object. Some objects carry their own ID or scene name, for
    /// example a lever in Ruins1_05c that saves itself as part of Ruins1_05. Otherwise the game uses the name of the
    /// object and its room.
    /// </summary>
    public static PersistentItemKey Of(PersistentBoolItem item) => new() {
        Id = string.IsNullOrEmpty(item.persistentBoolData?.id) ? item.name : item.persistentBoolData.id,
        SceneName = string.IsNullOrEmpty(item.persistentBoolData?.sceneName)
            ? global::GameManager.GetBaseSceneName(item.gameObject.scene.name)
            : item.persistentBoolData.sceneName
    };

    /// <inheritdoc cref="Of(PersistentBoolItem)"/>
    public static PersistentItemKey Of(PersistentIntItem item) => new() {
        Id = string.IsNullOrEmpty(item.persistentIntData?.id) ? item.name : item.persistentIntData.id,
        SceneName = string.IsNullOrEmpty(item.persistentIntData?.sceneName)
            ? global::GameManager.GetBaseSceneName(item.gameObject.scene.name)
            : item.persistentIntData.sceneName
    };

    /// <summary>
    /// Keys under which older versions of the mod saved objects that the game saves under another key, with that key.
    /// </summary>
    private static readonly Dictionary<PersistentItemKey, PersistentItemKey> OldKeys = new() {
        [new PersistentItemKey { Id = "Shiny Item", SceneName = "Ruins1_05c" }] =
            new PersistentItemKey { Id = "Shiny Item", SceneName = "Ruins1_05" },
        [new PersistentItemKey { Id = "Shiny Item", SceneName = "Deepnest_26b" }] =
            new PersistentItemKey { Id = "Shiny Item", SceneName = "Deepnest_26" }
    };

    /// <summary>
    /// The key that the game uses for this key from a save file of an older version, or this key itself.
    /// </summary>
    public PersistentItemKey GetCurrent() => OldKeys.TryGetValue(this, out var key) ? key : this;

    /// <inheritdoc />
    public override string ToString() {
        return $"({Id}, {SceneName})";
    }
}
