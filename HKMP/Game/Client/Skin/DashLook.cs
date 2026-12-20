// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Threading.Tasks;
using Hkmp.Game.Client.Skin.Design;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// The parts of the crystal dash of a built-in skin that are not in the texture of the knight: what grows out of the ground,
/// the small pieces, and the color in which the surroundings light up.
/// </summary>
internal class DashLook {
    /// <summary>
    /// The effects of the knight that light up the surroundings, with how bright their color is.
    /// </summary>
    private static readonly Dictionary<string, float> Glows = new() {
        ["SD Charge Glow"] = 0.42f,
        ["SD Burst Glow"] = 1f
    };

    /// <summary>
    /// The effect with the shine above the player while the dash is ready.
    /// </summary>
    private const string PulseName = "SD Pulse Pt";

    /// <summary>
    /// The start of the names of the effects with the small pieces.
    /// </summary>
    private const string PiecesName = "SD Crystal Burst";

    /// <summary>
    /// The normal colors and materials of these effects by their names.
    /// </summary>
    private static readonly Dictionary<string, Color> NormalColors = new();

    private static readonly Dictionary<string, Material> NormalMaterials = new();

    private readonly DashDesign _design;

    /// <summary>
    /// Draws the pixels of what grows and of the pieces.
    /// </summary>
    private readonly Task<(byte[] Growth, byte[] Pieces)> _task;

    private Texture2D _growthTexture, _piecesTexture;
    private Sprite[] _growth;
    private Material _piecesMaterial;

    /// <summary>
    /// Whether the pictures are drawn, so it can be used.
    /// </summary>
    public bool IsReady => _task.IsCompleted;

    /// <summary>
    /// Whether what grows should not become wider or narrower.
    /// </summary>
    public bool KeepsShape => _design.KeepsShape;

    /// <summary>
    /// Start to draw the pictures on another thread.
    /// </summary>
    public DashLook(DashDesign design) {
        _design = design;
        _task = Task.Run(() => (DashArtist.DrawGrowth(design), DashArtist.DrawPieces(design)));
    }

    /// <summary>
    /// Get the look of the dash of a player.
    /// </summary>
    /// <param name="playerObject">The object of our own player or another one.</param>
    /// <returns>The look, or null if it is the normal one.</returns>
    public static DashLook Get(GameObject playerObject) =>
        playerObject && playerObject.TryGetComponent<Holder>(out var holder) ? holder.Look : null;

    /// <summary>
    /// Set the look of the dash of a player, or null for the normal one.
    /// </summary>
    public static void Set(GameObject playerObject, DashLook look) {
        if (Get(playerObject) == look) {
            return;
        }

        var holder = playerObject.GetComponent<Holder>();
        (holder ? holder : playerObject.AddComponent<Holder>()).Look = look;

        // Other players get copies of our effects when they need them
        if (HeroController.instance && playerObject == HeroController.instance.gameObject) {
            look?.CreateTextures();
            foreach (Transform effect in playerObject.transform.Find("Effects")) {
                SetColors(effect.gameObject, effect.name, look);
            }
        }
    }

    /// <summary>
    /// Let an effect of another player, which is a copy of one of ours, look like their skin instead of like ours. Has to be
    /// called before its animation is started.
    /// </summary>
    /// <param name="effect">The effect.</param>
    /// <param name="playerObject">The object of the other player.</param>
    public static void Dress(GameObject effect, GameObject playerObject) {
        var ownLibrary = HeroController.instance.GetComponent<tk2dSpriteAnimator>().Library;
        var library = playerObject.GetComponent<tk2dSpriteAnimator>().Library;
        foreach (var animator in effect.GetComponentsInChildren<tk2dSpriteAnimator>(true)) {
            if (animator.Library == ownLibrary) {
                animator.Library = library;
            }
        }

        var look = Get(playerObject);
        look?.CreateTextures();
        SetColors(effect, effect.name.Replace("(Clone)", ""), look);
    }

