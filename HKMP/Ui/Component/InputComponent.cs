// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Resources;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Hkmp.Ui.Component;

/// <inheritdoc cref="IInputComponent" />
internal class InputComponent : Component, IInputComponent, IFocusable {
    /// <summary>
    /// The default width of the component.
    /// </summary>
    protected const float DefaultWidth = 240f;

    /// <summary>
    /// The default height of the component.
    /// </summary>
    public const float DefaultHeight = 38f;

    /// <summary>
    /// The margin of the text with the borders of the component.
    /// </summary>
    private const float TextMargin = 5f;

    /// <summary>
    /// The background sprites.
    /// </summary>
    private readonly MultiStateSprite _bgSprite;

    /// <summary>
    /// The Unity InputField component. 
    /// </summary>
    protected readonly InputField InputField;

    /// <summary>
    /// The Unity Text component.
    /// </summary>
    protected readonly Text Text;

    /// <summary>
    /// The Unity Image component.
    /// </summary>
    protected readonly Image Image;

    /// <summary>
    /// Whether this input field is interactable.
    /// </summary>
    protected bool Interactable;

    /// <summary>
    /// The action to execute when the input changes.
    /// </summary>
    private Action<string> _onChange;

    /// <summary>
    /// Whether the mouse is on the field.
    /// </summary>
    private bool _isHover;

    /// <summary>
    /// Whether the field is chosen with a controller or the keyboard.
    /// </summary>
    private bool _isFocused;

    /// <inheritdoc />
    public GameObject FocusObject => GameObject;

    /// <inheritdoc />
    public bool CanFocus => Interactable && GameObject != null && GameObject.activeInHierarchy;

    /// <inheritdoc />
    public bool IsHovered => _isHover && CanFocus;

    /// <inheritdoc />
    public bool IsTyping => InputField.isFocused;

    /// <summary>
    /// The background while the mouse button is not held.
    /// </summary>
    private Sprite IdleSprite => !Interactable ? _bgSprite.Disabled :
        _isHover && !IsTyping ? _bgSprite.Hover :
        _isFocused ? _bgSprite.Active : _bgSprite.Neutral;

