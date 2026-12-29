// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Reflection;
using GlobalEnums;
using Hkmp.Api.Client;
using Hkmp.Game.LocalCoop;
using Hkmp.Networking.Client;
using Modding;
using UnityEngine;

namespace Hkmp.Game.Client;

/// <summary>
/// Handles pause related things to prevent player being invincible in pause menu while connected to a server.
/// </summary>
internal class PauseManager : IPauseManager {
    /// <summary>
    /// The net client instance.
    /// </summary>
    private readonly NetClient _netClient;
    
    /// <inheritdoc />
    public event Action<float> SetTimeScaleEvent;

    public PauseManager(NetClient netClient) {
        _netClient = netClient;
    }

    /// <summary>
    /// Registers the required method hooks.
    /// </summary>
    public void RegisterHooks() {
        On.InputHandler.Update += InputHandlerOnUpdate;
        On.UIManager.TogglePauseGame += UIManagerOnTogglePauseGame;

        On.HeroController.Pause += HeroControllerOnPause;
#if GAME_12620
        On.TransitionPoint.TryDoTransition += TransitionPointOnTryDoTransition;
#else
        On.TransitionPoint.OnTriggerEnter2D += TransitionPointOnTryDoTransition;
#endif
        On.HeroController.DieFromHazard += HeroControllerOnDieFromHazard;
#if GAME_12620
        On.GameManager.SetIsInventoryOpen += GameManagerOnSetIsInventoryOpen;
        On.DisplayFrozenCamera.Freeze += DisplayFrozenCameraOnFreeze;
        On.HeroController.CanOpenInventory += HeroControllerOnCanOpenInventory;
#endif

        ModHooks.BeforePlayerDeadHook += OnDeath;
    }

    /// <summary>
    /// Deregisters the required method hooks.
    /// </summary>
    public void DeregisterHooks() {
        On.InputHandler.Update -= InputHandlerOnUpdate;
        On.UIManager.TogglePauseGame -= UIManagerOnTogglePauseGame;

        On.HeroController.Pause -= HeroControllerOnPause;
#if GAME_12620
        On.TransitionPoint.TryDoTransition -= TransitionPointOnTryDoTransition;
#else
        On.TransitionPoint.OnTriggerEnter2D -= TransitionPointOnTryDoTransition;
#endif
        On.HeroController.DieFromHazard -= HeroControllerOnDieFromHazard;
#if GAME_12620
        On.GameManager.SetIsInventoryOpen -= GameManagerOnSetIsInventoryOpen;
        On.DisplayFrozenCamera.Freeze -= DisplayFrozenCameraOnFreeze;
        On.HeroController.CanOpenInventory -= HeroControllerOnCanOpenInventory;
#endif

        ModHooks.BeforePlayerDeadHook -= OnDeath;
    }

    /// <summary>
    /// Callback method for the UIManager#TogglePauseGame method.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The UIManager instance.</param>
    private void UIManagerOnTogglePauseGame(On.UIManager.orig_TogglePauseGame orig, UIManager self) {
        if (!_netClient.IsConnected) {
            orig(self);
            return;
        }

        // First evaluate whether the original method would have started the coroutine:
        // GameManager#PauseGameToggleByMenu
        var setTimeScale = !ReflectionHelper.GetField<UIManager, bool>(self, "ignoreUnpause");

        // Now we execute the original method, which will potentially set the timescale to 0f
        orig(self);

        // If we evaluated that the coroutine was started, we can now reset the timescale back to 1 again
        // In local co-op both copies of the game are paused, if nobody else plays with them
        if (setTimeScale && CoopHost.Current is not { IsAlone: true }) {
            SetTimeScale(1f);
        }
    }

#if GAME_12620
    /// <summary>
    /// Callback method for the GameManager#SetIsInventoryOpen method.
    /// Since game version 1.5.12620 opening the inventory (and the map in it) pauses the game: time scale 0 and the
    /// paused sound. While connected the world has to keep going, like in the pause menu, otherwise the enemies of
    /// this player stop (also for the others if this player is the scene host) and this player can't be hit.
    /// Closing still runs the original method, which sets everything back to normal. If the player disconnects while
    /// the inventory is open, the world keeps running until the inventory is closed.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The GameManager instance.</param>
    /// <param name="isOpen">Whether the inventory opens.</param>
    private void GameManagerOnSetIsInventoryOpen(
        On.GameManager.orig_SetIsInventoryOpen orig,
        global::GameManager self,
        bool isOpen
    ) {
        if (isOpen && _netClient.IsConnected) {
            // The inventory takes control right after this with RelinquishControlNotVelocity, which keeps the speed
            // (harmless while time stands still). With time running the hero would slide on behind the menu, so stop
            // the hero like the inventory of earlier game versions did (RelinquishControl -> ResetMotion).
            var hero = HeroController.instance;
            if (hero != null && !hero.controlReqlinquished) {
                ReflectionHelper.CallMethod(hero, "ResetMotion");
            }

            return;
        }

        orig(self, isOpen);
    }

