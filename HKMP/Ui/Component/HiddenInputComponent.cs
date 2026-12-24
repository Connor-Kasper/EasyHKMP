// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Ui.Resources;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hkmp.Ui.Component;

/// <summary>
/// An input component that is hidden until the user clicks on it.
/// </summary>
internal class HiddenInputComponent : InputComponent {
    /// <summary>
    /// The text that appears when the input is hidden.
    /// </summary>
    private const string HiddenText = "Hidden";

    /// <summary>
    /// String that stores the current input if it is not displayed.
    /// </summary>
    private string _currentInput;

    /// <summary>
    /// Whether the input is hidden.
    /// </summary>
    private bool _isHidden;

    protected HiddenInputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        string defaultValue,
        string placeholderText,
        int fontSize,
        InputField.CharacterValidation characterValidation = InputField.CharacterValidation.None,
        float width = DefaultWidth
    ) : this(
        componentGroup,
        position,
        new Vector2(width, DefaultHeight),
        defaultValue,
        placeholderText,
        TextureManager.InputFieldBg,
        UiFonts.UIFontRegular,
        fontSize,
        characterValidation
    ) {
    }

    private HiddenInputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        string defaultValue,
        string placeholderText,
        MultiStateSprite bgSprite,
        Font font,
        int fontSize,
        InputField.CharacterValidation characterValidation = InputField.CharacterValidation.None
    ) : base(
        componentGroup,
        position,
        size,
        defaultValue,
        placeholderText,
        bgSprite,
        font,
        fontSize,
        0,
        characterValidation
    ) {
        _isHidden = true;

        _currentInput = defaultValue;

        InputField.text = HiddenText;
        SetTextAlpha(NotInteractableOpacity);

        var eventTrigger = GameObject.GetComponent<EventTrigger>();

        AddEventTrigger(eventTrigger, EventTriggerType.PointerDown, _ => Reveal());
        // The mouse can leave and come back between these two
        AddEventTrigger(eventTrigger, EventTriggerType.PointerClick, _ => Reveal());
        AddEventTrigger(eventTrigger, EventTriggerType.PointerExit, _ => {
            if (!IsTyping) {
                Hide();
            }
        });
        InputField.onEndEdit.AddListener(_ => Hide());
    }

    /// <summary>
    /// Show the input, so the player can change it.
    /// </summary>
    private void Reveal() {
        if (!_isHidden || !Interactable) {
            return;
        }

        _isHidden = false;
        InputField.text = _currentInput;
        SetTextAlpha(1f);
    }

    /// <summary>
    /// Store the input and hide it.
    /// </summary>
    private void Hide() {
        if (_isHidden) {
            return;
        }

        _isHidden = true;
        _currentInput = InputField.text;
        InputField.text = HiddenText;
        SetTextAlpha(NotInteractableOpacity);
    }

    /// <inheritdoc />
    public override void Submit() {
        Reveal();
        base.Submit();
    }

    /// <inheritdoc />
    public override void SetFocused(bool focused) {
        base.SetFocused(focused);

        if (!focused) {
            Hide();
        }
    }

    /// <inheritdoc />
    public override void SetInput(string input) {
        if (_isHidden) {
            _currentInput = input;
        } else {
            InputField.text = input;
        }
    }

    /// <inheritdoc />
    public override string GetInput() {
        return _isHidden ? _currentInput : InputField.text;
    }
}
