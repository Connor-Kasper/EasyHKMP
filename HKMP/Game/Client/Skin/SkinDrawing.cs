// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Draws a built-in skin onto a copy of a texture of the game. It does so one picture at a time, with those that are seen
/// next first, so the skin can be used long before all of it is drawn.
/// </summary>
internal class SkinDrawing {
    /// <summary>
    /// How many pictures can be on their way from the graphics card or be drawn at the same time.
    /// </summary>
    private const int MaxOpen = 24;

    /// <summary>
    /// The time in seconds between the starts of pictures that nobody needs right now. They are drawn one at a time, so this
    /// takes a while, but the game and the computer hardly notice it.
    /// </summary>
    private const float SlowInterval = 0.06f;

    /// <summary>
    /// How many pictures are read from the graphics card per frame.
    /// </summary>
    private const int MaxReadsPerFrame = 12;

    /// <summary>
    /// The time in milliseconds per frame for putting finished pictures into the texture.
    /// </summary>
    private const double MaxWriteTime = 1.5;

    /// <summary>
    /// How many pictures of all skins are drawn at the same time. The game needs the other processors.
    /// </summary>
    private const int MaxThreads = 2;

    /// <summary>
    /// The pictures of all skins that are drawn next. This is also the lock for itself and <see cref="_threads"/>.
    /// </summary>
    private static readonly Queue<Action> Work = new();

    /// <summary>
    /// The same for pictures that a player shows right now. They are drawn before all others, with the same lock.
    /// </summary>
    private static readonly Queue<Action> WorkNow = new();

    /// <summary>
    /// The number of threads that draw right now.
    /// </summary>
    private static int _threads;

    /// <summary>
    /// The material that copies a texture without changing it.
    /// </summary>
    private static Material _material;

    /// <summary>
    /// The texture with the skin.
    /// </summary>
    public RenderTexture Texture { get; }

    /// <summary>
    /// The skin.
    /// </summary>
    private readonly SkinFiles _files;

    /// <summary>
    /// The pictures by where they are in the texture.
    /// </summary>
    private readonly Dictionary<string, Picture> _pictures = new();

    /// <summary>
    /// The pictures by their sprites, or null for sprites that are not in the texture.
    /// </summary>
    private readonly Dictionary<tk2dSpriteDefinition, Picture> _pictureOfSprite = new();

    /// <summary>
    /// The pictures that were not started yet, in their order.
    /// </summary>
    private readonly LinkedList<Picture> _waiting = new();

    /// <summary>
    /// The animations whose pictures were already preferred.
    /// </summary>
    private readonly HashSet<tk2dSpriteAnimationClip> _preferredClips = [];

    /// <summary>
    /// The animations that a player was already in.
    /// </summary>
    private readonly HashSet<tk2dSpriteAnimationClip> _shownClips = [];

    /// <summary>
    /// The pictures at the start of <see cref="_waiting"/> that are needed soon.
    /// </summary>
    private int _numUrgent;

    /// <summary>
    /// The time from which the next picture that is not needed soon can be started.
    /// </summary>
    private float _nextSlowTime;

    /// <summary>
    /// The pictures that are drawn, but not in the texture yet. This is also the lock for itself.
    /// </summary>
    private readonly Queue<Picture> _drawn = new();

    /// <summary>
    /// The small textures of the last frame, which are no longer needed.
    /// </summary>
    private readonly List<Texture2D> _usedTextures = [];

    /// <summary>
    /// The number of pictures that were started and are not in the texture yet.
    /// </summary>
    private int _numOpen;

    /// <summary>
    /// Whether the skin is no longer needed.
    /// </summary>
    private volatile bool _isDestroyed;

    /// <summary>
    /// Whether everything is drawn.
    /// </summary>
    public bool IsComplete => _waiting.Count == 0 && _numOpen == 0;

    /// <param name="original">The normal texture.</param>
    /// <param name="sprites">All pictures in the texture.</param>
    /// <param name="files">The skin.</param>
    public SkinDrawing(Texture original, IEnumerable<tk2dSpriteDefinition> sprites, SkinFiles files) {
        _files = files;
        Texture = new RenderTexture(original.width, original.height, 0, RenderTextureFormat.ARGB32) {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = original.filterMode
        };
        Graphics.Blit(original, Texture);

        foreach (var sprite in sprites) {
            GetPicture(sprite, true);
        }
    }