    /// <summary>
    /// Callback method for the DisplayFrozenCamera#Freeze method.
    /// When the inventory opens, the game stops drawing the world and shows a blurred picture of the screen instead.
    /// While connected the world keeps going, so it is still drawn behind the inventory.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The DisplayFrozenCamera instance.</param>
    private void DisplayFrozenCameraOnFreeze(On.DisplayFrozenCamera.orig_Freeze orig, DisplayFrozenCamera self) {
        if (_netClient.IsConnected && Hkmp.Ui.Chat.ChatBox.IsInventoryOpen()) {
            return;
        }

        orig(self);
    }

    /// <summary>
    /// Callback method for the HeroController#CanOpenInventory method.
    /// Since game version 1.5.12620 the inventory can also be opened in the air, because it pauses the game. While
    /// connected time keeps running, so the hero would fall without control behind the menu. Like in earlier game
    /// versions the inventory then only opens when the hero is on the ground (not in the air or on a wall).
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The HeroController instance.</param>
    /// <returns>Whether the inventory can be opened.</returns>
    private bool HeroControllerOnCanOpenInventory(
        On.HeroController.orig_CanOpenInventory orig,
        HeroController self
    ) {
        if (!orig(self)) {
            return false;
        }

        // As in 1.5.78: not in the air and not on a wall, unless sitting on a bench
        return !_netClient.IsConnected ||
               self.cState.onGround && self.hero_state != ActorStates.airborne ||
               PlayerData.instance.GetBool("atBench");
    }
#endif

    /// <summary>
    /// Callback method for the InputHandler#Update method.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The InputHandler instance.</param>
    private void InputHandlerOnUpdate(On.InputHandler.orig_Update orig, InputHandler self) {
        if (!_netClient.IsConnected) {
            orig(self);
            return;
        }

        // First evaluate whether the original method would have started the coroutine:
        // GameManager#PauseGameToggleByMenu
        var setTimeScale = false;

        if (self.acceptingInput &&
            self.inputActions.pause.WasPressed &&
            self.pauseAllowed &&
            !PlayerData.instance.GetBool(nameof(PlayerData.disablePause))) {
            var state = global::GameManager.instance.gameState;
            if (state == GameState.PLAYING || state == GameState.PAUSED) {
                setTimeScale = true;
            }
        }

        // Now we execute the original method, which will potentially set the timescale to 0f
        orig(self);

        // If we evaluated that the coroutine was started, we can now reset the timescale back to 1 again
        // In local co-op both copies of the game are paused, if nobody else plays with them
        if (setTimeScale && CoopHost.Current is not { IsAlone: true }) {
            SetTimeScale(1f);
        }
    }

