// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Game.Client.Skin;
using Hkmp.Ui.Resources;
using InControl;
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// The look of the <see cref="SkinPicker"/>: a wheel of skins with the slots for presets and an option below it.
/// </summary>
internal class SkinPickerView : Component.Component {
    /// <summary>
    /// The number of skins on each side of the one in the middle.
    /// </summary>
    public const int SideCount = 3;

    private const float Width = 1200f;
    private const float Height = 690f;
    private const float CenterX = Width / 2f;

    /// <summary>
    /// The height at which the knights stand, and the height of the one in the middle.
    /// </summary>
    private const float KnightBottom = 322f;
    private const float KnightHeight = 250f;

    private const float SlotWidth = (Width - 2f * PanelStyle.Padding - (SkinPicker.PresetCount - 1) * PanelStyle.Spacing) /
                                    SkinPicker.PresetCount;
    private const float SlotHeight = 62f;
    private const float SlotBottom = 130f;
    private const float OptionBottom = 76f;
    private const float HintCenter = 38f;
    private const float KeySize = 38f;

    private static readonly Color BoxColor = new(1f, 1f, 1f, 0.07f);
    private static readonly Color SelectedBoxColor = new(1f, 1f, 1f, 0.22f);
    private static readonly Color SilhouetteColor = new(0.35f, 0.35f, 0.4f, 0.6f);

    /// <summary>
    /// The images of the skins from the left to the right, which move with the wheel.
    /// </summary>
    private readonly RawImage[] _knights = new RawImage[2 * SideCount + 1];

    private readonly Image _wheelBox;
    private readonly Text _header;
    private readonly Text _name;
    private readonly Text _details;

    private readonly Image[] _slotBoxes = new Image[SkinPicker.PresetCount];
    private readonly Text[] _slotNames = new Text[SkinPicker.PresetCount];

    private readonly Image _optionBox;
    private readonly Text _option;
    private readonly Text _message;

    private readonly Hint[] _hints = new Hint[5];

    public SkinPickerView(ComponentGroup group) : base(group, new Vector2(960f, 560f), new Vector2(Width, Height)) {
        var background = GameObject.AddComponent<Image>();
        background.color = new Color(0f, 0f, 0f, 0.82f);
        background.raycastTarget = false;

        const float innerWidth = Width - 2f * PanelStyle.Padding;

        _header = AddText(GameObject, new Rect(PanelStyle.Padding, Height - 62f, innerWidth, 42f), UiManager.HeaderFontSize);
        _header.font = UiFonts.MenuFont;
        AddLine(Height - PanelStyle.HeaderHeight);

        _wheelBox = AddGraphic<Image>(
            GameObject, new Rect(CenterX - 115f, KnightBottom - 12f, 230f, KnightHeight + 24f)
        );

        for (var i = 0; i < _knights.Length; i++) {
            _knights[i] = AddGraphic<RawImage>(GameObject, new Rect(0f, KnightBottom, 0f, 0f));
            _knights[i].rectTransform.pivot = new Vector2(0.5f, 0f);
        }

        _name = AddText(GameObject, new Rect(CenterX - 400f, 262f, 800f, 44f), 34);
        _details = AddText(GameObject, new Rect(CenterX - 400f, 234f, 800f, 28f), 21);
        _details.color = PanelStyle.ExplanationColor;

        AddLine(224f);

        var caption = AddText(
            GameObject, new Rect(PanelStyle.Padding, SlotBottom + SlotHeight - 2f, innerWidth, 28f), 20
        );
        caption.text = "Skin presets";
        caption.color = PanelStyle.ExplanationColor;
        caption.alignment = TextAnchor.MiddleLeft;

        for (var i = 0; i < _slotBoxes.Length; i++) {
            var box = new Rect(
                PanelStyle.Padding + i * (SlotWidth + PanelStyle.Spacing), SlotBottom, SlotWidth, SlotHeight
            );
            _slotBoxes[i] = AddGraphic<Image>(GameObject, box);

            var number = AddText(GameObject, new Rect(box.x + 10f, box.y, 22f, SlotHeight), 22);
            number.text = (i + 1).ToString();
            number.color = PanelStyle.ExplanationColor;

            _slotNames[i] = AddText(GameObject, new Rect(box.x + 40f, box.y, SlotWidth - 50f, SlotHeight), 23);
            _slotNames[i].alignment = TextAnchor.MiddleLeft;
        }

        _optionBox = AddGraphic<Image>(GameObject, new Rect(PanelStyle.Padding, OptionBottom, SlotWidth, 44f));
        _option = AddText(GameObject, new Rect(PanelStyle.Padding + 10f, OptionBottom, SlotWidth - 20f, 44f), 22);
        _option.alignment = TextAnchor.MiddleLeft;

        _message = AddText(
            GameObject,
            new Rect(PanelStyle.Padding + SlotWidth + 20f, OptionBottom, innerWidth - SlotWidth - 20f, 44f),
            21
        );
        _message.alignment = TextAnchor.MiddleLeft;

        for (var i = 0; i < _hints.Length; i++) {
            _hints[i] = new Hint(GameObject);
        }

        SetActive(false);
    }

