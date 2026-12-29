// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using InControl;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Finds out which controllers are the same one. Steam Input, DS4Windows and similar programs add a controller of their own
/// that repeats everything the real one does, and some games then see both. For local co-op they have to count as one: if
/// player 2 got the copy of player 1's controller, both knights would do the same.
/// Two controllers are the same one if the same buttons are pressed on both of them at the same time, again and again.
/// </summary>
internal static class PadTwins {
    /// <summary>
    /// How many times in a row the same has to happen on both controllers, and with how many different buttons or directions.
    /// </summary>
    private const int NeededMatches = 6;
    private const int NeededControls = 3;

    /// <summary>
    /// How many times in a row something has to happen on only one of them until they are two controllers again.
    /// </summary>
    private const int NeededDifferences = 3;

    /// <summary>
    /// How far apart the same press can arrive, in seconds, and how far apart it can be if a stick or trigger is moved
    /// slowly, because the two can have different dead zones.
    /// </summary>
    private const float SameTime = 0.05f;
    private const float SlowTime = 0.3f;

    private const float PressValue = 0.6f;
    private const float ReleaseValue = 0.3f;

    /// <summary>
    /// What happened on one controller.
    /// </summary>
    private class Pad {
        public InputDevice Device;
        public readonly bool[] IsPressed = new bool[PadControls.Count];

        /// <summary>
        /// When each control was pressed last, and whether that still has to be compared with the other controllers.
        /// </summary>
        public readonly float[] PressTimes = Enumerable.Repeat(-100f, PadControls.Count).ToArray();
        public readonly bool[] IsNew = new bool[PadControls.Count];
    }

    /// <summary>
    /// What was found out about two controllers.
    /// </summary>
    private class Pair {
        public Pad First;
        public Pad Second;
        public int NumMatches;
        public int NumDifferences;
        public int Controls;
        public bool AreTwins;
    }

    private static readonly List<Pad> Pads = [];
    private static readonly List<Pair> Pairs = [];

    /// <summary>
    /// Look at what happens on all controllers. This has to be called every frame.
    /// </summary>
    public static void Update() {
        if (!InputManager.IsSetup) {
            return;
        }

        Pads.RemoveAll(pad => !IsPad(pad.Device));
        Pairs.RemoveAll(pair => !Pads.Contains(pair.First) || !Pads.Contains(pair.Second));

        var devices = InputManager.Devices;
        for (var i = 0; i < devices.Count; i++) {
            if (!IsPad(devices[i]) || Find(devices[i]) != null) {
                continue;
            }

            var added = new Pad { Device = devices[i] };
            foreach (var pad in Pads) {
                Pairs.Add(new Pair { First = pad, Second = added });
            }

            Pads.Add(added);
        }

        if (Pads.Count < 2) {
            return;
        }

        var now = Time.realtimeSinceStartup;
        foreach (var pad in Pads) {
            for (var i = 0; i < PadControls.Count; i++) {
                var value = pad.Device.GetControl(PadControls.Types[i]).Value;
                if (pad.IsPressed[i]) {
                    pad.IsPressed[i] = value > ReleaseValue;
                } else if (value >= PressValue) {
                    pad.IsPressed[i] = pad.IsNew[i] = true;
                    pad.PressTimes[i] = now;
                }
            }
        }

        foreach (var pad in Pads) {
            for (var i = 0; i < PadControls.Count; i++) {
                // By then the other one would have been pressed as well
                if (pad.IsNew[i] && now - pad.PressTimes[i] > (IsSlow(i) ? SlowTime : SameTime)) {
                    pad.IsNew[i] = false;
                    Compare(pad, i);
                }
            }
        }
    }

    /// <summary>
    /// Compare a press on one controller with what happened on the others.
    /// </summary>
    private static void Compare(Pad pad, int control) {
        foreach (var pair in Pairs) {
            if (pair.First != pad && pair.Second != pad) {
                continue;
            }

            var other = pair.First == pad ? pair.Second : pair.First;
            var difference = Mathf.Abs(other.PressTimes[control] - pad.PressTimes[control]);

            // A slow frame can come between the two
            if (difference <= Mathf.Max(SameTime, 2f * Time.unscaledDeltaTime)) {
                // The press on the other one is compared as well, but it is the same one
                if (pair.First != pad) {
                    continue;
                }

                pair.NumDifferences = 0;
                pair.NumMatches++;
                pair.Controls |= 1 << control;

                if (!pair.AreTwins && pair.NumMatches >= NeededMatches && CountBits(pair.Controls) >= NeededControls) {
                    pair.AreTwins = true;
                    Logger.Info($"'{pair.First.Device.Name}' and '{pair.Second.Device.Name}' are the same controller");
                }
            } else if (!IsSlow(control) || difference > SlowTime) {
                pair.NumMatches = 0;
                pair.Controls = 0;
                pair.NumDifferences++;

                if (pair.AreTwins && pair.NumDifferences >= NeededDifferences) {
                    pair.AreTwins = false;
                    Logger.Info($"'{pair.First.Device.Name}' and '{pair.Second.Device.Name}' are two controllers");
                }
            }
        }
    }

    /// <summary>
    /// Whether an input device is a controller that can be used.
    /// </summary>
    public static bool IsPad(InputDevice device) =>
        device.IsAttached && !device.IsUnknown && device.DeviceClass == InputDeviceClass.Controller;

    /// <summary>
    /// Whether two input devices are the same controller.
    /// </summary>
    public static bool AreSame(InputDevice first, InputDevice second) => first != null && second != null &&
        (first == second || FindPair(first, second) is { AreTwins: true });

    /// <summary>
    /// Whether two input devices could be the same controller, because until now all that happened was the same on both.
    /// </summary>
    public static bool CouldBeSame(InputDevice first, InputDevice second) =>
        AreSame(first, second) || FindPair(first, second) is { NumMatches: > 0 };

    private static Pad Find(InputDevice device) => Pads.Find(pad => pad.Device == device);

    private static Pair FindPair(InputDevice first, InputDevice second) => Pairs.Find(pair =>
        pair.First.Device == first && pair.Second.Device == second ||
        pair.First.Device == second && pair.Second.Device == first);

    /// <summary>
    /// Whether a control is a stick or a trigger.
    /// </summary>
    private static bool IsSlow(int control) => PadControls.Types[control] is
        InputControlType.LeftStickUp or InputControlType.LeftStickDown or
        InputControlType.LeftStickLeft or InputControlType.LeftStickRight or
        InputControlType.RightStickUp or InputControlType.RightStickDown or
        InputControlType.RightStickLeft or InputControlType.RightStickRight or
        InputControlType.LeftTrigger or InputControlType.RightTrigger;

    private static int CountBits(int value) {
        var count = 0;
        for (; value != 0; value &= value - 1) {
            count++;
        }

        return count;
    }
}
