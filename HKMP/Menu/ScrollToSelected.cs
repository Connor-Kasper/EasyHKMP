using UnityEngine;
using UnityEngine.EventSystems;

namespace Hkmp.Menu;

/// <summary>
/// Scrolls a menu so that this entry is visible when it is selected with the keyboard or a controller.
/// The component of the Modding API for this scrolls to wrong positions near the top of a menu.
/// </summary>
internal class ScrollToSelected : MonoBehaviour, ISelectHandler {
    /// <summary>
    /// The part of the menu that scrolls.
    /// </summary>
    public RectTransform Content { get; set; }

    /// <summary>
    /// The space to keep visible above and below the entry.
    /// </summary>
    public float Margin { get; set; }

    /// <inheritdoc />
    public void OnSelect(BaseEventData eventData) {
        // With the mouse, the entry is already visible
        if (eventData is PointerEventData) {
            return;
        }

        var viewHeight = ((RectTransform) Content.parent).rect.height;
        var hiddenHeight = Content.rect.height - viewHeight;
        if (hiddenHeight <= 0f) {
            return;
        }

        var entry = (RectTransform) transform;
        var contentTop = Content.rect.yMax;
        var top = contentTop - entry.localPosition.y - entry.rect.yMax - Margin;
        var bottom = contentTop - entry.localPosition.y - entry.rect.yMin + Margin;

        var position = Content.anchoredPosition.y;
        position = Mathf.Max(position, bottom - viewHeight);
        position = Mathf.Min(position, top);

        Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, Mathf.Clamp(position, 0f, hiddenHeight));
    }
}
