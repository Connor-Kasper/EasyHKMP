// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Logging;
using HutongGames.PlayMaker;
using MonoMod.RuntimeDetour;
using UnityEngine.SceneManagement;

namespace Hkmp.Game.Client.Entity.Action; 

/// <summary>
/// Static class for registering callbacks on the "OnEnter" method of an <see cref="FsmStateAction"/> class.
/// </summary>
internal static class FsmActionHooks {
    /// <summary>
    /// Dictionary mapping types (subtypes of <see cref="FsmStateAction"/>) to an hook class.
    /// </summary>
    private static readonly Dictionary<Type, FsmActionHook> TypeEvents;

    /// <summary>
    /// List of all registered hooks. Used to loop over and remove all.
    /// </summary>
    // ReSharper disable once CollectionNeverQueried.Local
    private static readonly List<Hook> Hooks;

    /// <summary>
    /// The FSMs that we took over from another player in this scene, see <see cref="AddTakenOver"/>.
    /// </summary>
    private static readonly HashSet<HutongGames.PlayMaker.Fsm> TakenOver = [];

    static FsmActionHooks() {
        TypeEvents = new Dictionary<Type, FsmActionHook>();
        Hooks = new List<Hook>();
    }

    /// <summary>
    /// Register hooks for the FSM actions.
    /// </summary>
    public static void RegisterHooks() {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;
    }

    /// <summary>
    /// Deregister hooks for the FSM actions. This will also clear the registered hooks for the type events.
    /// </summary>
    public static void DeregisterHooks() {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnSceneChanged;
        
        ResetHooks();
    }

    /// <summary>
    /// Register an action as callback on the "OnEnter" method of an <see cref="FsmStateAction"/> class.
    /// </summary>
    /// <param name="type">The subtype of <see cref="FsmStateAction"/> to register the callback for.</param>
    /// <param name="action">The action that will be called when the "OnEnter" method executes with the instance
    /// as the parameter to the action.</param>
    public static void RegisterFsmStateActionType(Type type, Action<FsmStateAction> action) {
        if (!TypeEvents.TryGetValue(type, out var fsmActionHook)) {
            fsmActionHook = new FsmActionHook();

            var onEnterMethodInfo = type.GetMethod("OnEnter");

            Hooks.Add(new Hook(
                onEnterMethodInfo,
                OnActionEntered
            ));

            TypeEvents.Add(type, fsmActionHook);
        }

        fsmActionHook.HookEvent += action;
    }

    /// <summary>
    /// Register an FSM that we took over from another player. Objects that it made for the previous player, like the smoke
    /// out of the body of a boss, don't exist for it here. An action that needs one of them fails, and in the game that stops
    /// the FSM for good: the body never ended the boss fight. Such an action is skipped instead.
    /// </summary>
    /// <param name="fsm">The FSM that was taken over.</param>
    public static void AddTakenOver(HutongGames.PlayMaker.Fsm fsm) => TakenOver.Add(fsm);

    /// <summary>
    /// Callback method on the "OnEnter" method for a specific <see cref="FsmStateAction"/> class.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The instance on which it was called.</param>
    private static void OnActionEntered(Action<FsmStateAction> orig, FsmStateAction self) {
        try {
            orig(self);
        } catch (Exception e) when (self.Fsm != null && TakenOver.Contains(self.Fsm)) {
            Logger.Warn($"Skipping {self.GetType().Name} of FSM '{self.Fsm.Name}' on '{self.Fsm.GameObject?.name}', which was taken over: {e.Message}");
            self.Finish();
            return;
        }

        if (!TypeEvents.TryGetValue(self.GetType(), out var fsmActionHook)) {
            Logger.Warn("Hook was fired but no associated hook class was found");
            return;
        }

        // An error of ours must not stop the other actions of the state, which would leave the enemy stuck in it
        try {
            fsmActionHook.InvokeEvent(self);
        } catch (Exception e) {
            Logger.Error($"Could not handle action {self.GetType().Name} of FSM '{self.Fsm?.Name}' on '{self.Fsm?.GameObject?.name}':\n{e}");
        }
    }

    /// <summary>
    /// Fire the hook of an action as if it was entered, for an action that has something to send at a later moment.
    /// </summary>
    /// <param name="self">The FSM action instance.</param>
    public static void InvokeHook(FsmStateAction self) {
        if (TypeEvents.TryGetValue(self.GetType(), out var fsmActionHook)) {
            fsmActionHook.InvokeEvent(self);
        }
    }

    /// <summary>
    /// Callback method for when the scene changes, used to reset all hooks.
    /// </summary>
    private static void OnSceneChanged(Scene oldScene, Scene newScene) {
        TakenOver.Clear();
        ResetHooks();
    }

    /// <summary>
    /// Reset all hooks for the type events.
    /// </summary>
    private static void ResetHooks() {
        foreach (var actionHook in TypeEvents.Values) {
            actionHook.Clear();
        }
    }

    /// <summary>
    /// A wrapper class containing an event for all callbacks of a hook.
    /// </summary>
    private class FsmActionHook {
        /// <summary>
        /// Event for the callbacks on the hook.
        /// </summary>
        public event Action<FsmStateAction> HookEvent;

        /// <summary>
        /// Invokes all (if any) callbacks to this hook.
        /// </summary>
        /// <param name="fsmStateAction">The instance on which the hook triggered.</param>
        public void InvokeEvent(FsmStateAction fsmStateAction) {
            HookEvent?.Invoke(fsmStateAction);
        }

        /// <summary>
        /// Clear all subscriptions to the hook event.
        /// </summary>
        public void Clear() {
            HookEvent = null;
        }
    }
}
