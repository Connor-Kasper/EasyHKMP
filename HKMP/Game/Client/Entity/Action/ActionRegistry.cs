// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Util;
using HutongGames.PlayMaker;
using Newtonsoft.Json;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity.Action; 

/// <summary>
/// Static class that manages loading and storing of action data. Specifically, which actions execute every frame.
/// </summary>
internal static class ActionRegistry {
    /// <summary>
    /// The file path of the embedded resource file for the action registry.
    /// </summary>
    private const string ActionRegistryFilePath = "Hkmp.Resource.action-registry.json";
    
    /// <summary>
    /// List of all entity registry entries that are loaded from the embedded file.
    /// </summary>
    private static List<ActionRegistryEntry> Entries { get; }

    static ActionRegistry() {
        Entries = FileUtil.LoadObjectFromEmbeddedJson<List<ActionRegistryEntry>>(ActionRegistryFilePath);
        if (Entries == null) {
            Logger.Warn("Could not load action registry");
        }
    }

    /// <summary>
    /// Checks whether the given FSM action is an action that executes continuously. This is the case for actions
    /// that have the "everyFrame" field and the value for this field is true or in several other specific cases
    /// (such as actions related to collisions).
    /// </summary>
    /// <param name="action">The FSM action to check.</param>
    /// <returns>true if the action executes continuously; otherwise false.</returns>
    public static bool IsActionContinuous(FsmStateAction action) {
        var entry = Entries.FirstOrDefault(entry => entry.Type == action.GetType().Name);
        if (entry == null) {
            return IsUnlistedActionContinuous(action);
        }

        if (entry.UpdateField == null) {
            return true;
        }

        var type = action.GetType();
        var fieldInfo = type.GetField(entry.UpdateField);
        if (fieldInfo == null) {
            Logger.Warn($"Could not find field on FSM state action class: {type}, {entry.UpdateField}");
            return false;
        }

        var value = fieldInfo.GetValue(action);
        if (value is bool boolValue) {
            return boolValue;
        }

        if (value is FsmInt fsmIntValue) {
            return fsmIntValue.Value > 0;
        }

        Logger.Warn($"Could not find type of the field on FSM state action class: {type}, {entry.UpdateField}");
        return false;
    }

    /// <summary>
    /// Methods of actions that are called for as long as the state is active.
    /// </summary>
    private static readonly string[] ContinuousMethods = [
        "OnUpdate", "OnFixedUpdate", "OnLateUpdate", "DoCollisionEnter2D", "DoCollisionStay2D", "DoTriggerEnter2D",
        "DoTriggerStay2D"
    ];

    /// <summary>
    /// Actions that have such methods, but only do something once.
    /// </summary>
    private static readonly string[] SingleActions = ["Audio", "PlayVibration", "Destroy", "Load", "Call", "Fade"];

    /// <summary>
    /// The results of <see cref="IsUnlistedActionContinuous" /> for types without their own setting.
    /// </summary>
    private static readonly Dictionary<Type, bool> UnlistedTypes = new();

    /// <summary>
    /// Checks whether an action that is not in the registry executes continuously. Without those, an enemy that a player
    /// takes over from another player could stand still forever.
    /// </summary>
    private static bool IsUnlistedActionContinuous(FsmStateAction action) {
        var type = action.GetType();

        switch (type.GetField("everyFrame")?.GetValue(action)) {
            case bool everyFrame:
                return everyFrame;
            case FsmBool everyFrame:
                return everyFrame.Value;
        }

        if (!UnlistedTypes.TryGetValue(type, out var isContinuous)) {
            // Walking is done in a coroutine
            isContinuous = type.Name == "WalkLeftRight" ||
                           !SingleActions.Any(type.Name.StartsWith) && ContinuousMethods.Any(name =>
                               type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(method =>
                                   method.Name == name && method.DeclaringType != typeof(FsmStateAction)
                               )
                           );
            UnlistedTypes[type] = isContinuous;
        }

        return isContinuous;
    }
}

/// <summary>
/// Class representing a single entry in the action registry that contains the relevant data for an action.
/// </summary>
internal class ActionRegistryEntry {
    /// <summary>
    /// The type of the action.
    /// </summary>
    [JsonProperty("type")]
    public string Type { get; set; }
    
    /// <summary>
    /// The name of the field that controls whether the actions is checked every frame.
    /// </summary>
    [JsonProperty("update_field")]
    public string UpdateField { get; set; }
}