    public InputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        string defaultValue,
        string placeholderText,
        int characterLimit = 0,
        InputField.CharacterValidation characterValidation = InputField.CharacterValidation.None,
        InputField.OnValidateInput onValidateInput = null
    ) : this(
        componentGroup,
        position,
        new Vector2(DefaultWidth, DefaultHeight),
        defaultValue,
        placeholderText,
        TextureManager.InputFieldBg,
        UiFonts.UIFontRegular,
        UiManager.NormalFontSize,
        characterLimit,
        characterValidation,
        onValidateInput
    ) {
    }

    public InputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        string defaultValue,
        string placeholderText,
        MultiStateSprite bgSprite,
        Font font,
        int fontSize,
        int characterLimit = 0,
        InputField.CharacterValidation characterValidation = InputField.CharacterValidation.None,
        InputField.OnValidateInput onValidateInput = null
    ) : base(componentGroup, position, size) {
        _bgSprite = bgSprite;

        Interactable = true;

        // Create background image
        Image = GameObject.AddComponent<Image>();
        Image.sprite = bgSprite.Neutral;
        Image.type = Image.Type.Sliced;

        var placeholder = new GameObject();
        placeholder.AddComponent<RectTransform>().sizeDelta = size;
        var placeholderTextComponent = placeholder.AddComponent<Text>();
        placeholderTextComponent.text = placeholderText;
        placeholderTextComponent.font = font;
        placeholderTextComponent.fontSize = fontSize;
        placeholderTextComponent.alignment = TextAnchor.MiddleCenter;
        // Make the color white with opacity so it is clearly different from inputted text
        placeholderTextComponent.color = new Color(1f, 1f, 1f, 0.5f);

        // Set the transform parent to the InputComponent gameObject
        placeholder.transform.SetParent(GameObject.transform, false);
        Object.DontDestroyOnLoad(placeholder);

        var textObject = new GameObject();
        textObject.AddComponent<RectTransform>().sizeDelta = size - new Vector2(TextMargin * 2f, 0f);
        Text = textObject.AddComponent<Text>();
        Text.text = defaultValue;
        Text.font = font;
        Text.fontSize = fontSize;
        Text.alignment = TextAnchor.MiddleCenter;
        Text.color = Color.white;

        // Set the transform parent to the InputComponent gameObject
        textObject.transform.SetParent(GameObject.transform, false);

        Object.DontDestroyOnLoad(textObject);

        // Create the actual inputField component
        InputField = GameObject.AddComponent<TextField>();
        InputField.targetGraphic = Image;
        InputField.placeholder = placeholderTextComponent;
        InputField.textComponent = Text;
        InputField.text = defaultValue;
        InputField.characterValidation = characterValidation;
        InputField.characterLimit = characterLimit;

        if (onValidateInput != null) {
            InputField.onValidateInput += onValidateInput;
        }

        InputField.shouldActivateOnSelect = false;
        // PanelFocus does this, together with the buttons
        InputField.navigation = new Navigation { mode = Navigation.Mode.None };
        InputField.onValueChanged.AddListener(value => { _onChange?.Invoke(value); });

        var eventTrigger = GameObject.AddComponent<EventTrigger>();

        AddEventTrigger(eventTrigger, EventTriggerType.PointerEnter, data => {
            _isHover = true;
            Image.sprite = IdleSprite;
        });
        AddEventTrigger(eventTrigger, EventTriggerType.PointerExit, data => {
            _isHover = false;
            Image.sprite = IdleSprite;
        });
        AddEventTrigger(eventTrigger, EventTriggerType.PointerDown, data => {
            if (Interactable) {
                Image.sprite = bgSprite.Active;
                ShowSteamKeyboard();
            }
        });
    }

    /// <summary>
    /// A text field that doesn't start to be typed in because of the Enter key. <see cref="Submit"/> does that, and the
    /// press that ends the typing would start it again.
    /// </summary>
    private class TextField : InputField {
        public override void OnSubmit(BaseEventData eventData) {
        }
    }

    /// <summary>
    /// Show the on-screen keyboard of Steam, which only happens on a Steam Deck and in Steam's Big Picture mode.
    /// </summary>
    protected void ShowSteamKeyboard() {
        var corners = new Vector3[4];
        ((RectTransform) GameObject.transform).GetWorldCorners(corners);

        // Steam moves the keyboard away from the field, and counts from the top of the screen
        SteamP2P.ShowKeyboard(
            (int) corners[0].x,
            (int) (Screen.height - corners[1].y),
            (int) (corners[2].x - corners[0].x),
            (int) (corners[1].y - corners[0].y)
        );
    }

    /// <inheritdoc />
    public virtual void SetFocused(bool focused) {
        _isFocused = focused;

        if (Image != null) {
            Image.sprite = IdleSprite;
        }
    }

    /// <inheritdoc />
    public virtual void Submit() {
        InputField.ActivateInputField();
        ShowSteamKeyboard();
    }

    /// <summary>
    /// Sets the alpha value of the text.
    /// </summary>
    /// <param name="alpha">The float alpha.</param>
    protected void SetTextAlpha(float alpha) {
        var color = Text.color;
        color.a = alpha;
        Text.color = color;
    }

    /// <inheritdoc />
    public void SetInteractable(bool interactable) {
        Interactable = interactable;

        InputField.interactable = interactable;

        Image.sprite = IdleSprite;
        SetTextAlpha(interactable ? 1f : NotInteractableOpacity);
    }

    /// <inheritdoc />
    public virtual void SetInput(string input) {
        InputField.text = input;
    }

    /// <inheritdoc />
    public virtual string GetInput() {
        return InputField.text;
    }

    /// <inheritdoc />
    public void SetOnChange(Action<string> onChange) {
        _onChange = onChange;
    }

    /// <summary>
    /// Forget the mouse when the field is hidden, because Unity doesn't tell a hidden object that the mouse left it.
    /// </summary>
    private void EvaluateState() {
        // The base class already calls this while the field is made
        if (GameObject == null || Image == null) {
            return;
        }

        if (!GameObject.activeSelf) {
            _isHover = false;
            Image.sprite = IdleSprite;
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
