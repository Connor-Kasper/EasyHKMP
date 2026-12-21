// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Animation;
using Hkmp.Game.Settings;
using Hkmp.Menu;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui;
using Hkmp.Util;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client;

/// <summary>
/// Shows emotes above the heads of players, and the wheel to choose one while the key is held.
/// </summary>
internal class EmoteManager {
    /// <summary>
    /// The time in seconds between two own emotes.
    /// </summary>
    private const float Cooldown = 0.6f;

    private readonly NetClient _netClient;
    private readonly ServerSettings _serverSettings;
    private readonly ModSettings _modSettings;
    private readonly Dictionary<ushort, ClientPlayerData> _playerData;
    private readonly AnimationManager _animationManager;
    private readonly Func<bool> _isBlocked;

    /// <summary>
    /// The emotes on the screen, by the object of the player.
    /// </summary>
    private readonly Dictionary<GameObject, Bubble> _bubbles = new();

    /// <summary>
    /// The other players who act out an emote.
    /// </summary>
    private readonly List<EmotePose> _poses = [];

    /// <summary>
    /// What our own player acts out, or null.
    /// </summary>
    private EmotePose _ownPose;

    private float _lastTime = float.MinValue;

    /// <summary>
    /// Whether an emote was chosen with a number, so the key has to be released before the wheel opens again.
    /// </summary>
    private bool _isDone;

    public EmoteManager(
        NetClient netClient,
        ServerSettings serverSettings,
        ModSettings modSettings,
        Dictionary<ushort, ClientPlayerData> playerData,
        AnimationManager animationManager,
        Func<bool> isBlocked
    ) {
        _netClient = netClient;
        _serverSettings = serverSettings;
        _modSettings = modSettings;
        _playerData = playerData;
        _animationManager = animationManager;
        _isBlocked = isBlocked;
    }

    private Keybinds Keys => _modSettings.Keybinds;

    /// <summary>
    /// Register the hooks.
    /// </summary>
    public void RegisterHooks() => MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;

        UiManager.EmoteWheel?.Close();
        foreach (var bubble in _bubbles.Values) {
            bubble.Destroy();
        }

