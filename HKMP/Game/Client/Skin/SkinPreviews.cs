// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Small images of the knight who stands in a skin. The texture of a skin is large, so only one is loaded at a time, the
/// frames of the animation are copied out of it, and it is unloaded again.
/// </summary>
internal class SkinPreviews {
    /// <summary>
    /// The height of a frame in pixels.
    /// </summary>
    private const int FrameHeight = 256;

    /// <summary>
    /// The number of previews that are kept. Those that were not shown for the longest time are removed.
    /// </summary>
    private const int MaxPreviews = 12;

    /// <summary>
    /// The skin manager instance.
    /// </summary>
    private readonly SkinManager _skinManager;

    /// <summary>
    /// The previews by the files of the skins. The sheet is null if the texture of the skin can't be loaded.
    /// </summary>
    private readonly Dictionary<SkinFiles, Preview> _previews = new();

    /// <summary>
    /// The skins that are shown, with the most important one first.
    /// </summary>
    private List<SkinFiles> _shownSkins = [];

    /// <summary>
    /// The frames of the animation, or null if they are not known yet.
    /// </summary>
    private tk2dSpriteDefinition[] _frames;

    /// <summary>
    /// The number of frames per second of the animation.
    /// </summary>
    private float _speed;

    /// <summary>
    /// The area in which all the frames fit.
    /// </summary>
    private Bounds _bounds;

    /// <summary>
    /// The width of a frame in pixels.
    /// </summary>
    private int _frameWidth;

    /// <summary>
    /// The material that copies a texture without changing it.
    /// </summary>
    private Material _material;

    /// <summary>
    /// Whether a texture is being loaded.
    /// </summary>
    private bool _isLoading;

    /// <summary>
    /// The width of a preview as part of its height.
    /// </summary>
    public float AspectRatio => _frames == null ? 0.5f : (float) _frameWidth / FrameHeight;

    /// <summary>
    /// The preview of the default skin, or null if it is not available.
    /// </summary>
    public Texture DefaultSheet { get; private set; }

    /// <summary>
    /// The same preview in the size of the texture, on which the built-in skins are drawn.
    /// </summary>
    private RenderTexture _originalSheet;

    public SkinPreviews(SkinManager skinManager) {
        _skinManager = skinManager;
    }

    /// <summary>
    /// Start to show previews, for which the player needs to be in the world.
    /// </summary>
    public void Start() {
        if (_frames == null) {
            FindFrames();
        }

        if (_frames != null && !DefaultSheet && _skinManager.DefaultKnightTexture) {
            var texture = _skinManager.DefaultKnightTexture;
            DefaultSheet = CreateSheet(texture, FrameHeight);

            var frame = _frames[0];
            var size = Vector2.Scale(frame.uvs[2] - frame.uvs[0], new Vector2(texture.width, texture.height)).magnitude;
            var pixelsPerUnit = size / Vector3.Distance(frame.positions[2], frame.positions[0]);
            _originalSheet = CreateSheet(texture, Mathf.CeilToInt(_bounds.size.y * pixelsPerUnit));
        }
    }

    /// <summary>
    /// Free the memory of all previews.
    /// </summary>
    public void Stop() {
        _shownSkins = [];

        foreach (var preview in _previews.Values) {
            Object.Destroy(preview.Sheet);
        }

        _previews.Clear();
        Object.Destroy(DefaultSheet);
        DefaultSheet = null;
        Object.Destroy(_originalSheet);
        _originalSheet = null;
    }

    /// <summary>
    /// Set which skins are shown now, so their previews are made.
    /// </summary>
    /// <param name="skins">The skins, with the most important one first.</param>
    public void SetShown(IEnumerable<InstalledSkin> skins) {
        _shownSkins = skins.Select(skin => skin.Files).ToList();

        foreach (var files in _shownSkins) {
            if (_previews.TryGetValue(files, out var preview)) {
                preview.LastUse = Time.realtimeSinceStartup;
            }
        }

        if (!_isLoading && _frames != null && GetNext() != null) {
            _isLoading = true;
            MonoBehaviourUtil.Instance.StartCoroutine(LoadPreviews());
        }
    }

    /// <summary>
    /// Get the preview of a skin, which has the frames next to each other.
    /// </summary>
    /// <param name="skin">The skin.</param>
    /// <param name="isFailed">Whether the skin can't be shown.</param>
    /// <returns>The texture, or null if it is not available yet.</returns>
    public Texture GetSheet(InstalledSkin skin, out bool isFailed) {
        var isKnown = _previews.TryGetValue(skin.Files, out var preview);
        isFailed = isKnown && !preview.Sheet;
        return isKnown && preview.Sheet ? preview.Sheet : null;
    }

    /// <summary>
    /// Get the part of a preview that shows the current frame of the animation.
    /// </summary>
    public Rect GetFrame() {
        if (_frames == null) {
            return new Rect(0f, 0f, 1f, 1f);
        }

        var index = (int) (Time.unscaledTime * _speed) % _frames.Length;
        return new Rect((float) index / _frames.Length, 0f, 1f / _frames.Length, 1f);
    }