    /// <summary>
    /// Callback method for when the player dies.
    /// If we are paused while the player dies, the game enters a state where the cursor is visible
    /// while not in the pause menu, but not being able to give any input apart from opening the pause menu.
    /// Therefore, we unpause immediately before dying to prevent this.
    /// </summary>
    private void OnDeath() {
        ImmediateUnpauseIfPaused();
    }

    /// <summary>
    /// Callback method for the HeroController#DieFromHazard method.
    /// If we have a hazard respawn while in the pause menu it soft-locks the menu, so we unpause it first.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The HeroController instance.</param>
    /// <param name="hazardType">The type of hazard the player dies from.</param>
    /// <param name="angle">The angle of entering the hazard.</param>
    /// <returns>An enumerator for the coroutine.</returns>
    private IEnumerator HeroControllerOnDieFromHazard(On.HeroController.orig_DieFromHazard orig,
        HeroController self, HazardType hazardType, float angle) {
        ImmediateUnpauseIfPaused();

        return orig(self, hazardType, angle);
    }

    /// <summary>
    /// Callback method for the TransitionPoint#OnTriggerEnter2D method, or since game version 1.5.12620 TryDoTransition, which the
    /// game uses for entering an exit and for standing in it.
    /// If we go through a transition while being paused, we can only let the transition occur if we
    /// unpause first and then let the original method continue.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The TransitionPoint instance.</param>
    /// <param name="obj">The collider that enters the trigger.</param>
    private void TransitionPointOnTryDoTransition(
#if GAME_12620
        On.TransitionPoint.orig_TryDoTransition orig,
#else
        On.TransitionPoint.orig_OnTriggerEnter2D orig,
#endif
        TransitionPoint self,
        Collider2D obj
    ) {
        // Skip this if the transition point is a door, since it isn't a enter-and-teleport transition,
        // but requires input to transition, so it can't happen in the pause menu
        if (!self.isADoor) {
            ImmediateUnpauseIfPaused();
        }

        // Execute original method
        orig(self, obj);
    }

    /// <summary>
    /// Callback method for the HeroController#OnPause method.
    /// If we don't reset the input of the hero when pausing, we might continue sliding across the floor
    /// due to the timescale not being set to 0.
    /// </summary>
    /// <param name="orig">The original method.</param>
    /// <param name="self">The HeroController instance.</param>
    private void HeroControllerOnPause(On.HeroController.orig_Pause orig, HeroController self) {
        if (!_netClient.IsConnected) {
            orig(self);
            return;
        }

        // We simply call the private ResetInput method to prevent the knight from continuing movement
        // while the game is paused
        typeof(HeroController).InvokeMember(
            "ResetInput",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.InvokeMethod,
            null,
            HeroController.instance,
            null
        );
    }

    /// <summary>
    /// Unpauses the game immediately if it was paused.
    /// </summary>
    private static void ImmediateUnpauseIfPaused() {
        if (UIManager.instance != null) {
            if (UIManager.instance.uiState.Equals(UIState.PAUSED)) {
                var gm = global::GameManager.instance;

                ReflectionHelper.GetField<global::GameManager, GameCameras>(gm, "gameCams").ResumeCameraShake();
                gm.inputHandler.PreventPause();
                gm.actorSnapshotUnpaused.TransitionTo(0f);
                gm.isPaused = false;
                gm.ui.AudioGoToGameplay(0.2f);
                gm.ui.SetState(UIState.PLAYING);
                gm.SetState(GameState.PLAYING);
                if (HeroController.instance != null) {
                    HeroController.instance.UnPause();
                }

                MenuButtonList.ClearAllLastSelected();
                gm.inputHandler.AllowPause();
            }
        }
    }

    /// <summary>
    /// Sets the time scale similarly to the method GameManager#SetTimeScale.
    /// </summary>
    /// <param name="timeScale">The new time scale.</param>
    public void SetTimeScale(float timeScale) {
        timeScale = timeScale > 0.00999999977648258 ? timeScale : 0.0f;
        TimeController.GenericTimeScale = timeScale;
        SetTimeScaleEvent?.Invoke(timeScale);
    }
}
