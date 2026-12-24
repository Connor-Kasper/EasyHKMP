// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Ui.Resources;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Hkmp.Ui.Component;

/// <inheritdoc cref="IButtonComponent" />
internal class ButtonComponent : Component, IButtonComponent, IFocusable {
    /// <summary>
    /// The default width of a button.
    /// </summary>
    private const float DefaultWidth = 240f;

    /// <summary>
    /// The default height of a button.
    /// </summary>
    public const float DefaultHeight = 38f;

    /// <summary>
    /// The background sprites.
    /// </summary>
    private readonly MultiStateSprite _bgSprite;

    /// <summary>
    /// The Unity Text component.
    /// </summary>
    private readonly Text _text;

    /// <summary>
    /// The Unity Image component.
    /// </summary>
    private readonly Image _image;

    /// <summary>
    /// The action that is executed when the button is pressed.
    /// </summary>
    private Action _onPress;

    /// <summary>
    /// Whether the button is interactable (i.e. can be pressed).
    /// </summary>
    private bool _interactable;

    /// <summary>
    /// Whether the user is hovering over the button.
    /// </summary>
    private bool _isHover;

    /// <summary>
    /// Whether the user has their mouse down on the button.
    /// </summary>
    private bool _isMouseDown;

    /// <summary>
    /// Whether the button is chosen with a controller or the keyboard.
    /// </summary>
    private bool _isFocused;

    /// <inheritdoc />
    public GameObject FocusObject => GameObject;

    /// <inheritdoc />
    public bool CanFocus => _interactable && GameObject != null && GameObject.activeInHierarchy;

    /// <inheritdoc />
    public bool IsHovered => _isHover;

    /// <inheritdoc />
    public bool IsTyping => false;

    /// <summary>
    /// The background while the mouse button is not held.
    /// </summary>
    private Sprite IdleSprite => !_interactable ? _bgSprite.Disabled :
        _isHover || _isFocused ? _bgSprite.Hover : _bgSprite.Neutral;

    public ButtonComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        string text
    ) : this(
        componentGroup,
        position,
        new Vector2(DefaultWidth, DefaultHeight),
        text,
        TextureManager.ButtonBg,
        UiFonts.UIFontRegular,
        UiManager.NormalFontSize) {
    }

    public ButtonComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        string text,
        MultiStateSprite bgSprite,
        Font font,
        int fontSize
    ) : this(
        componentGroup,
        position,
        size,
        text,
        bgSprite,
        font,
        Color.white,
        fontSize
    ) {
    }

    public ButtonComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        string text,
        MultiStateSprite bgSprite,
        Font font,
        Color textColor,
        int fontSize
    ) : base(componentGroup, position, size) {
        _bgSprite = bgSprite;
        _interactable = true;

        // Create background image
        _image = GameObject.AddComponent<Image>();
        _image.sprite = bgSprite.Neutral;
        _image.type = Image.Type.Sliced;

        // Create the text component in the button
        var textObject = new GameObject();
        textObject.AddComponent<RectTransform>().sizeDelta = size;
        _text = textObject.AddComponent<Text>();
        _text.text = text;
        _text.font = font;
        _text.fontSize = fontSize;
        _text.alignment = TextAnchor.MiddleCenter;
        _text.color = textColor;

        // Set the transform parent to the ButtonComponent gameObject
        textObject.transform.SetParent(GameObject.transform, false);
        Object.DontDestroyOnLoad(textObject);

        var eventTrigger = GameObject.AddComponent<EventTrigger>();
        _isMouseDown = false;
        _isHover = false;

        AddEventTrigger(eventTrigger, EventTriggerType.PointerEnter, data => {
            _isHover = true;
            _image.sprite = IdleSprite;
        });
        AddEventTrigger(eventTrigger, EventTriggerType.PointerExit, data => {
            _isHover = false;
            if (!_isMouseDown) {
                _image.sprite = IdleSprite;
            }
        });
        AddEventTrigger(eventTrigger, EventTriggerType.PointerDown, data => {
            _isMouseDown = true;
            // A tap on a touchscreen can come before the pointer gets here
            _isHover = true;

            if (_interactable) {
                _image.sprite = bgSprite.Active;
            }
        });
        AddEventTrigger(eventTrigger, EventTriggerType.PointerUp, data => {
            _isMouseDown = false;

            _image.sprite = IdleSprite;

            if (_interactable && _isHover) {
                _onPress?.Invoke();
            }
        });
    }

    /// <inheritdoc />
    public void SetText(string text) {
        _text.text = text;
    }

    /// <summary>
    /// Change the color of the text.
    /// </summary>
    /// <param name="color">The color.</param>
    public void SetTextColor(Color color) {
        _text.color = color;
    }

    /// <inheritdoc />
    public void SetOnPress(Action action) {
        _onPress = action;
    }

    /// <inheritdoc />
    public void SetFocused(bool focused) {
        _isFocused = focused;

        if (_image != null && !_isMouseDown) {
            _image.sprite = IdleSprite;
        }
    }

    /// <inheritdoc />
    public void Submit() {
        if (_interactable) {
            _onPress?.Invoke();
        }
    }

    /// <inheritdoc />
    public void SetInteractable(bool interactable) {
        _interactable = interactable;
        _image.sprite = IdleSprite;

        var color = _text.color;
        color.a = interactable ? 1f : NotInteractableOpacity;
        _text.color = color;
    }

    /// <summary>
    /// Evaluates the state of the button to make sure the background sprite is correct.
    /// </summary>
    private void EvaluateState() {
        if (GameObject == null || _image == null) {
            return;
        }

        if (!GameObject.activeSelf) {
            _isHover = false;
            _isMouseDown = false;
            _image.sprite = IdleSprite;
        }
    }

    /// <inheritdoc />
    public override void SetGroupActive(bool groupActive) {
        base.SetGroupActive(groupActive);

        EvaluateState();
    }

    /// <inheritdoc />
    public override void SetActive(bool active) {
        base.SetActive(active);

        EvaluateState();
    }
}
