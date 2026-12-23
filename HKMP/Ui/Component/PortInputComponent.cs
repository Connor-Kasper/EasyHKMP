// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Ui.Resources;
using UnityEngine;

namespace Hkmp.Ui.Component;

/// <summary>
/// Input component specifically for the port input.
/// </summary>
internal class PortInputComponent : InputComponent {
    /// <summary>
    /// List of characters that are allowed to be input.
    /// </summary>
    private static readonly List<char> AllowedChars = new List<char> {
        '0', '1', '2', '3', '4', '5', '6', '7', '8', '9'
    };

    public PortInputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        string defaultValue,
        string placeholderText,
        float width = DefaultWidth
    ) : base(
        componentGroup,
        position,
        new Vector2(width, DefaultHeight),
        defaultValue,
        placeholderText,
        TextureManager.InputFieldBg,
        UiFonts.UIFontRegular,
        UiManager.NormalFontSize,
        characterLimit: 5
    ) {
        InputField.onValidateInput += (text, index, addedChar) => {
            if (!AllowedChars.Contains(addedChar)) {
                return '\0';
            }

            return addedChar;
        };
    }
}
