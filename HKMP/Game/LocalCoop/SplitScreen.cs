// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Split screen in the copy of the game that is shown: its own picture is in the left half, and the one of the hidden copy in the
/// right half.
/// </summary>
internal class SplitScreen {
    /// <summary>
    /// The width of the line in the middle, compared to the screen.
    /// </summary>
    private const float LineWidth = 0.0025f;

    private readonly CoopHost _coop;
    private readonly SplitPicture _picture;
    private readonly SplitCamera _camera = new();

    private GameObject _canvas;
    private RawImage _image;
    private Texture2D _texture;
    private bool _hasPicture;

    public SplitScreen(CoopHost coop, ulong token) {
        _coop = coop;
        _picture = new SplitPicture(token, true);
    }

    public void Register() {
        _camera.Register();
        On.CameraController.LateUpdate += OnLateUpdate;

        _canvas = new GameObject("HKMP split screen");
        Object.DontDestroyOnLoad(_canvas);
        var canvas = _canvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -100;

        AddImage<Image>(0.5f, 1f).color = Color.black;
        _image = AddImage<RawImage>(0.5f + LineWidth / 2f, 1f);
        _canvas.SetActive(false);
    }

    public void Deregister() {
        _camera.Deregister();
        On.CameraController.LateUpdate -= OnLateUpdate;
        if (_canvas) {
            Object.Destroy(_canvas);
        }

        if (_texture) {
            Object.Destroy(_texture);
        }

        _picture.Dispose();
    }

    private void OnLateUpdate(On.CameraController.orig_LateUpdate orig, CameraController self) {
        _coop.ShowPlayerTwo();
        orig(self);
    }

    private T AddImage<T>(float left, float right) where T : Graphic {
        var child = new GameObject("Image");
        child.transform.SetParent(_canvas.transform, false);
        var image = child.AddComponent<T>();
        image.raycastTarget = false;
        image.rectTransform.anchorMin = new Vector2(left, 0f);
        image.rectTransform.anchorMax = new Vector2(right, 1f);
        image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
        return image;
    }

    /// <summary>
    /// Get how large the picture of player 2 has to be.
    /// </summary>
    public static void GetSize(out int width, out int height) {
        var scale = Mathf.Min(1f, (float) SplitPicture.MaxHeight / Screen.height, SplitPicture.MaxWidth * 2f / Screen.width);

        // Some graphics cards only copy pictures quickly if their width is a multiple of this
        width = Mathf.Max(16, (int) (Screen.width / 2f * scale) / 8 * 8);
        height = Mathf.Max(16, (int) (Screen.height * scale) / 2 * 2);
    }

    /// <summary>
    /// Show the newest picture of player 2.
    /// </summary>
    /// <param name="isPaused">Whether the pause menu is open, which gets the whole screen.</param>
    public void Update(bool isPaused) {
        var isPlaying = _coop.Guest.Stage == GuestStage.Playing;
        if (!isPlaying) {
            _hasPicture = false;
        }

        if (isPlaying && _picture.HasNew) {
            var pixels = _picture.Read(out var width, out var height, out var size);
            if (pixels != IntPtr.Zero) {
                if (!_texture || _texture.width != width || _texture.height != height) {
                    if (_texture) {
                        Object.Destroy(_texture);
                    }

                    _texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                    _image.texture = _texture;
                }

                _texture.LoadRawTextureData(pixels, size);
                _texture.Apply(false);
                _hasPicture = true;
            }
        }

        var isSplit = _hasPicture && !isPaused;
        if (_canvas.activeSelf != isSplit) {
            _canvas.SetActive(isSplit);
        }

        var ownWidth = 0.5f - LineWidth / 2f;
        _camera.Set(isSplit, new Rect(0f, 0f, ownWidth, 1f), ownWidth * Screen.width / Screen.height);
    }
}
