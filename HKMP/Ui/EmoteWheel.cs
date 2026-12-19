// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using InControl;
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// A wheel with the emotes in the middle of the screen. The mouse, a stick of the controller or a number chooses one.
/// The game goes on in the meantime.
/// </summary>
internal class EmoteWheel {
    private const float Size = 560f;
    private const float Radius = 205f;
    private const float IconSize = 92f;

    /// <summary>
    /// How far the mouse has to move before something is chosen, and the furthest that counts.
    /// </summary>
    private const float MinPointer = 45f;
    private const float MaxPointer = 110f;

    private static readonly Emote[] Emotes = (Emote[]) Enum.GetValues(typeof(Emote));

    private readonly Wheel _wheel;
    private Vector2 _pointer;
    private Vector2 _lastMouse;
    private int _selected = -1;

    public EmoteWheel(ComponentGroup group) {
        _wheel = new Wheel(group);
    }

    /// <summary>
    /// Whether the wheel is on the screen.
    /// </summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// Get the picture of an emote, or null if there is none.
    /// </summary>
    public static Sprite GetPicture(Emote emote) =>
        TextureManager.GetPicture("emote_" + emote.ToString().ToLowerInvariant());

    public void Open() {
        IsOpen = true;
        _selected = -1;
        _pointer = Vector2.zero;
        _lastMouse = Input.mousePosition;
        _wheel.Select(-1);
        _wheel.SetActive(true);
    }

    public void Close() {
        if (IsOpen) {
            IsOpen = false;
            _wheel.SetActive(false);
        }
    }

    /// <summary>
    /// Choose an emote with what the player does.
    /// </summary>
    /// <param name="isFinal">Whether the emote should be shown without releasing the key.</param>
    /// <returns>The chosen emote, or null if there is none.</returns>
    public Emote? Update(out bool isFinal) {
        isFinal = false;

        for (var i = 0; i < Emotes.Length; i++) {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) {
                isFinal = true;
                return Emotes[i];
            }
        }

        Vector2 mouse = Input.mousePosition;
        // In the units of the user interface, so that it is the same for all screens
        var moved = (mouse - _lastMouse) * 1080f / Screen.height;
        _lastMouse = mouse;
        if (moved == Vector2.zero) {
            // The hidden mouse can be at the edge of the screen, or kept in the middle of it
            moved = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 20f;
        }

        _pointer = Vector2.ClampMagnitude(_pointer + moved, MaxPointer);

        var stick = InputManager.ActiveDevice.RightStick.Vector;
        if (stick.magnitude > 0.5f) {
            _pointer = stick.normalized * MaxPointer;
        }

        if (_pointer.magnitude >= MinPointer) {
            var angle = Mathf.Atan2(_pointer.x, _pointer.y) * Mathf.Rad2Deg;
            _selected = Mathf.RoundToInt((angle + 360f) / (360f / Emotes.Length)) % Emotes.Length;
        }

        _wheel.Select(_selected);

        return _selected < 0 ? null : Emotes[_selected];
    }

    /// <summary>
    /// What is on the screen.
    /// </summary>
    private class Wheel : Component.Component {
        private readonly List<Image> _icons = [];
        private readonly Text _name;

        public Wheel(ComponentGroup group) : base(group, new Vector2(960f, 540f), new Vector2(Size, Size)) {
            var canvasGroup = GameObject.AddComponent<CanvasGroup>();
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;

            var background = Add<Image>(Vector2.zero, Size);
            background.sprite = TextureManager.GetPicture("emote_back");
            background.color = new Color(1f, 1f, 1f, 0.8f);

            for (var i = 0; i < Emotes.Length; i++) {
                var angle = i * 2f * Mathf.PI / Emotes.Length;
                var direction = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));

                var icon = Add<Image>(direction * Radius, IconSize);
                icon.sprite = GetPicture(Emotes[i]);
                _icons.Add(icon);

                var number = AddText(direction * (Radius - 75f), 24);
                number.text = (i + 1).ToString();
                number.color = PanelStyle.ExplanationColor;
            }

            _name = AddText(Vector2.zero, 36);
            _name.font = UiFonts.MenuFont;

            SetActive(false);
        }

        private T Add<T>(Vector2 position, float size) where T : Graphic {
            var child = new GameObject(typeof(T).Name);
            var transform = child.AddComponent<RectTransform>();
            transform.SetParent(GameObject.transform, false);
            transform.anchorMin = transform.anchorMax = transform.pivot = new Vector2(0.5f, 0.5f);
            transform.anchoredPosition = position;
            transform.sizeDelta = new Vector2(size, size);

            var graphic = child.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private Text AddText(Vector2 position, int fontSize) {
            var text = Add<Text>(position, 60f);
            text.font = UiFonts.UIFontRegular;
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        /// <summary>
        /// Make one emote larger and the others less bright.
        /// </summary>
        /// <param name="index">The index of the emote, or -1 for none.</param>
        public void Select(int index) {
            for (var i = 0; i < _icons.Count; i++) {
                var size = i == index ? 1.3f : 1f;
                _icons[i].transform.localScale = new Vector3(size, size, 1f);
                _icons[i].color = new Color(1f, 1f, 1f, index < 0 || i == index ? 1f : 0.55f);
            }

            _name.text = index < 0 ? "Emotes" : Emotes[index] switch {
                Emote.Help => "Help!",
                Emote.Here => "Over here!",
                var emote => emote.ToString()
            };
        }
    }
}
