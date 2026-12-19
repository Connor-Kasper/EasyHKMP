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
/// Small images of the knight who stands in a skin. They are made for all skins, so the player can go through them quickly.
/// The texture of a skin in the Skins folder is large, so only one is loaded at a time, the frames of the animation are
/// copied out of it, and it is unloaded again.
/// </summary>
internal class SkinPreviews {
    /// <summary>
    /// The height of a frame in pixels.
    /// </summary>
    private const int FrameHeight = 256;

    /// <summary>
    /// The number of previews that are kept. With more skins, those that are the farthest away are removed.
    /// </summary>
    private const int MaxPreviews = 60;

    /// <summary>
    /// The time in seconds for which the previews are kept after they were shown.
    /// </summary>
    private const float KeepTime = 300f;

    /// <summary>
    /// The number of previews that are made at the same time. The game needs the other processors.
    /// </summary>
    private static readonly int MaxLoading = Mathf.Clamp(SystemInfo.processorCount - 2, 1, 3);

    /// <summary>
    /// The skin manager instance.
    /// </summary>
    private readonly SkinManager _skinManager;

    /// <summary>
    /// The previews by the files of the skins. The sheet is null if the texture of the skin can't be loaded.
    /// </summary>
    private readonly Dictionary<SkinFiles, Texture> _previews = new();

    /// <summary>
    /// The skins whose previews are being made.
    /// </summary>
    private readonly List<SkinFiles> _loadingSkins = [];

    /// <summary>
    /// The skins that need a preview, with the most important one first.
    /// </summary>
    private List<SkinFiles> _wantedSkins = [];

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
    /// How often the previews were started or stopped, to notice whether that happened in the meantime.
    /// </summary>
    private int _useCount;

    /// <summary>
    /// How often all previews were removed, for the same reason.
    /// </summary>
    private int _clearCount;

    /// <summary>
    /// The width of a preview as part of its height.
    /// </summary>
    public float AspectRatio => _frames == null ? 0.5f : (float) _frameWidth / FrameHeight;

    /// <summary>
    /// The preview of the default skin, or null if it is not available.
    /// </summary>
    public Texture DefaultSheet { get; private set; }

    /// <summary>
    /// The pixels of the same preview in the size of the texture, on which the built-in skins are drawn. Null if it is not
    /// available.
    /// </summary>
    private byte[] _originalPixels;

    /// <summary>
    /// The width of that preview.
    /// </summary>
    private int _originalWidth;

    public SkinPreviews(SkinManager skinManager) {
        _skinManager = skinManager;

        // The files can be different now
        _skinManager.ReloadedEvent += Clear;
    }

    /// <summary>
    /// Start to show previews, for which the player needs to be in the world.
    /// </summary>
    public void Start() {
        _useCount++;

        // The system can throw away textures that were drawn
        if (IsLost(DefaultSheet) || _previews.Values.Any(IsLost)) {
            Clear();
        }

        if (_frames == null) {
            FindFrames();
        }

        if (_frames != null && !DefaultSheet && _skinManager.DefaultKnightTexture) {
            var texture = _skinManager.DefaultKnightTexture;
            DefaultSheet = CreateSheet(texture, FrameHeight);

            var frame = _frames[0];
            var size = Vector2.Scale(frame.uvs[2] - frame.uvs[0], new Vector2(texture.width, texture.height)).magnitude;
            var pixelsPerUnit = size / Vector3.Distance(frame.positions[2], frame.positions[0]);
            SetOriginal(CreateSheet(texture, Mathf.CeilToInt(_bounds.size.y * pixelsPerUnit)));
        }
    }

    /// <summary>
    /// Read the pixels of the normal knight, on which the built-in skins are drawn.
    /// </summary>
    /// <param name="sheet">The image of the knight, which is destroyed.</param>
    private void SetOriginal(RenderTexture sheet) {
        var texture = new Texture2D(sheet.width, sheet.height, TextureFormat.RGBA32, false);
        var activeTexture = RenderTexture.active;
        RenderTexture.active = sheet;
        texture.ReadPixels(new Rect(0f, 0f, sheet.width, sheet.height), 0, 0, false);
        RenderTexture.active = activeTexture;

        _originalPixels = texture.GetRawTextureData();
        _originalWidth = sheet.width;
        Object.Destroy(texture);
        Object.Destroy(sheet);
    }