    /// <summary>
    /// Add something to show as a child of an object. The positions are counted from the bottom left.
    /// </summary>
    public static T AddGraphic<T>(GameObject parent, Rect rect) where T : Graphic {
        var child = new GameObject(typeof(T).Name);
        var transform = child.AddComponent<RectTransform>();
        transform.SetParent(parent.transform, false);
        transform.anchorMin = transform.anchorMax = transform.pivot = Vector2.zero;
        transform.anchoredPosition = rect.position;
        transform.sizeDelta = rect.size;

        var graphic = child.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    /// <summary>
    /// Add a text that gets smaller if it does not fit.
    /// </summary>
    public static Text AddText(GameObject parent, Rect rect, int fontSize) {
        var text = AddGraphic<Text>(parent, rect);
        text.font = UiFonts.UIFontRegular;
        text.fontSize = fontSize;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 12;
        text.resizeTextMaxSize = fontSize;
        // The names of folders can contain anything
        text.supportRichText = false;
        return text;
    }

    private void AddLine(float bottom) => AddGraphic<Image>(
        GameObject, new Rect(PanelStyle.Padding, bottom, Width - 2f * PanelStyle.Padding, 2f)
    ).color = PanelStyle.LineColor;

    /// <summary>
    /// Show a name with the font of the menus, unless that does not have its letters.
    /// </summary>
    private static void SetName(Text text, string name) {
        text.font = UiFonts.MenuFont != null && name.All(letter => letter == ' ' || UiFonts.MenuFont.HasCharacter(letter))
            ? UiFonts.MenuFont
            : UiFonts.UIFontRegular;
        text.text = name.Length > 60 ? name.Substring(0, 59) + "…" : name;
    }

    /// <summary>
    /// Show one skin of the wheel.
    /// </summary>
    /// <param name="index">The index of the image, where <see cref="SideCount"/> is the one in the middle.</param>
    /// <param name="sheet">The frames of the preview, or null to show nothing.</param>
    /// <param name="frame">The part of the preview to show.</param>
    /// <param name="aspectRatio">The width as part of the height.</param>
    /// <param name="isSilhouette">Whether the preview is only a placeholder.</param>
    /// <param name="offset">The distance from the middle of the wheel, counted in skins.</param>
    /// <param name="opacity">How visible the skin is.</param>
    public void SetKnight(
        int index, Texture sheet, Rect frame, float aspectRatio, bool isSilhouette, float offset, float opacity
    ) {
        var knight = _knights[index];
        knight.enabled = sheet && opacity > 0f;
        if (!knight.enabled) {
            return;
        }

        var distance = Mathf.Abs(offset);
        var scale = distance < 1f ? Mathf.Lerp(1f, 0.6f, distance) : 0.6f * Mathf.Pow(0.75f, distance - 1f);
        var x = distance < 1f ? distance * 220f : 220f + (distance - 1f) * 145f;

        knight.texture = sheet;
        knight.uvRect = frame;
        knight.rectTransform.sizeDelta = new Vector2(KnightHeight * aspectRatio, KnightHeight) * scale;
        knight.rectTransform.anchoredPosition = new Vector2(CenterX + Mathf.Sign(offset) * x, KnightBottom);

        var color = isSilhouette ? SilhouetteColor : Color.white;
        color.a *= opacity * Mathf.Lerp(1f, 0.35f, distance / SideCount);
        knight.color = color;
    }

    /// <summary>
    /// Show for whom a skin is chosen.
    /// </summary>
    /// <param name="playerTwo">The name of player 2 at this computer, or null if it is for the player.</param>
    public void SetPlayer(string playerTwo) =>
        _header.text = playerTwo == null ? "Choose Your Skin" : $"Choose the Skin of {playerTwo}";

    /// <summary>
    /// Show the text about the skin in the middle.
    /// </summary>
    public void SetSkin(string name, string details) {
        SetName(_name, name);
        _details.text = details;
    }

    /// <summary>
    /// Show what is in the slot for a preset.
    /// </summary>
    /// <param name="index">The index of the slot.</param>
    /// <param name="name">The name of the skin, or null if the slot is empty.</param>
    /// <param name="isMissing">Whether the skin was deleted.</param>
    public void SetPreset(int index, string name, bool isMissing) {
        var text = _slotNames[index];
        if (name == null || isMissing) {
            text.font = UiFonts.UIFontRegular;
            text.text = name == null ? "Empty" : $"Deleted: {(name.Length > 40 ? name.Substring(0, 39) + "…" : name)}";
        } else {
            SetName(text, name);
        }

        text.color = isMissing ? PanelStyle.NegativeColor : name == null ? PanelStyle.ExplanationColor : Color.white;
    }

    /// <summary>
    /// Show the option for opening the picker.
    /// </summary>
    public void SetOption(bool isOn) => _option.text = $"Open when I join:  {(isOn ? "On" : "Off")}";

    /// <summary>
    /// Show a message, or nothing if it is null.
    /// </summary>
    public void SetMessage(string message, bool isProblem) {
        _message.text = message ?? "";
        _message.color = isProblem ? PanelStyle.NegativeColor : PanelStyle.PositiveColor;
    }

    /// <summary>
    /// Show where the player is.
    /// </summary>
    public void SetFocus(SkinPicker.Row row, int slot) {
        _wheelBox.color = row == SkinPicker.Row.Wheel ? BoxColor : Color.clear;
        _optionBox.color = row == SkinPicker.Row.Option ? SelectedBoxColor : BoxColor;

        for (var i = 0; i < _slotBoxes.Length; i++) {
            _slotBoxes[i].color = row == SkinPicker.Row.Presets && i == slot ? SelectedBoxColor : BoxColor;
        }
    }

    /// <summary>
    /// Show what the buttons do, next to each other in the middle of the bottom.
    /// </summary>
    public void SetHints(IReadOnlyList<(PlayerAction[] Actions, string Text)> hints, bool isController) {
        const float spacing = 36f;

        for (var i = 0; i < _hints.Length; i++) {
            if (i < hints.Count) {
                _hints[i].Set(hints[i].Actions, hints[i].Text, isController);
            } else {
                _hints[i].Hide();
            }
        }

        var x = CenterX - (_hints.Take(hints.Count).Sum(hint => hint.Width) + spacing * (hints.Count - 1)) / 2f;
        foreach (var hint in _hints.Take(hints.Count)) {
            hint.SetPosition(x);
            x += hint.Width + spacing;
        }
    }

    /// <summary>
    /// Get what is at a position of the mouse.
    /// </summary>
    /// <param name="position">The position on the screen.</param>
    /// <param name="index">The index of the preset or of the button hint, or how many skins to go to the right.</param>
    /// <returns>The kind of the element, or null if there is nothing to click.</returns>
    public Element? GetElement(Vector2 position, out int index) {
        for (index = 0; index < _slotBoxes.Length; index++) {
            if (Contains(_slotBoxes[index])) {
                return Element.Preset;
            }
        }

        for (index = 0; index < _hints.Length; index++) {
            if (_hints[index].Contains(position)) {
                return Element.Hint;
            }
        }

        index = 0;
        if (Contains(_optionBox)) {
            return Element.Option;
        }

        // Those near the middle are in front of the others
        foreach (var offset in Enumerable.Range(-SideCount, _knights.Length).OrderBy(Mathf.Abs)) {
            var knight = _knights[offset + SideCount];
            if (knight.enabled && Contains(knight)) {
                index = offset;
                return Element.Skin;
            }
        }

        return null;

        bool Contains(Graphic graphic) =>
            RectTransformUtility.RectangleContainsScreenPoint(graphic.rectTransform, position);
    }

    /// <summary>
    /// Something that can be clicked.
    /// </summary>
    public enum Element {
        Skin,
        Preset,
        Option,
        Hint
    }

    /// <summary>
    /// The pictures of buttons and what they do.
    /// </summary>
    private class Hint {
        private const int MaxKeys = 2;

        private readonly RectTransform _transform;
        private readonly Image[] _keys = new Image[MaxKeys];
        private readonly Text[] _keyTexts = new Text[MaxKeys];
        private readonly Text _text;

        /// <summary>
        /// The width of the whole hint.
        /// </summary>
        public float Width { get; private set; }

        public Hint(GameObject parent) {
            var gameObject = new GameObject("Hint");
            _transform = gameObject.AddComponent<RectTransform>();
            _transform.SetParent(parent.transform, false);
            _transform.anchorMin = _transform.anchorMax = Vector2.zero;
            _transform.pivot = new Vector2(0f, 0.5f);

            for (var i = 0; i < MaxKeys; i++) {
                _keys[i] = AddGraphic<Image>(gameObject, new Rect(0f, 0f, KeySize, KeySize));
                _keys[i].preserveAspect = true;

                _keyTexts[i] = AddText(_keys[i].gameObject, new Rect(0f, 0f, KeySize, KeySize), 19);
                _keyTexts[i].resizeTextMinSize = 8;
            }

            _text = AddText(gameObject, new Rect(0f, 0f, 300f, KeySize), 22);
            _text.alignment = TextAnchor.MiddleLeft;
        }

        public void Set(PlayerAction[] actions, string text, bool isController) {
            const float keySpacing = 4f;

            _transform.gameObject.SetActive(true);

            var skins = UIManager.instance.uiButtonSkins;
            var x = 0f;
            for (var i = 0; i < MaxKeys; i++) {
                _keys[i].gameObject.SetActive(i < actions.Length);
                if (i >= actions.Length) {
                    continue;
                }

                var skin = isController
                    ? skins.GetControllerButtonSkinFor(actions[i])
                    : skins.GetKeyboardSkinFor(actions[i]);
                var width = skin.skinType == ButtonSkinType.WIDE ? KeySize * 1.9f : KeySize;

                _keys[i].sprite = skin.sprite;
                _keys[i].enabled = skin.sprite;
                _keys[i].rectTransform.anchoredPosition = new Vector2(x, 0f);
                _keys[i].rectTransform.sizeDelta = new Vector2(width, KeySize);
                _keyTexts[i].text = skin.symbol ?? "";
                _keyTexts[i].rectTransform.sizeDelta = new Vector2(width, KeySize);
                x += width + keySpacing;
            }

            _text.text = text;
            _text.rectTransform.anchoredPosition = new Vector2(x + 6f, 0f);
            Width = x + 6f + _text.preferredWidth + 2f;
            _text.rectTransform.sizeDelta = new Vector2(_text.preferredWidth + 2f, KeySize);
            _transform.sizeDelta = new Vector2(Width, KeySize);
        }

        public void SetPosition(float x) => _transform.anchoredPosition = new Vector2(x, HintCenter);

        public void Hide() => _transform.gameObject.SetActive(false);

        public bool Contains(Vector2 position) => _transform.gameObject.activeSelf &&
                                                  RectTransformUtility.RectangleContainsScreenPoint(_transform, position);
    }
}
