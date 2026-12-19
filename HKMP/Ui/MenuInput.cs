// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using InControl;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// Reads the buttons that the player set in the game for a panel that is open during the game. The actions themselves are
/// disabled in that time so the knight does not react, so this looks at the keys and buttons behind them.
/// </summary>
internal class MenuInput {
    /// <summary>
    /// The time in seconds after which a held direction counts as pressed again, and then every time after that.
    /// </summary>
    private const float FirstRepeatTime = 0.4f;
    private const float RepeatTime = 0.13f;

    /// <summary>
    /// The actions that were pressed in the last frame, with the time of the next repetition.
    /// </summary>
    private readonly Dictionary<PlayerAction, float> _pressedActions = new();

    /// <summary>
    /// Whether the player last used a controller.
    /// </summary>
    public bool IsController { get; private set; }

    public bool Left { get; private set; }
    public bool Right { get; private set; }
    public bool Up { get; private set; }
    public bool Down { get; private set; }
    public bool Submit { get; private set; }
    public bool Cancel { get; private set; }

    /// <summary>
    /// The button of the dream nail, which is used for saving.
    /// </summary>
    public bool Save { get; private set; }

    /// <summary>
    /// Start to read the buttons. Those that are held already don't count until they are pressed again.
    /// </summary>
    public void Start() {
        _pressedActions.Clear();
        IsController = InputHandler.Instance.lastActiveController == BindingSourceType.DeviceBindingSource;

        var actions = InputHandler.Instance.inputActions;
        foreach (var action in new[] {
                     actions.left, actions.right, actions.up, actions.down, actions.menuSubmit, actions.menuCancel,
                     actions.pause, actions.jump, actions.attack, actions.cast, actions.dreamNail
                 }) {
            if (IsPressed(action)) {
                _pressedActions[action] = float.PositiveInfinity;
            }
        }
    }

    /// <summary>
    /// Read the buttons. Called in every frame.
    /// </summary>
    public void Update() {
        var actions = InputHandler.Instance.inputActions;

        Left = WasPressed(actions.left, true);
        Right = WasPressed(actions.right, true);
        Up = WasPressed(actions.up);
        Down = WasPressed(actions.down);
        Save = WasPressed(actions.dreamNail);

        // The game decides which of these is which, because that differs between controllers
        var menuAction = Platform.Current.GetMenuAction(
            WasPressed(actions.menuSubmit),
            WasPressed(actions.menuCancel),
            WasPressed(actions.jump),
            WasPressed(actions.attack),
            WasPressed(actions.cast)
        );
        Submit = menuAction == Platform.MenuActions.Submit;
        Cancel = WasPressed(actions.pause) || menuAction == Platform.MenuActions.Cancel;
    }

    /// <summary>
    /// Whether a button is held that would make the knight do something.
    /// </summary>
    public bool IsButtonHeld() {
        var actions = InputHandler.Instance.inputActions;
        return IsPressed(actions.jump) || IsPressed(actions.attack) || IsPressed(actions.cast) ||
               IsPressed(actions.dreamNail) || IsPressed(actions.menuSubmit) || IsPressed(actions.menuCancel);
    }

    /// <summary>
    /// Whether an action was pressed in this frame.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <param name="canRepeat">Whether it counts again while it is held.</param>
    private bool WasPressed(PlayerAction action, bool canRepeat = false) {
        if (!IsPressed(action)) {
            _pressedActions.Remove(action);
            return false;
        }

        var time = Time.unscaledTime;
        if (!_pressedActions.TryGetValue(action, out var repeatTime)) {
            _pressedActions[action] = time + FirstRepeatTime;
            return true;
        }

        if (!canRepeat || time < repeatTime) {
            return false;
        }

        _pressedActions[action] = time + RepeatTime;
        return true;
    }

    /// <summary>
    /// Whether one of the keys or buttons of an action is pressed.
    /// </summary>
    private bool IsPressed(PlayerAction action) {
        foreach (var binding in action.UnfilteredBindings) {
            if (binding.GetState(InputManager.ActiveDevice)) {
                IsController = binding.BindingSourceType == BindingSourceType.DeviceBindingSource;
                return true;
            }
        }

        return false;
    }
}
