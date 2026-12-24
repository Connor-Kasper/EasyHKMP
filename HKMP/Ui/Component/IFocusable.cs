// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Ui.Component;

/// <summary>
/// A component that players can choose with a controller or the keyboard.
/// </summary>
internal interface IFocusable {
    /// <summary>
    /// The object that the game's menus should see as selected while this is chosen.
    /// </summary>
    GameObject FocusObject { get; }

    /// <summary>
    /// Whether the component is visible and can be used.
    /// </summary>
    bool CanFocus { get; }

    /// <summary>
    /// Whether the mouse is on the component.
    /// </summary>
    bool IsHovered { get; }

    /// <summary>
    /// Whether the player is typing in the component, so that keys are letters.
    /// </summary>
    bool IsTyping { get; }

    /// <summary>
    /// Get the position of the component.
    /// </summary>
    Vector2 GetPosition();

    /// <summary>
    /// Show whether the component is the chosen one.
    /// </summary>
    void SetFocused(bool focused);

    /// <summary>
    /// Do what a click on the component does.
    /// </summary>
    void Submit();
}