    private static bool IsLost(Texture texture) => texture is RenderTexture sheet && sheet && !sheet.IsCreated();

    /// <summary>
    /// Stop to make previews. Those that exist are kept for a while, so they are there at once the next time.
    /// </summary>
    public void Stop() {
        _useCount++;
        _wantedSkins = [];
        MonoBehaviourUtil.Instance.StartCoroutine(ClearLater());
    }

    private IEnumerator ClearLater() {
        var useCount = _useCount;
        yield return new WaitForSecondsRealtime(KeepTime);
        if (useCount == _useCount) {
            Clear();
        }
    }

    /// <summary>
    /// Free the memory of all previews.
    /// </summary>
    private void Clear() {
        _clearCount++;
        _wantedSkins = [];

        foreach (var sheet in _previews.Values) {
            Object.Destroy(sheet);
        }

        _previews.Clear();
        Object.Destroy(DefaultSheet);
        DefaultSheet = null;
        _originalPixels = null;
    }

    /// <summary>
    /// Set which skins need previews, so those that are missing are made.
    /// </summary>
    /// <param name="skins">The skins, with the most important one first.</param>
    public void SetWanted(IEnumerable<InstalledSkin> skins) {
        _wantedSkins = skins.Select(skin => skin.Files).Take(MaxPreviews).ToList();
        LoadNext();
    }

    /// <summary>
    /// Get the preview of a skin, which has the frames next to each other.
    /// </summary>
    /// <param name="skin">The skin.</param>
    /// <param name="isFailed">Whether the skin can't be shown.</param>
    /// <returns>The texture, or null if it is not available yet.</returns>
    public Texture GetSheet(InstalledSkin skin, out bool isFailed) {
        isFailed = _previews.TryGetValue(skin.Files, out var sheet) && !sheet;
        return sheet ? sheet : null;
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
    /// Get the first skin whose preview can be started now.
    /// </summary>
    private SkinFiles GetNext() => _wantedSkins.FirstOrDefault(files =>
        !_previews.ContainsKey(files) && !_loadingSkins.Contains(files) &&
        (files.IsBuiltIn || _loadingSkins.All(other => other.IsBuiltIn))
    );

    /// <summary>
    /// Start to make the next previews, if there are not enough already.
    /// </summary>
    private void LoadNext() {
        while (_frames != null && _loadingSkins.Count < MaxLoading && GetNext() is { } files) {
            _loadingSkins.Add(files);
            MonoBehaviourUtil.Instance.StartCoroutine(LoadPreview(files));
        }
    }

    /// <summary>
    /// Make the preview of a skin.
    /// </summary>
    private IEnumerator LoadPreview(SkinFiles files) {
        var clearCount = _clearCount;
        Texture sheet = null;

        if (files.IsBuiltIn) {
            if (_originalPixels != null) {
                yield return BuiltInSkins.Create(
                    _originalPixels, _originalWidth, _frames.Length, files, texture => sheet = texture
                );
            }
        } else {
            // Use the texture that a player wears, if there is one
            var texture = _skinManager.GetLoadedKnightTexture(files);
            Texture2D ownTexture = null;

            if (!texture) {
                yield return TextureUtil.LoadFile(files.KnightPath, loadedTexture => ownTexture = loadedTexture);
                texture = ownTexture;
            }

            if (texture) {
                sheet = CreateSheet(texture, FrameHeight);
            }

            // If the player looks at this one, they can choose it next
            if (!ownTexture || _wantedSkins.FirstOrDefault() != files || !_skinManager.Preload(files, ownTexture)) {
                Object.Destroy(ownTexture);
            }
        }

        // Everything can be removed in the meantime
        if (clearCount == _clearCount) {
            _previews[files] = sheet;
            RemoveOld();
        } else {
            Object.Destroy(sheet);
        }

        yield return null;

        _loadingSkins.Remove(files);
        LoadNext();
    }

    /// <summary>
    /// Free the memory of previews if there are too many.
    /// </summary>
    private void RemoveOld() {
        if (_previews.Count <= MaxPreviews) {
            return;
        }

        foreach (var files in _previews.Keys.Where(files => !_wantedSkins.Contains(files)).ToList()) {
            Object.Destroy(_previews[files]);
            _previews.Remove(files);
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
}