    /// <summary>
    /// Draw the pictures of the given animation before all others.
    /// </summary>
    public void Prefer(tk2dSpriteAnimationClip clip) {
        if (clip?.frames == null || !_preferredClips.Add(clip)) {
            return;
        }

        for (var i = clip.frames.Length - 1; i >= 0; i--) {
            var picture = GetPicture(GetSprite(clip.frames[i]), false);
            if (picture != null) {
                Prefer(picture);
            }
        }
    }

    /// <summary>
    /// Draw the pictures of an animation that a player is in, also before those that were already started.
    /// </summary>
    public void PreferNow(tk2dSpriteAnimationClip clip) {
        if (clip?.frames == null || !_shownClips.Add(clip)) {
            return;
        }

        for (var i = clip.frames.Length - 1; i >= 0; i--) {
            var picture = GetPicture(GetSprite(clip.frames[i]), false);
            if (picture == null || picture.State == State.Done) {
                continue;
            }

            Prefer(picture);
            lock (Work) {
                if (!picture.IsNow && picture.Draw != null) {
                    WorkNow.Enqueue(picture.Draw);
                }

                picture.IsNow = true;
            }
        }
    }

    /// <summary>
    /// Draw the pictures whose sprites have the given start of their name before all others.
    /// </summary>
    public void Prefer(string spriteName) {
        foreach (var picture in _pictures.Values.Where(picture => picture.Name.StartsWith(spriteName))) {
            Prefer(picture);
        }
    }

    private void Prefer(Picture picture) {
        if (picture.State != State.Waiting) {
            return;
        }

        _waiting.Remove(picture);
        _waiting.AddFirst(picture);
        if (!picture.IsUrgent) {
            picture.IsUrgent = true;
            _numUrgent++;
        }
    }

    /// <summary>
    /// Whether all pictures of the given animation are drawn.
    /// </summary>
    public bool IsDrawn(tk2dSpriteAnimationClip clip) => clip?.frames == null || clip.frames.All(frame =>
        GetPicture(GetSprite(frame), false) is null or { State: State.Done }
    );

    /// <summary>
    /// Continue to draw. Has to be called in each frame until everything is drawn.
    /// </summary>
    public void Update() {
        DestroyUsedTextures();

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed.TotalMilliseconds < MaxWriteTime) {
            Picture picture;
            lock (_drawn) {
                if (_drawn.Count == 0) {
                    break;
                }

                picture = _drawn.Dequeue();
            }

            Write(picture);
        }

