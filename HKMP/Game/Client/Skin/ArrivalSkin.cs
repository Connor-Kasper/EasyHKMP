// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections;
using System.Linq;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The skin of the knight that arrives in a dream or in a room of Godhome. For this moment, the game hides the player and
/// shows another object with its own texture.
/// </summary>
internal class ArrivalSkin {
    /// <summary>
    /// The name of the sprite collection of that object.
    /// </summary>
    private const string CollectionName = "Knight Dream Cutscene Cln";

    /// <summary>
    /// The normal texture. Static, so the game doesn't unload it while its material has another one.
    /// </summary>
    private static Texture _original;

    /// <summary>
    /// The sprite collection, or null if it is not loaded. The game only loads it in rooms that use it.
    /// </summary>
    private tk2dSpriteCollectionData _collection;

    /// <summary>
    /// The skin of the local player, or null for the default skin.
    /// </summary>
    private SkinFiles _files;

    /// <summary>
    /// The texture with the skin, or null if there is none yet.
    /// </summary>
    private Texture _texture;

    /// <summary>
    /// The drawing of the texture if it is a built-in skin.
    /// </summary>
    private SkinDrawing _drawing;

    /// <summary>
    /// Whether the texture was started for the current skin.
    /// </summary>
    private bool _isStarted;

    public void RegisterHooks() {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    /// <summary>
    /// Set the skin of the local player.
    /// </summary>
    /// <param name="files">The files of the skin, or null for the default skin.</param>
    public void SetSkin(SkinFiles files) {
        if (files == _files) {
            return;
        }

        _files = files;
        _isStarted = false;
        SetTexture(_original);

        _drawing?.Destroy();
        if (_drawing == null && _texture) {
            Object.Destroy(_texture);
        }

        _drawing = null;
        _texture = null;
        Apply();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        if (_files != null) {
            Apply();
        }
    }

    /// <summary>
    /// Show the skin if the room uses the texture, and create it if that did not happen yet.
    /// </summary>
    private void Apply() {
        if (!_collection) {
            _collection = Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>()
                .FirstOrDefault(collection => collection.name == CollectionName);
            if (!_collection) {
                return;
            }
        }

        var material = GetMaterial();
        if (_files == null || !material) {
            return;
        }

        if (!_isStarted) {
            _isStarted = true;
            _original = material.mainTexture;
            MonoBehaviourUtil.Instance.StartCoroutine(_files.IsBuiltIn ? Draw() : Load(_files));
        }

        // It can be loaded again with the normal texture
        if (_texture) {
            SetTexture(_texture);
        }
    }

    /// <summary>
    /// Draw a built-in skin.
    /// </summary>
    private IEnumerator Draw() {
        var drawing = new SkinDrawing(
            _original,
            _collection.spriteDefinitions.Where(sprite => sprite.material && sprite.material.mainTexture == _original),
            _files
        );
        _drawing = drawing;
        _texture = drawing.Texture;

        // All of it is seen within the next seconds
        drawing.Prefer("");
        while (_drawing == drawing && !drawing.IsComplete) {
            drawing.Update();
            yield return null;
        }

        if (_drawing == drawing) {
            drawing.DestroyUsedTextures();
        }
    }

    /// <summary>
    /// Load the image of a skin in the Skins folder. Many have none.
    /// </summary>
    private IEnumerator Load(SkinFiles files) {
        var path = SkinLoader.FindArrivalTexture(files);
        if (path == null) {
            yield break;
        }

        Texture loadedTexture = null;
        yield return TextureUtil.LoadFile(path, texture => loadedTexture = texture);

        if (_files != files) {
            Object.Destroy(loadedTexture);
        } else if (loadedTexture) {
            _texture = loadedTexture;
            SetTexture(loadedTexture);
        }
    }

    private Material GetMaterial() => _collection
        ? _collection.spriteDefinitions.FirstOrDefault(sprite => sprite.material)?.material
        : null;

    private void SetTexture(Texture texture) {
        var material = GetMaterial();
        if (material && texture) {
            material.mainTexture = texture;
        }
    }
}
