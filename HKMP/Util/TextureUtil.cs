using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using Logger = Hkmp.Logging.Logger;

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
    /// Unity's method that creates a request for an image. Looked up by name for the same reason.
    /// </summary>
    private static readonly Func<Uri, bool, UnityWebRequest> CreateRequest =
        (Func<Uri, bool, UnityWebRequest>) Delegate.CreateDelegate(
            typeof(Func<Uri, bool, UnityWebRequest>),
            Type.GetType("UnityEngine.Networking.UnityWebRequestTexture, UnityEngine.UnityWebRequestTextureModule", true)
                .GetMethod("GetTexture", [typeof(Uri), typeof(bool)])!
        );

    /// <summary>
    /// Unity's method that gets the texture of a finished request. Looked up by name for the same reason.
    /// </summary>
    private static readonly Func<UnityWebRequest, Texture2D> GetContent =
        (Func<UnityWebRequest, Texture2D>) Delegate.CreateDelegate(
            typeof(Func<UnityWebRequest, Texture2D>),
            Type.GetType("UnityEngine.Networking.DownloadHandlerTexture, UnityEngine.UnityWebRequestTextureModule", true)
                .GetMethod("GetContent", [typeof(UnityWebRequest)])!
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

    /// <summary>
    /// Load a PNG or JPG file into a texture that can't be read afterwards. The image is decoded on another thread, so large
    /// ones don't hold up the game.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="onLoaded">Called with the texture, unless it could not be loaded.</param>
    public static IEnumerator LoadFile(string path, Action<Texture2D> onLoaded) {
        using var request = CreateRequest(new Uri(path), true);
        yield return request.SendWebRequest();

        if (!string.IsNullOrEmpty(request.error)) {
            Logger.Warn($"Could not load an image: {request.error}");
            yield break;
        }

        var texture = GetContent(request);
        if (texture) {
            texture.wrapMode = TextureWrapMode.Clamp;
            onLoaded.Invoke(texture);
        }
    }
}
