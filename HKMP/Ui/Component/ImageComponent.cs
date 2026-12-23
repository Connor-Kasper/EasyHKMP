// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Ui.Component;

/// <summary>
/// Simple component that displays an image.
/// </summary>
internal class ImageComponent : Component {
    public ImageComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        Sprite sprite
    ) : base(componentGroup, position, size) {
        var image = GameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
    }

    /// <summary>
    /// Create an area with one color, that does not block the mouse.
    /// </summary>
    public ImageComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        Color color
    ) : base(componentGroup, position, size) {
        var image = GameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
    }

    /// <summary>
    /// Change the size.
    /// </summary>
    /// <param name="size">The new size.</param>
    public void SetSize(Vector2 size) => GameObject.GetComponent<RectTransform>().sizeDelta = size;
}
