// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Linq;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// How much of the game's own HUD can be seen. What the mod shows with it follows that.
/// </summary>
internal static class HudVisibility {
    private static PlayMakerFSM _slide;
    private static GameObject _hudCamera;
    private static SpriteRenderer[] _blankers = [];

    /// <summary>
    /// Whether the game moved its HUD away, as it does for its menus, the inventory and cutscenes.
    /// </summary>
    public static bool IsSlidOut() {
        var cameras = GameCameras.instance;
        if (!cameras || !cameras.hudCanvas) {
            return true;
        }

        if (!_slide) {
            _slide = PlayMakerFSM.FindFsmOnGameObject(cameras.hudCanvas, "Slide Out");
            if (!_slide) {
                return false;
            }
        }

        return _slide.ActiveStateName.Contains("Out");
    }

    /// <summary>
    /// How well the HUD can be seen, from 0 to 1. Besides moving it away, the game covers it with its white and black
    /// fades, such as between the boss rooms of Godhome.
    /// </summary>
    public static float GetOpacity() {
        if (IsSlidOut()) {
            return 0f;
        }

        var hudCamera = GameCameras.instance.hudCamera;
        if (hudCamera && hudCamera.gameObject != _hudCamera) {
            _hudCamera = hudCamera.gameObject;
            // Names are read once here, since reading one makes a new string
            _blankers = hudCamera.GetComponentsInChildren<SpriteRenderer>(true)
                .Where(blanker => blanker.name.Contains("Blanker")).ToArray();
        }

        var cover = 0f;
        foreach (var blanker in _blankers) {
            if (blanker && blanker.enabled && blanker.gameObject.activeInHierarchy &&
                blanker.sharedMaterial && blanker.sharedMaterial.HasProperty("_Color")) {
                cover = Mathf.Max(cover, blanker.sharedMaterial.color.a * blanker.color.a);
            }
        }

        return 1f - cover;
    }
}
