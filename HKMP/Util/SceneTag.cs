namespace Hkmp.Util;

/// <summary>
/// A short number that stands for a scene. Entity IDs start over in every scene, so messages about entities carry the tag
/// of their scene to tell them apart from messages about the scene before or after it.
/// </summary>
internal static class SceneTag {
    /// <summary>
    /// The tag for no scene at all.
    /// </summary>
    public const ushort None = 0;

    /// <summary>
    /// Get the tag of the scene with the given name. This is the same on every computer (FNV-1a hash, folded to 16 bits).
    /// </summary>
    /// <param name="sceneName">The name of the scene, which can be null or empty.</param>
    /// <returns>The tag, which is only <see cref="None"/> if there is no name.</returns>
    public static ushort Get(string sceneName) {
        if (string.IsNullOrEmpty(sceneName)) {
            return None;
        }

        unchecked {
            var hash = 2166136261u;
            foreach (var character in sceneName) {
                hash = (hash ^ character) * 16777619u;
            }

            var tag = (ushort) (hash ^ (hash >> 16));
            return tag == None ? (ushort) 1 : tag;
        }
    }
}