    /// <summary>
    /// Get the first shown skin without a preview.
    /// </summary>
    private SkinFiles GetNext() => _shownSkins.FirstOrDefault(files => !_previews.ContainsKey(files));

    /// <summary>
    /// Make the previews of the shown skins one after the other.
    /// </summary>
    private IEnumerator LoadPreviews() {
        while (GetNext() is { } files) {
            if (files.IsBuiltIn) {
                Texture2D sheet = null;
                if (_originalSheet) {
                    yield return BuiltInSkins.Create(_originalSheet, _frames.Length, files, texture => sheet = texture);
                }

                // It can be closed in the meantime
                if (_shownSkins.Count > 0 && !_previews.ContainsKey(files)) {
                    _previews[files] = new Preview { Sheet = sheet, LastUse = Time.realtimeSinceStartup };
                    RemoveOld();
                } else {
                    Object.Destroy(sheet);
                }

                yield return null;
                continue;
            }

            // Use the texture that a player wears, if there is one
            var texture = _skinManager.GetLoadedKnightTexture(files);
            Texture2D ownTexture = null;

            if (!texture) {
                yield return TextureUtil.LoadFile(files.KnightPath, loadedTexture => ownTexture = loadedTexture);
                texture = ownTexture;
            }

            // It can be closed in the meantime
            if (_shownSkins.Count > 0 && !_previews.ContainsKey(files)) {
                _previews[files] = new Preview {
                    Sheet = texture ? CreateSheet(texture, FrameHeight) : null,
                    LastUse = Time.realtimeSinceStartup
                };
                RemoveOld();

                // The player looks at this one, so they can choose it next
                if (ownTexture && _shownSkins[0] == files && _skinManager.Preload(files, ownTexture)) {
                    ownTexture = null;
                }
            }

            Object.Destroy(ownTexture);
            yield return null;
        }

        _isLoading = false;
    }

    /// <summary>
    /// Free the memory of previews that were not shown for a long time.
    /// </summary>
    private void RemoveOld() {
        foreach (var pair in _previews
                     .Where(pair => !_shownSkins.Contains(pair.Key))
                     .OrderByDescending(pair => pair.Value.LastUse)
                     .Skip(MaxPreviews - _shownSkins.Count)
                     .ToList()
                ) {
            Object.Destroy(pair.Value.Sheet);
            _previews.Remove(pair.Key);
        }
    }

    /// <summary>
    /// Find the frames of the animation in which the knight stands still.
    /// </summary>
    private void FindFrames() {
        var clip = HeroController.instance.GetComponent<tk2dSpriteAnimator>().GetClipByName("Idle");
        var shader = Shader.Find("Hidden/BlitCopy") ?? Shader.Find("Sprites/Default");
        if (clip == null || clip.frames.Length == 0 || shader == null) {
            Logger.Warn("Can't show previews of skins, because the animation or the shader is missing");
            return;
        }

        _frames = clip.frames.Select(frame => frame.spriteCollection.spriteDefinitions[frame.spriteId]).ToArray();
        _speed = clip.fps;
        _material = new Material(shader);

        _bounds = new Bounds(_frames[0].positions[0], Vector3.zero);
        foreach (var position in _frames.SelectMany(frame => frame.positions)) {
            _bounds.Encapsulate(position);
        }

        _frameWidth = Mathf.CeilToInt(FrameHeight * _bounds.size.x / _bounds.size.y);
    }

    /// <summary>
    /// Copy the frames of the animation out of the texture of a skin.
    /// </summary>
    private RenderTexture CreateSheet(Texture texture, int height) {
        var scale = height / _bounds.size.y;
        var width = Mathf.CeilToInt(_bounds.size.x * scale);
        var sheet = new RenderTexture(width * _frames.Length, height, 0, RenderTextureFormat.ARGB32);

        var activeTexture = RenderTexture.active;
        RenderTexture.active = sheet;
        GL.Clear(false, true, Color.clear);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, sheet.width, 0f, sheet.height);

        _material.mainTexture = texture;
        _material.SetPass(0);
        GL.Begin(GL.TRIANGLES);

        for (var i = 0; i < _frames.Length; i++) {
            var frame = _frames[i];
            foreach (var index in frame.indices) {
                var position = (frame.positions[index] - _bounds.min) * scale;
                GL.TexCoord(frame.uvs[index]);
                GL.Vertex3(i * width + position.x, position.y, 0f);
            }
        }

        GL.End();
        GL.PopMatrix();
        RenderTexture.active = activeTexture;
        _material.mainTexture = null;

        return sheet;
    }

    /// <summary>
    /// The preview of one skin.
    /// </summary>
    private class Preview {
        /// <summary>
        /// The frames next to each other, or null if the skin can't be shown.
        /// </summary>
        public Texture Sheet { get; set; }

        /// <summary>
        /// The time at which it was shown last.
        /// </summary>
        public float LastUse { get; set; }
    }
}
