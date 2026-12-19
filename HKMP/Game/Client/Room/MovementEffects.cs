// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using Hkmp.Networking.Packet.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Shows the dust, grass and water that other players kick up when they jump and land.
/// </summary>
internal class MovementEffects {
    private const int Jump = 0;
    private const int SoftLanding = 1;
    private const int HardLanding = 2;

    /// <summary>
    /// Sends an event to the other players in the room.
    /// </summary>
    private readonly Action<RoomEvent> _send;

    /// <summary>
    /// Get the object of another player in the room.
    /// </summary>
    private readonly Func<ushort, GameObject> _getPlayerObject;

    /// <summary>
    /// The player whose effect is being made and something that moves as fast as that player, or null for our own effects.
    /// </summary>
    private GameObject _effectPlayer;
    private Rigidbody2D _effectBody;

    public MovementEffects(Action<RoomEvent> send, Func<ushort, GameObject> getPlayerObject) {
        _send = send;
        _getPlayerObject = getPlayerObject;
    }

    public void RegisterHooks() {
        On.HeroController.HeroJump += OnJump;
        On.HeroController.BackOnGround += OnBackOnGround;
        On.HeroController.DoHardLanding += OnHardLanding;
        On.JumpEffects.GetHero += OnGetHero;
    }

    public void DeregisterHooks() {
        On.HeroController.HeroJump -= OnJump;
        On.HeroController.BackOnGround -= OnBackOnGround;
        On.HeroController.DoHardLanding -= OnHardLanding;
        On.JumpEffects.GetHero -= OnGetHero;
    }

    private void OnJump(On.HeroController.orig_HeroJump orig, HeroController self) {
        orig(self);
        Send(Jump);
    }

    private void OnBackOnGround(On.HeroController.orig_BackOnGround orig, HeroController self) {
        // The same conditions as the game uses for its own effect
        var isSoftLanding = RoomObjects.Get<int>(self, "landingBufferSteps") <= 0 && !self.cState.onGround &&
                            !RoomObjects.Get<bool>(self, "hardLanded") && !self.cState.superDashing;

        orig(self);

        if (isSoftLanding) {
            Send(SoftLanding);
        }
    }

    private void OnHardLanding(On.HeroController.orig_DoHardLanding orig, HeroController self) {
        orig(self);
        Send(HardLanding);
    }

    /// <summary>
    /// The effects of a jump look up the local player, for example for where drops of water come from.
    /// </summary>
    private void OnGetHero(On.JumpEffects.orig_GetHero orig, JumpEffects self) {
        orig(self);

        if (_effectPlayer) {
            RoomObjects.Set(self, "heroObject", _effectPlayer);
            RoomObjects.Set(self, "heroRigidBody", _effectBody);
        }
    }

    /// <summary>
    /// Tell the others about an effect, with the kind of ground, because that decides what it looks like.
    /// </summary>
    private void Send(int effect) {
        var position = HeroController.instance.transform.position;

        _send.Invoke(new RoomEvent {
            Type = RoomEventType.Effect,
            Key = effect,
            Values = [
                position.x,
                position.y,
                PlayerData.instance.GetInt(nameof(PlayerData.environmentType)),
                HeroController.instance.GetComponent<Rigidbody2D>().velocity.x
            ]
        });
    }

    /// <summary>
    /// Show the effect of another player.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        var hero = HeroController.instance;
        var values = roomEvent.Values;
        if (!hero || values.Length < 4) {
            return;
        }

        var prefab = roomEvent.Key switch {
            Jump => hero.jumpEffectPrefab,
            SoftLanding => hero.softLandingEffectPrefab,
            HardLanding => hero.hardLandingEffectPrefab,
            _ => null
        };
        var playerObject = _getPlayerObject.Invoke(roomEvent.PlayerId);
        if (!prefab || !playerObject) {
            return;
        }

        var position = new Vector3(values[0], values[1], hero.transform.position.z);

        var cameras = GameCameras.instance;
        var shakeFsm = cameras.cameraShakeFSM;
        var playerData = PlayerData.instance;
        var environment = playerData.GetInt(nameof(PlayerData.environmentType));

        GameObject noShake = null;
        GameObject effect;

        _effectPlayer = playerObject;
        _effectBody = new GameObject("HKMP Effect Body").AddComponent<Rigidbody2D>();
        _effectBody.gravityScale = 0f;
        _effectBody.velocity = new Vector2(values[3], 0f);

        try {
            playerData.SetIntInternal(nameof(PlayerData.environmentType), (int) values[2]);

            if (roomEvent.Key == HardLanding) {
                // The screen should only shake for the player that lands
                noShake = new GameObject("HKMP No Shake");
                cameras.cameraShakeFSM = noShake.AddComponent<PlayMakerFSM>();
            }

            effect = prefab.Spawn(position);
        } finally {
            playerData.SetIntInternal(nameof(PlayerData.environmentType), environment);
            cameras.cameraShakeFSM = shakeFsm;

            Object.Destroy(_effectBody.gameObject);
            _effectPlayer = null;
            _effectBody = null;

            if (noShake) {
                Object.Destroy(noShake);
            }
        }

        // It can't see when another player starts to fall
        var jumpEffects = effect.GetComponent<JumpEffects>();
        if (jumpEffects) {
            RoomObjects.Set(jumpEffects, "checkForFall", false);
        }
    }
}
