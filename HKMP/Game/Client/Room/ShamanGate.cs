// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Linq;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Lets the Snail Shaman open the gate of the Ancestral Mound for a player who was not there when the Elder Baldur died. The
/// game only moves the Shaman to the gate at that moment and only for a player who has talked to him and has the spell.
/// Otherwise the Elder Baldur is gone, the Shaman never comes and the gate stays closed.
/// </summary>
internal class ShamanGate {
    private const string SceneName = "Crossroads_ShamanTemple";

    /// <summary>
    /// The name of the Elder Baldur, as an object and in the save file.
    /// </summary>
    private const string BlockerName = "Blocker";

    /// <summary>
    /// The event with which the game moves the Shaman to the gate.
    /// </summary>
    private const string UpdateEvent = "UPDATE SHAMAN";

    /// <summary>
    /// The last value of 'shaman' before the Elder Baldur dies, and the two that the game chooses from at its death.
    /// </summary>
    private const int SpellTaken = 3;
    private const int BlockerKilled1 = 4;
    private const int BlockerKilled2 = 5;

    private const float CheckInterval = 1f;

    /// <summary>
    /// How long to wait after the Elder Baldur is gone, so that the game can do it by itself.
    /// </summary>
    private const float WaitTime = 5f;

    private bool _isInRoom;
    private float _nextCheck;
    private float _waitUntil;

    /// <summary>
    /// The local player entered a room.
    /// </summary>
    public void OnEnterRoom(string scene) {
        _isInRoom = scene == SceneName;
        _nextCheck = 0f;
        _waitUntil = 0f;
    }

    /// <summary>
    /// Forget the room when we disconnect.
    /// </summary>
    public void Clear() {
        _isInRoom = false;
    }

    /// <summary>
    /// Move the Shaman to the gate if he should be there.
    /// </summary>
    public void Update() {
        if (!_isInRoom || Time.time < _nextCheck) {
            return;
        }

        _nextCheck = Time.time + CheckInterval;

        var playerData = PlayerData.instance;
        var hero = HeroController.instance;
        if (playerData == null || !hero || playerData.fireballLevel < 1 || playerData.shaman > SpellTaken || !IsBlockerGone()) {
            _waitUntil = 0f;
            return;
        }

        // Not in the middle of a talk or while the spell is being picked up
        if (!hero.CanInput()) {
            _waitUntil = 0f;
            return;
        }

        if (_waitUntil <= 0f) {
            _waitUntil = Time.time + WaitTime;
            return;
        }

        if (Time.time < _waitUntil) {
            return;
        }

        Logger.Info($"The Elder Baldur is gone, but the Shaman did not come (state {playerData.shaman}), moving him to the gate");
        playerData.SetInt("shaman", playerData.shaman == SpellTaken ? BlockerKilled1 : BlockerKilled2);
        PlayMakerFSM.BroadcastEvent(UpdateEvent);
    }

    /// <summary>
    /// Whether the Elder Baldur is dead for the local player.
    /// </summary>
    private static bool IsBlockerGone() {
        // When someone else killed it, the object is still there but switched off
        var blockers = Resources.FindObjectsOfTypeAll<HealthManager>()
            .Where(manager => manager.gameObject.scene.name == SceneName && manager.name.StartsWith(BlockerName))
            .ToList();
        if (blockers.Count > 0) {
            return blockers.Any(IsDead) && blockers.All(manager => IsDead(manager) || !manager.gameObject.activeInHierarchy);
        }

        var state = SceneData.instance.FindMyState(new PersistentBoolData { id = BlockerName, sceneName = SceneName });
        return state != null && state.activated;
    }

    private static bool IsDead(HealthManager manager) => manager.isDead || manager.hp <= 0;
}
