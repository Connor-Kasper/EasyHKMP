// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.LocalCoop;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// Shows what the local player got from other players, with a picture, at the right side of the screen. In split screen, both
/// players get the same items, so each popup is only in the half of the one who found it.
/// </summary>
internal class ItemPopups {
    /// <summary>
    /// How many popups fit on the screen. Others wait until there is room.
    /// </summary>
    public const int MaxRows = 5;

    private const float StayTime = 5f;
    private const float FadeInTime = 0.25f;
    private const float FadeOutTime = 0.6f;

    /// <summary>
    /// The time in seconds between two popups, so they come one after the other.
    /// </summary>
    private const float Interval = 0.2f;

    /// <summary>
    /// How fast popups move up for a new one, as the part of the distance per second.
    /// </summary>
    private const float MoveSpeed = 12f;

    private const float Width = 430f;
    private const float Height = 88f;
    private const float Spacing = 8f;
    private const float MarginRight = 30f;
    private const float MarginBottom = 60f;

    private readonly ComponentGroup _group;
    private readonly List<Row> _freeRows = [];

    /// <summary>
    /// The popups on the screen, the newest first.
    /// </summary>
    private readonly List<Row> _rows = [];
    private readonly Queue<(Sprite Icon, string Title, string Text, bool IsLeft)> _waiting = new();
    private float _sinceLast;

