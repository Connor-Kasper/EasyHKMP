using System;
using UnityEngine;

namespace Hkmp.Util;

/// <summary>
/// Class for utilities regarding textures.
/// </summary>
internal static class TextureUtil {
    /// <summary>
    /// Unity's method that loads an image into a texture. Looked up by name, because the module it is in can't be
    /// referenced in Hollow Knight 1.5.12620: it is made for .NET Standard 2.1.
    /// </summary>
    private static readonly Func<Texture2D, byte[], bool, bool> Load =
        (Func<Texture2D, byte[], bool, bool>) Delegate.CreateDelegate(
            typeof(Func<Texture2D, byte[], bool, bool>),
            Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule", true)
                .GetMethod("LoadImage", [typeof(Texture2D), typeof(byte[]), typeof(bool)])!
        );

    /// <summary>
    /// Load a PNG or JPG image into a texture. The texture can't be read afterwards.
    /// </summary>
    /// <param name="texture">The texture to load the image into.</param>
    /// <param name="bytes">The bytes of the image file.</param>
    /// <returns>true if the image could be loaded, false otherwise.</returns>
    public static bool LoadImage(Texture2D texture, byte[] bytes) {
        return Load(texture, bytes, true);
    }
}
