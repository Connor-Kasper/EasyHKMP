// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Ui.Component;

/// <summary>
/// An input component specifically for the chat.
/// </summary>
internal class ChatInputComponent : InputComponent {
    /// <summary>
    /// List of characters that are disallowed to be input.
    /// </summary>
    private static readonly List<char> DisallowedChars = new() {
        '\n'
    };
    
    /// <summary>
    /// Action that is executed when the user submits the input field.
    /// </summary>
    public event Action<string> OnSubmit;

    public ChatInputComponent(
        ComponentGroup componentGroup,
        Vector2 position,
        Vector2 size,
        int fontSize
    ) : base(
        componentGroup,
        position,
        size,
        "",
        "",
        TextureManager.InputFieldBg,
        UiFonts.UIFontRegular,
        fontSize
    ) {
        Text.alignment = TextAnchor.MiddleLeft;

        InputField.characterLimit = ChatMessage.MaxMessageLength;

        InputField.onValidateInput += (_, _, addedChar) => {
            if (DisallowedChars.Contains(addedChar)) {
                return '\0';
            }

            return addedChar;
        };

        MonoBehaviourUtil.Instance.OnUpdateEvent += () => {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) {
                OnSubmit?.Invoke(InputField.text);

                InputField.text = "";
            }
        };
    }

    /// <summary>
    /// Focus the input field.
    /// </summary>
    /// <param name="showKeyboard">Whether the player may need the on-screen keyboard of Steam.</param>
    public void Focus(bool showKeyboard) {
        InputField.ActivateInputField();

        if (showKeyboard) {
            ShowSteamKeyboard();
        }
    }
}