        _bubbles.Clear();
        _poses.Clear();
        StopOwnPose();
    }

    /// <summary>
    /// Callback method for when another player shows an emote.
    /// </summary>
    public void OnEmote(PlayerEmote emote) {
        if (_serverSettings.AllowEmotes && _modSettings.ShowEmotes &&
            _playerData.TryGetValue(emote.Id, out var player) && player.IsInLocalScene && player.PlayerContainer) {
            Show(player.PlayerContainer, emote.Emote, _serverSettings.ShowHealth);

            if (emote.HasPose && EmotePose.Start(player.PlayerObject, emote.Emote) is { } pose) {
                _poses.Add(pose);
            }
        }
    }

    private void OnUpdate() {
        foreach (var pair in _bubbles.ToList()) {
            if (!pair.Value.Update()) {
                _bubbles.Remove(pair.Key);
            }
        }

        // Every other animation that a player sends ends the pose
        _poses.RemoveAll(pose => {
            if (pose.Update()) {
                return false;
            }

            pose.Stop();
            return true;
        });

        if (_ownPose != null && !(CanPose(true) && _ownPose.Update())) {
            StopOwnPose();
        }

        if (_serverSettings.AllowEmotes) {
            UpdateWheel();
        } else {
            UiManager.EmoteWheel.Close();
        }
    }

    /// <summary>
    /// Open the wheel while the key is held, and show the chosen emote when it is released.
    /// </summary>
    private void UpdateWheel() {
        var wheel = UiManager.EmoteWheel;
        var isHeld = Keys.OpenEmotes.IsPressed || Keys.OpenEmotesController.IsPressed;

        if (!isHeld) {
            _isDone = false;
        }

        if (!wheel.IsOpen && !isHeld) {
            return;
        }

        if (!((Ui.Chat.ChatBox) UiManager.InternalChatBox).CanUseKeys || _isBlocked.Invoke()) {
            wheel.Close();
            return;
        }

        if (!wheel.IsOpen) {
            if (!_isDone) {
                wheel.Open();
            }

            return;
        }

        var emote = wheel.Update(out var isFinal);
        if (isHeld && !isFinal) {
            return;
        }

        _isDone = isHeld;
        wheel.Close();
        if (emote.HasValue) {
            ShowOwn(emote.Value);
        }
    }

    /// <summary>
    /// Show an emote of our own player, also to the others.
    /// </summary>
    public void ShowOwn(Emote emote) {
        var hero = HeroController.SilentInstance;
        if (!hero || !_serverSettings.AllowEmotes || Time.unscaledTime - _lastTime < Cooldown) {
            return;
        }

        _lastTime = Time.unscaledTime;
        Show(hero.gameObject, emote, false);

        StopOwnPose();
        if (CanPose(false)) {
            hero.StopAnimationControl();
            _animationManager.IsPosing = true;
            _ownPose = EmotePose.Start(hero.gameObject, emote);
            if (_ownPose == null) {
                _animationManager.IsPosing = false;
                hero.StartAnimationControl();
            }
        }

        _netClient.UpdateManager.AddPlayerEmote(new PlayerEmote { Emote = emote, HasPose = _ownPose != null });
    }

    /// <summary>
    /// Whether our own player stands still and does nothing, so that the game does not need its animations.
    /// </summary>
    /// <param name="isPosing">Whether the player acts out an emote already, which every key ends.</param>
    private static bool CanPose(bool isPosing) {
        var hero = HeroController.SilentInstance;
        if (!hero || global::GameManager.instance.gameState != GameState.PLAYING || hero.controlReqlinquished ||
            !hero.acceptingInput || hero.hero_state != ActorStates.idle || !hero.cState.onGround ||
            hero.cState.recoiling || hero.cState.attacking || hero.cState.dashing || hero.cState.focusing ||
            hero.cState.dead || hero.cState.hazardDeath || hero.cState.transitioning || hero.cState.nailCharging) {
            return false;
        }

        if (!isPosing) {
            return true;
        }

        var actions = InputHandler.Instance.inputActions;
        return actions.moveVector.Vector.magnitude < 0.3f && !actions.jump.IsPressed && !actions.attack.IsPressed &&
               !actions.dash.IsPressed && !actions.cast.IsPressed && !actions.quickCast.IsPressed &&
               !actions.superDash.IsPressed && !actions.dreamNail.IsPressed && !actions.quickMap.IsPressed;
    }

    /// <summary>
    /// Give the animations of our own player back to the game.
    /// </summary>
    private void StopOwnPose() {
        if (_ownPose == null) {
            return;
        }

        _ownPose = null;
        _animationManager.IsPosing = false;

        // If something else took control of the player, it also gives the animations back
        var hero = HeroController.SilentInstance;
        if (hero && !hero.controlReqlinquished) {
            hero.StartAnimationControl();
        }
    }

    private void Show(GameObject player, Emote emote, bool hasHealth) {
        var picture = EmoteWheel.GetPicture(emote);
        if (!picture) {
            return;
        }

        if (_bubbles.TryGetValue(player, out var old)) {
            old.Destroy();
        }

        // Above the name, and above the masks if those are shown
        _bubbles[player] = new Bubble(player, picture, hasHealth ? 3f : 2.3f);
    }

    /// <summary>
    /// One emote above a player. It pops up, stays a while and fades.
    /// </summary>
    private class Bubble {
        private const float StayTime = 3f;
        private const float FadeTime = 0.4f;
        private const float PopTime = 0.28f;

        private readonly GameObject _object;
        private readonly GameObject _pop;
        private readonly SpriteRenderer _picture;
        private float _time;

        public Bubble(GameObject player, Sprite picture, float height) {
            _object = new GameObject("Emote");
            _object.transform.position = player.transform.position + new Vector3(0f, height, -0.002f);
            _object.transform.SetParent(player.transform);
            // Players turn around by being mirrored
            _object.AddComponent<KeepWorldScalePositive>();

            _pop = new GameObject("Picture");
            _pop.transform.SetParent(_object.transform, false);
            _picture = _pop.AddComponent<SpriteRenderer>();
            _picture.sprite = picture;

            Update();
        }

        public bool Update() {
            if (!_object) {
                return false;
            }

            _time += Time.deltaTime;
            if (_time > StayTime + FadeTime) {
                Destroy();
                return false;
            }

            // A little too large at first, then back to the normal size
            var pop = Mathf.Clamp01(_time / PopTime) - 1f;
            var size = 1f + 2.7f * pop * pop * pop + 1.7f * pop * pop;
            _pop.transform.localScale = new Vector3(size, size, 1f);
            _pop.transform.localPosition = new Vector3(0f, Mathf.Sin(_time * 3f) * 0.05f, 0f);
            _picture.color = new Color(1f, 1f, 1f, Mathf.Clamp01((StayTime + FadeTime - _time) / FadeTime));

            return true;
        }

        public void Destroy() {
            if (_object) {
                // It is only gone at the end of the frame. A new emote of this frame has the same name, and the head labels
                // find the first child with that name
                _object.name = "Old Emote";
                Object.Destroy(_object);
            }
        }
    }
}
