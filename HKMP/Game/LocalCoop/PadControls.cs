// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using InControl;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// The controls of a controller that are passed on to the hidden copy of the game. The button for the pause menu is not, because
/// that menu is always the one of player 1.
/// </summary>
internal static class PadControls {
    public static readonly InputControlType[] Types = [
        InputControlType.LeftStickUp, InputControlType.LeftStickDown,
        InputControlType.LeftStickLeft, InputControlType.LeftStickRight,
        InputControlType.RightStickUp, InputControlType.RightStickDown,
        InputControlType.RightStickLeft, InputControlType.RightStickRight,
        InputControlType.DPadUp, InputControlType.DPadDown, InputControlType.DPadLeft, InputControlType.DPadRight,
        InputControlType.LeftTrigger, InputControlType.RightTrigger,
        InputControlType.LeftBumper, InputControlType.RightBumper,
        InputControlType.Action1, InputControlType.Action2, InputControlType.Action3, InputControlType.Action4,
        InputControlType.LeftStickButton, InputControlType.RightStickButton, InputControlType.Back
    ];

    public const int Count = 23;

    /// <summary>
    /// The place of the button for the inventory, which has another name on each controller.
    /// </summary>
    public const int Inventory = 22;

    /// <summary>
    /// Read all controls of a controller.
    /// </summary>
    public static void Read(InputDevice device, byte[] values) {
        for (var i = 0; i < Count; i++) {
            var value = device.GetControl(Types[i]).Value;
            values[i] = (byte) (value <= 0f ? 0 : value >= 1f ? 255 : 1 + (int) (value * 253f));
        }
    }
}

/// <summary>
/// The controller of player 2 in the hidden copy of the game, which gets everything from the copy that is shown.
/// </summary>
internal class LinkedPad : InputDevice {
    private readonly byte[] _values = new byte[PadControls.Count];

    /// <summary>
    /// The highest values since the last frame, so that quick presses are not lost when several messages arrive at once.
    /// </summary>
    private readonly byte[] _peaks = new byte[PadControls.Count];

    public LinkedPad() : base("Player 2", true) {
        DeviceClass = InputDeviceClass.Controller;
        DeviceStyle = InputDeviceStyle.Xbox360;
        Meta = "Easy HKMP local co-op";

        for (var i = 0; i < PadControls.Count; i++) {
            // The dead zones were already applied where the controller is connected
            AddControl(PadControls.Types[i], PadControls.Types[i].ToString(), 0f, 1f);
        }
    }

    /// <summary>
    /// Set the controls to those of a message.
    /// </summary>
    public void Set(byte[] values) {
        for (var i = 0; i < PadControls.Count; i++) {
            _values[i] = values[i];
            if (values[i] > _peaks[i]) {
                _peaks[i] = values[i];
            }
        }
    }

    /// <summary>
    /// Let go of everything.
    /// </summary>
    public void Release() {
        for (var i = 0; i < PadControls.Count; i++) {
            _values[i] = _peaks[i] = 0;
        }
    }

    public override void Update(ulong updateTick, float deltaTime) {
        for (var i = 0; i < PadControls.Count; i++) {
            UpdateWithValue(PadControls.Types[i], _peaks[i] / 255f, updateTick, deltaTime);
            _peaks[i] = _values[i];
        }
    }
}
