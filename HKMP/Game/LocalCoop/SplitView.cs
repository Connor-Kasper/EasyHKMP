// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Split screen in the hidden copy of the game: it has no window, so this draws its picture into memory for the other copy.
/// </summary>
internal class SplitView {
    /// <summary>
    /// How many pictures can be on their way from the graphics card at the same time.
    /// </summary>
    private const int MaxRequests = 3;

    private readonly SplitPicture _picture;
    private readonly SplitCamera _camera = new();

    private RenderTexture _target;
    private Texture2D _texture;
    private byte[] _pixels;
    private int _numRequests;
    private bool _isActive;
    private int _width;
    private int _height;

    public SplitView(ulong token) {
        _picture = new SplitPicture(token, false);
    }

    public void Register() {
        _camera.Register();
        On.CameraController.LateUpdate += OnLateUpdate;
    }

    /// <summary>
    /// Choose how large the picture is, and whether one is needed right now.
    /// </summary>
    public void Set(bool isActive, int width, int height) {
        _isActive = isActive && width > 0 && height > 0;
        _width = Mathf.Min(width, SplitPicture.MaxWidth);
        _height = Mathf.Min(height, SplitPicture.MaxHeight);
        if (_isActive) {
            _camera.Set(true, new Rect(0f, 0f, 1f, 1f), (float) _width / _height);
        }
    }

    private void OnLateUpdate(On.CameraController.orig_LateUpdate orig, CameraController self) {
        orig(self);

        try {
            if (_isActive && _numRequests < MaxRequests) {
                Draw();
            }
        } catch (Exception e) {
            Logger.Error($"Could not draw the picture of player 2:\n{e}");
        }
    }

    private void Draw() {
        if (!_target || _target.width != _width || _target.height != _height) {
            var old = _target;
            _target = new RenderTexture(_width, _height, 24, RenderTextureFormat.ARGB32) { name = "HKMP player 2" };
            _target.Create();
            foreach (var camera in Camera.allCameras.Where(camera => old && camera.targetTexture == old)) {
                camera.targetTexture = _target;
            }

            if (old) {
                Object.Destroy(old);
            }

            _pixels = new byte[_width * _height * 4];
        }

        // Without a window, the game does not draw by itself
        foreach (var camera in Camera.allCameras.OrderBy(camera => camera.depth)) {
            if (!camera.targetTexture) {
                camera.targetTexture = _target;
            }

            if (camera.targetTexture == _target) {
                // Otherwise it can have the shape of the window that there is not
                var area = camera.rect;
                camera.aspect = area.width * _width / (area.height * _height);
            }

            camera.Render();
        }

        if (!SystemInfo.supportsAsyncGPUReadback) {
            ReadNow();
            return;
        }

        _numRequests++;
        AsyncGPUReadback.Request(_target, 0, TextureFormat.RGBA32, OnRead);
    }

    /// <summary>
    /// Read the picture while everything else waits, for graphics cards that can't do it on the side.
    /// </summary>
    private void ReadNow() {
        if (!_texture || _texture.width != _width || _texture.height != _height) {
            if (_texture) {
                Object.Destroy(_texture);
            }

            _texture = new Texture2D(_width, _height, TextureFormat.RGBA32, false);
        }

        var active = RenderTexture.active;
        RenderTexture.active = _target;
        _texture.ReadPixels(new Rect(0f, 0f, _width, _height), 0, 0, false);
        RenderTexture.active = active;

        _texture.GetRawTextureData<byte>().CopyTo(_pixels);
        _picture.Write(_pixels, _width, _height);
    }

    private void OnRead(AsyncGPUReadbackRequest request) {
        _numRequests--;
        if (request.hasError || request.width != _width || request.height != _height) {
            return;
        }

        request.GetData<byte>().CopyTo(_pixels);
        _picture.Write(_pixels, _width, _height);
    }
}