        for (var i = 0; i < MaxReadsPerFrame && _waiting.Count > 0; i++) {
            var picture = _waiting.First.Value;
            if (_numOpen >= MaxOpen && !picture.IsNow) {
                break;
            }

            if (picture.IsUrgent) {
                _numUrgent--;
            } else if (_numOpen > 0 || Time.unscaledTime < _nextSlowTime) {
                break;
            } else {
                _nextSlowTime = Time.unscaledTime + SlowInterval;
            }

            _waiting.RemoveFirst();
            picture.State = State.Open;
            _numOpen++;
            Read(picture);
        }
    }

    /// <summary>
    /// Free the memory, also if not everything is drawn.
    /// </summary>
    public void Destroy() {
        _isDestroyed = true;
        DestroyUsedTextures();
        Object.Destroy(Texture);
    }

    /// <summary>
    /// Free the memory that is only needed while drawing. Called once everything is drawn.
    /// </summary>
    public void DestroyUsedTextures() {
        foreach (var texture in _usedTextures) {
            Object.Destroy(texture);
        }

        _usedTextures.Clear();
    }

    private static tk2dSpriteDefinition GetSprite(tk2dSpriteAnimationFrame frame) =>
        frame.spriteCollection ? frame.spriteCollection.spriteDefinitions[frame.spriteId] : null;

    /// <summary>
    /// Get the picture of a sprite.
    /// </summary>
    /// <param name="sprite">The sprite, or null.</param>
    /// <param name="isNew">Whether to add it if it does not exist. Otherwise, the sprite can be from another texture.</param>
    /// <returns>The picture, or null if there is none.</returns>
    private Picture GetPicture(tk2dSpriteDefinition sprite, bool isNew) {
        if (sprite == null) {
            return null;
        }

        if (_pictureOfSprite.TryGetValue(sprite, out var picture)) {
            return picture;
        }

        // Some sprites are copies with the same place in the texture
        var corners = GetCorners(sprite);
        if (corners != null) {
            var key = string.Join(",", corners);
            if (!_pictures.TryGetValue(key, out picture) && isNew) {
                int x = Min(0), y = Min(1);
                picture = new Picture {
                    Key = $"{key} {Texture.width}x{Texture.height}",
                    Name = sprite.name ?? "",
                    Area = new RectInt(x, y, Max(0) - x, Max(1) - y),
                    Corners = corners.Select((corner, i) => corner - (i % 2 == 0 ? x : y)).ToArray()
                };
                _pictures[key] = picture;
                _waiting.AddLast(picture);
            }
        }

        _pictureOfSprite[sprite] = picture;
        return picture;

        int Min(int i) => System.Math.Min(corners[i], System.Math.Min(corners[i + 2], corners[i + 4]));
        int Max(int i) => System.Math.Max(corners[i], System.Math.Max(corners[i + 2], corners[i + 4]));
    }

    /// <summary>
    /// Get where a sprite is in the texture, see <see cref="Design.SkinFrame"/>.
    /// </summary>
    /// <returns>The corners, or null if there is nothing to draw.</returns>
    private int[] GetCorners(tk2dSpriteDefinition sprite) {
        if (sprite.uvs is not { Length: 4 }) {
            return null;
        }

        var corners = new int[6];
        for (var i = 0; i < 3; i++) {
            corners[i * 2] = Mathf.RoundToInt(sprite.uvs[i].x * Texture.width);
            corners[i * 2 + 1] = Mathf.RoundToInt(sprite.uvs[i].y * Texture.height);
        }

        // Some pictures are empty and not really in the texture
        for (var i = 0; i < 6; i++) {
            if (corners[i] < 0 || corners[i] > (i % 2 == 0 ? Texture.width : Texture.height)) {
                return null;
            }
        }

        var isRectangle = corners[0] == corners[2] != (corners[1] == corners[3]) &&
                          corners[0] == corners[4] != (corners[1] == corners[5]);
        return isRectangle ? corners : null;
    }

    /// <summary>
    /// Get the pixels of a picture from the graphics card without waiting for it, and then draw on them.
    /// </summary>
    private void Read(Picture picture) {
        if (!SystemInfo.supportsAsyncGPUReadback) {
            ReadAtOnce(picture);
            return;
        }

        var area = picture.Area;
        AsyncGPUReadback.Request(
            Texture, 0, area.x, area.width, area.y, area.height, 0, 1, TextureFormat.RGBA32,
            request => {
                if (_isDestroyed) {
                    return;
                }

                if (request.hasError) {
                    ReadAtOnce(picture);
                    return;
                }

                picture.Pixels = request.GetData<byte>().ToArray();
                StartDrawing(picture);
            }
        );
    }

    /// <summary>
    /// The same, but wait for the graphics card.
    /// </summary>
    private void ReadAtOnce(Picture picture) {
        var area = picture.Area;
        var texture = new Texture2D(area.width, area.height, TextureFormat.RGBA32, false);
        var activeTexture = RenderTexture.active;
        RenderTexture.active = Texture;
        texture.ReadPixels(new Rect(area.x, area.y, area.width, area.height), 0, 0, false);
        RenderTexture.active = activeTexture;

        picture.Pixels = texture.GetRawTextureData();
        _usedTextures.Add(texture);
        StartDrawing(picture);
    }

    /// <summary>
    /// Draw on the pixels of a picture on another thread.
    /// </summary>
    private void StartDrawing(Picture picture) {
        lock (Work) {
            picture.Draw = () => {
                // It can be in both queues
                lock (Work) {
                    if (picture.IsTaken) {
                        return;
                    }

                    picture.IsTaken = true;
                }

                if (_isDestroyed) {
                    return;
                }

                try {
                    BuiltInSkins.Draw(picture.Name, picture.Pixels, picture.Area.width, picture.Corners, _files, picture.Key);
                } catch (Exception e) {
                    Logger.Error($"Could not draw '{picture.Name}' of a built-in skin:\n{e}");
                }

                lock (_drawn) {
                    _drawn.Enqueue(picture);
                }
            };
            (picture.IsNow ? WorkNow : Work).Enqueue(picture.Draw);

            if (_threads < MaxThreads) {
                _threads++;
                Task.Run(DoWork);
            }
        }
    }

    /// <summary>
    /// Draw pictures until there are none left.
    /// </summary>
    private static void DoWork() {
        while (true) {
            Action action;
            lock (Work) {
                if (WorkNow.Count == 0 && Work.Count == 0) {
                    _threads--;
                    return;
                }

                action = (WorkNow.Count > 0 ? WorkNow : Work).Dequeue();
            }

            action.Invoke();
        }
    }

    /// <summary>
    /// Put a finished picture into the texture.
    /// </summary>
    private void Write(Picture picture) {
        var area = picture.Area;
        var texture = new Texture2D(area.width, area.height, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.LoadRawTextureData(picture.Pixels);
        texture.Apply(false, true);

        if (!_material) {
            var shader = Shader.Find("Hidden/BlitCopy") ?? Shader.Find("Sprites/Default");
            if (!shader) {
                Logger.Warn("Can't draw built-in skins, because the shader is missing");
                _usedTextures.Add(texture);
                picture.Pixels = null;
                picture.Draw = null;
                picture.State = State.Done;
                _numOpen--;
                return;
            }

            _material = new Material(shader);
        }

        var activeTexture = RenderTexture.active;
        RenderTexture.active = Texture;
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, Texture.width, 0f, Texture.height);
        _material.mainTexture = texture;
        _material.SetPass(0);

        GL.Begin(GL.QUADS);
        AddCorner(0f, 0f);
        AddCorner(0f, 1f);
        AddCorner(1f, 1f);
        AddCorner(1f, 0f);
        GL.End();

        GL.PopMatrix();
        RenderTexture.active = activeTexture;
        _material.mainTexture = null;

        _usedTextures.Add(texture);
        picture.Pixels = null;
        picture.Draw = null;
        picture.State = State.Done;
        _numOpen--;
        return;

        void AddCorner(float x, float y) {
            GL.TexCoord(new Vector3(x, y));
            GL.Vertex3(area.x + x * area.width, area.y + y * area.height, 0f);
        }
    }

    /// <summary>
    /// How far a picture is.
    /// </summary>
    private enum State {
        Waiting,
        Open,
        Done
    }

    /// <summary>
    /// One picture in the texture.
    /// </summary>
    private class Picture {
        /// <summary>
        /// A text that only this picture has.
        /// </summary>
        public string Key { get; set; }

        /// <summary>
        /// The name of the sprite.
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// The part of the texture.
        /// </summary>
        public RectInt Area { get; set; }

        /// <summary>
        /// The corners of the sprite in that part, see <see cref="Design.SkinFrame"/>.
        /// </summary>
        public int[] Corners { get; set; }

        /// <summary>
        /// The pixels of that part while the picture is open.
        /// </summary>
        public byte[] Pixels { get; set; }

        public State State { get; set; }

        /// <summary>
        /// Whether it is needed soon.
        /// </summary>
        public bool IsUrgent { get; set; }

        /// <summary>
        /// Whether a player shows it right now. Like the next two, only used with the lock of <see cref="Work"/> when it is open.
        /// </summary>
        public bool IsNow { get; set; }

        /// <summary>
        /// Whether a thread has started to draw it.
        /// </summary>
        public bool IsTaken { get; set; }

        /// <summary>
        /// What draws it, while the picture is open.
        /// </summary>
        public Action Draw { get; set; }
    }
}