    /// <summary>
    /// Set the colors of one of the effects of the dash.
    /// </summary>
    private static void SetColors(GameObject effect, string name, DashLook look) {
        if (Glows.TryGetValue(name, out var brightness)) {
            var renderer = effect.GetComponent<SpriteRenderer>();
            if (renderer) {
                renderer.color = GetColor(name, renderer.color, look, brightness);
            }
        } else if (name == PulseName) {
            var particles = effect.GetComponent<ParticleSystem>();
            if (particles) {
                var main = particles.main;
                main.startColor = GetColor(name, main.startColor.color, look, 1f);
            }
        } else if (name.StartsWith(PiecesName)) {
            var renderer = effect.GetComponent<ParticleSystemRenderer>();
            if (!renderer) {
                return;
            }

            // The first one is always that of our own player before anything was changed
            if (!NormalMaterials.TryGetValue(name, out var material) || !material) {
                material = renderer.sharedMaterial;
                NormalMaterials[name] = material;
            }

            renderer.sharedMaterial = look == null ? material : look.GetPiecesMaterial(material);
        }
    }

    private static Color GetColor(string name, Color current, DashLook look, float brightness) {
        if (!NormalColors.TryGetValue(name, out var normal)) {
            normal = current;
            NormalColors[name] = normal;
        }

        if (look == null) {
            return normal;
        }

        var glow = look._design.Glow;
        return new Color(
            glow.Red / 255f * brightness, glow.Green / 255f * brightness, glow.Blue / 255f * brightness, normal.a
        );
    }

    private Material GetPiecesMaterial(Material normal) {
        if (!_piecesTexture) {
            return normal;
        }

        if (!_piecesMaterial) {
            _piecesMaterial = new Material(normal) { mainTexture = _piecesTexture };
        }

        return _piecesMaterial;
    }

    /// <summary>
    /// Get a picture of what grows.
    /// </summary>
    /// <param name="frame">The number of the picture in the animations of the crystals of the game.</param>
    /// <returns>The picture, or null if there is none.</returns>
    public Sprite GetGrowth(int frame) {
        CreateTextures();
        return _growth != null && frame >= 0 && frame < _growth.Length ? _growth[frame] : null;
    }

    private void CreateTextures() {
        if (_growthTexture || !_task.IsCompleted) {
            return;
        }

        if (_task.IsFaulted) {
            if (_growth == null) {
                Logger.Error($"Could not draw the crystal dash of a built-in skin:\n{_task.Exception}");
                _growth = [];
            }

            return;
        }

        const int width = DashArtist.GrowthWidth, height = DashArtist.GrowthHeight;
        _growthTexture = Create(_task.Result.Growth, width * DashArtist.GrowthFrames, height);
        _piecesTexture = Create(_task.Result.Pieces, DashArtist.PieceSize, DashArtist.PieceSize * DashArtist.PieceFrames);
        _growth = new Sprite[DashArtist.GrowthFrames];
        for (var i = 0; i < _growth.Length; i++) {
            _growth[i] = Sprite.Create(
                _growthTexture, new Rect(i * width, 0, width, height), new Vector2(0.5f, DashArtist.GrowthGround / (float) height),
                DashArtist.GrowthScale, 0, SpriteMeshType.FullRect
            );
        }

        return;

        static Texture2D Create(byte[] pixels, int width, int height) {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }

    /// <summary>
    /// Free the memory.
    /// </summary>
    public void Destroy() {
        foreach (var sprite in _growth ?? []) {
            Object.Destroy(sprite);
        }

        Object.Destroy(_growthTexture);
        Object.Destroy(_piecesTexture);
        Object.Destroy(_piecesMaterial);
    }

    /// <summary>
    /// Remembers the look on the object of a player.
    /// </summary>
    private class Holder : MonoBehaviour {
        public DashLook Look { get; set; }
    }
}
