// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Ui.Component;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// The button at the top left of the pause menu that shows the skin of the player.
/// </summary>
internal class SkinButton : Component.Component {
    private const float Width = 136f;

    private const float Height = 172f;
    private const float KnightBottom = 46f;
    private const float KnightHeight = 112f;

    /// <summary>
    /// The distance to the left of the screen and to its top, where the health and Geo of the player are.
    /// </summary>
    private const float Left = 30f;
    private const float Top = 230f;

    private const float ProblemHeight = 92f;

    private static readonly Color NeutralColor = new(0.12f, 0.12f, 0.12f, 0.9f);
    private static readonly Color HoverColor = new(0.27f, 0.27f, 0.27f, 0.9f);

    private readonly Image _background;
    private readonly RawImage _knight;

    /// <summary>
    /// The text below the button about why the skin can't be changed, with the area behind it.
    /// </summary>
    private readonly Image _problemBox;
    private readonly Text _problem;

    public SkinButton(ComponentGroup group, Action onPress) : base(
        group,
        new Vector2(Left + Width / 2f, 1080f - Top - Height / 2f),
        new Vector2(Width, Height)
    ) {
        _background = GameObject.AddComponent<Image>();

        _knight = SkinPickerView.AddGraphic<RawImage>(GameObject, new Rect(Width / 2f, KnightBottom, 0f, 0f));
        _knight.rectTransform.pivot = new Vector2(0.5f, 0f);

        SkinPickerView.AddText(GameObject, new Rect(6f, 8f, Width - 12f, 30f), 22).text = "Change skin";

        _problemBox = SkinPickerView.AddGraphic<Image>(
            GameObject, new Rect(0f, -PanelStyle.Spacing - ProblemHeight, Width, ProblemHeight)
        );
        _problemBox.color = PanelStyle.BackgroundColor;
        _problem = SkinPickerView.AddText(
            _problemBox.gameObject, new Rect(8f, 6f, Width - 16f, ProblemHeight - 12f), 21
        );
        _problem.color = PanelStyle.NegativeColor;

        SetHover(false);
        SetProblem(null);

        var eventTrigger = GameObject.AddComponent<EventTrigger>();
        AddEventTrigger(eventTrigger, EventTriggerType.PointerEnter, _ => SetHover(true));
        AddEventTrigger(eventTrigger, EventTriggerType.PointerExit, _ => SetHover(false));
        AddEventTrigger(eventTrigger, EventTriggerType.PointerClick, _ => onPress.Invoke());
    }

    /// <summary>
    /// Show a skin.
    /// </summary>
    /// <param name="sheet">The frames of the preview, or null to show nothing.</param>
    /// <param name="frame">The part of the preview to show.</param>
    /// <param name="aspectRatio">The width as part of the height.</param>
    public void SetKnight(Texture sheet, Rect frame, float aspectRatio) {
        _knight.enabled = sheet;
        _knight.texture = sheet;
        _knight.uvRect = frame;
        _knight.rectTransform.sizeDelta = new Vector2(KnightHeight * aspectRatio, KnightHeight);
    }

    /// <summary>
    /// Show why the skin can't be changed, or nothing if it is null.
    /// </summary>
    public void SetProblem(string problem) {
        _problemBox.gameObject.SetActive(problem != null);
        _problem.text = problem ?? "";
    }

    private void SetHover(bool isHover) {
        _background.color = isHover ? HoverColor : NeutralColor;
    }

    /// <inheritdoc />
    public override void SetActive(bool active) {
        base.SetActive(active);
        SetHover(false);
        SetProblem(null);
    }
}
