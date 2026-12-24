// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// The look that the multiplayer menu and the panel for the host have in common.
/// </summary>
internal static class PanelStyle {
    /// <summary>
    /// The space between the sides of a panel and what is on it.
    /// </summary>
    public const float Padding = 24f;

    /// <summary>
    /// The space between buttons.
    /// </summary>
    public const float Spacing = 10f;

    /// <summary>
    /// The distance from the top of a panel to the line below its heading.
    /// </summary>
    public const float HeaderHeight = 78f;

    public static readonly Color BackgroundColor = new(0f, 0f, 0f, 0.7f);
    public static readonly Color LineColor = new(1f, 1f, 1f, 0.25f);
    public static readonly Color ExplanationColor = new(0.75f, 0.75f, 0.75f);
    public static readonly Color PositiveColor = new(0.55f, 0.9f, 0.55f);
    public static readonly Color NegativeColor = new(1f, 0.55f, 0.5f);

    /// <summary>
    /// Create the heading of a panel, with the line below it.
    /// </summary>
    /// <param name="group">The group of the components.</param>
    /// <param name="topCenter">The position of the middle of the top of the panel.</param>
    /// <param name="width">The width between the paddings.</param>
    /// <param name="text">The text.</param>
    public static void CreateHeader(ComponentGroup group, Vector2 topCenter, float width, string text) {
        new TextComponent(
            group, new Vector2(topCenter.x, topCenter.y - 42f), new Vector2(width, 36f), text, UiManager.HeaderFontSize
        ).SetFont(UiFonts.MenuFont);

        CreateLine(group, new Vector2(topCenter.x, topCenter.y - HeaderHeight), width);
    }

    /// <summary>
    /// Put the dark area behind a panel.
    /// </summary>
    /// <param name="background">The dark area.</param>
    /// <param name="topCenter">The position of the middle of the top of the panel.</param>
    /// <param name="width">The width of the panel.</param>
    /// <param name="height">The height of the panel.</param>
    public static void SetBackground(ImageComponent background, Vector2 topCenter, float width, float height) {
        // Positions are a part of the screen, but sizes are not. On a screen that is higher than 16:9, like that of the Steam
        // Deck, everything is further apart
        var screenHeight = ((RectTransform) UiManager.UiGameObject.transform).rect.height;

        background.SetSize(new Vector2(width, height * Mathf.Max(1f, screenHeight / 1080f)));
        background.SetPosition(new Vector2(topCenter.x, topCenter.y - height / 2f));
    }

    /// <summary>
    /// Create a thin horizontal line.
    /// </summary>
    public static ImageComponent CreateLine(ComponentGroup group, Vector2 position, float width) => new(
        group, position, new Vector2(width, 2f), LineColor
    );
}