    public ItemPopups(ComponentGroup group) {
        _group = group;

        for (var i = 0; i < MaxRows; i++) {
            _freeRows.Add(new Row(group));
        }

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Show a popup as soon as there is room.
    /// </summary>
    /// <param name="icon">The picture, or null to show none.</param>
    /// <param name="title">The name of the item.</param>
    /// <param name="text">The smaller text below it.</param>
    /// <param name="finder">The name of the player who found it, or null if that is the local player.</param>
    public void Add(Sprite icon, string title, string text, string finder = null) {
        var isLeft = CoopHost.Current is { IsSplit: true } && finder != SecondCopy.Username;
        _waiting.Enqueue((icon, title, text, isLeft));
    }

    /// <summary>
    /// Remove all popups.
    /// </summary>
    public void Clear() {
        _waiting.Clear();
        foreach (var row in _rows) {
            row.SetActive(false);
            _freeRows.Add(row);
        }

        _rows.Clear();
    }

    private void OnUpdate() {
        // While the game is paused, the player does not see them, so they should not go away either
        if (_rows.Count == 0 && _waiting.Count == 0 || !_group.IsActive()) {
            return;
        }

        var deltaTime = Time.unscaledDeltaTime;

        _sinceLast += deltaTime;
        if (_waiting.Count > 0 && _freeRows.Count > 0 && _sinceLast >= Interval) {
            _sinceLast = 0f;

            var (icon, title, text, isLeft) = _waiting.Dequeue();
            var row = _freeRows[0];
            _freeRows.RemoveAt(0);
            _rows.Insert(0, row);
            row.Show(icon, title, text, isLeft);
        }

        for (var i = _rows.Count - 1; i >= 0; i--) {
            var row = _rows[i];
            if (!row.Update(_rows.Take(i).Count(other => other.IsLeft == row.IsLeft), deltaTime)) {
                _freeRows.Add(row);
                _rows.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// One popup. It is used again for later items.
    /// </summary>
    private class Row : Component.Component {
        private const float IconSize = 66f;
        private const float GlowSize = 88f;
        private const float Margin = 14f;

        private static readonly Vector2 IconCenter = new(Margin + IconSize / 2f, Height / 2f);

        private readonly CanvasGroup _canvasGroup;
        private readonly Image _glow;
        private readonly Image _icon;
        private readonly Text _title;
        private readonly Text _text;

        private float _time;
        private float _place;

        /// <summary>
        /// Whether it is in the left half of a split screen.
        /// </summary>
        public bool IsLeft { get; private set; }

        public Row(ComponentGroup group) : base(group, GetPosition(0f, 0f, false), new Vector2(Width, Height)) {
            _canvasGroup = GameObject.AddComponent<CanvasGroup>();
            _canvasGroup.blocksRaycasts = false;
            _canvasGroup.interactable = false;

            var background = GameObject.AddComponent<Image>();
            background.color = PanelStyle.BackgroundColor;
            background.raycastTarget = false;

            var line = AddChild<Image>(new Vector2(0f, 0f), new Vector2(3f, Height));
            line.color = PanelStyle.LineColor;

            // Some items are nearly as dark as the background
            _glow = AddChild<Image>(IconCenter - new Vector2(GlowSize, GlowSize) / 2f, new Vector2(GlowSize, GlowSize));
            _glow.color = new Color(0.6f, 0.75f, 1f, 0.4f);

            _icon = AddChild<Image>(Vector2.zero, Vector2.zero);
            // Other pictures can be in the same area of the texture
            _icon.useSpriteMesh = true;

            const float textLeft = Margin + IconSize + Margin;
            _title = AddText(new Vector2(textLeft, 41f), new Vector2(Width - textLeft - Margin, 36f), 25);
            _text = AddText(new Vector2(textLeft, 11f), new Vector2(Width - textLeft - Margin, 30f), 21);
            _text.color = PanelStyle.ExplanationColor;

            SetActive(false);
        }

        private static Vector2 GetPosition(float place, float offset, bool isLeft) => new(
            (isLeft ? 960f : 1920f) - MarginRight - Width / 2f + offset,
            MarginBottom + Height / 2f + place * (Height + Spacing)
        );

        private T AddChild<T>(Vector2 position, Vector2 size) where T : Graphic {
            var child = new GameObject(typeof(T).Name);
            var transform = child.AddComponent<RectTransform>();
            transform.SetParent(GameObject.transform, false);
            transform.anchorMin = transform.anchorMax = transform.pivot = Vector2.zero;
            transform.anchoredPosition = position;
            transform.sizeDelta = size;

            var graphic = child.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private Text AddText(Vector2 position, Vector2 size, int fontSize) {
            var text = AddChild<Text>(position, size);
            text.font = UiFonts.UIFontRegular;
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleLeft;
            // Long names get smaller instead of going out of the popup, which only works with text that wraps and is cut off
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 13;
            text.resizeTextMaxSize = fontSize;
            return text;
        }

        public void Show(Sprite icon, string title, string text, bool isLeft) {
            IsLeft = isLeft;
            _time = 0f;
            _place = 0f;

            _icon.enabled = icon;
            _icon.sprite = icon;
            if (icon) {
                FitIcon(icon);
            }

            _glow.sprite = ItemIcons.Glow;
            _glow.enabled = icon && _glow.sprite;

            // The font of the menus does not have the letters of all languages
            var isInMenuFont = UiFonts.MenuFont != null &&
                               title.All(letter => letter == ' ' || UiFonts.MenuFont.HasCharacter(letter));
            _title.font = isInMenuFont ? UiFonts.MenuFont : UiFonts.UIFontRegular;
            _title.text = title;
            _text.text = text;

            Update(0, 0f);
            SetActive(true);
        }

        /// <summary>
        /// Give the visible part of a picture always the same size, because many have a lot of space around them.
        /// </summary>
        private void FitIcon(Sprite icon) {
            var points = icon.vertices;
            var min = points.Aggregate(Vector2.Min) * icon.pixelsPerUnit + icon.pivot;
            var max = points.Aggregate(Vector2.Max) * icon.pixelsPerUnit + icon.pivot;
            var scale = IconSize / Mathf.Max(1f, max.x - min.x, max.y - min.y);

            _icon.rectTransform.sizeDelta = icon.rect.size * scale;
            _icon.rectTransform.anchoredPosition = IconCenter - (min + max) / 2f * scale;
        }

        /// <summary>
        /// Move and fade the popup.
        /// </summary>
        /// <param name="index">Its place, counted from the bottom.</param>
        /// <param name="deltaTime">The time since the last call in seconds.</param>
        /// <returns>Whether it is still shown.</returns>
        public bool Update(int index, float deltaTime) {
            _time += deltaTime;
            if (_time > FadeInTime + StayTime + FadeOutTime) {
                SetActive(false);
                return false;
            }

            _place = Mathf.Lerp(_place, index, 1f - Mathf.Exp(-MoveSpeed * deltaTime));

            var shown = Mathf.SmoothStep(0f, 1f, _time / FadeInTime);
            _canvasGroup.alpha = Mathf.Min(shown, (FadeInTime + StayTime + FadeOutTime - _time) / FadeOutTime);
            SetPosition(GetPosition(_place, (1f - shown) * 40f, IsLeft));

            return true;
        }
    }
}
