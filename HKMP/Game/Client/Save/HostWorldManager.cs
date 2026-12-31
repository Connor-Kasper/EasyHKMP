// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Linq;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Server.Save;
using Hkmp.Util;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Handles playing in the world of a host. The host stores our character, so nothing is written to the save files of the
/// local player, and we continue where we last stood in that world.
/// </summary>
internal class HostWorldManager {
    private const string MenuScene = "Menu_Title";

    /// <summary>
    /// The layer mask of the terrain, and the distance below the stored position to look for it. These are the same as
    /// the game uses when it places the player.
    /// </summary>
    private const int TerrainMask = 1 << 8;
    private const float MaxGroundDistance = 10f;

    /// <summary>
    /// How far below the bottom of a room (rooms start at a height of zero) the player can be, and how long they can keep
    /// falling there, before they fell out of it.
    /// </summary>
    private const float FallOutDistance = 30f;
    private const float FallOutTime = 2f;

    /// <summary>
    /// Starts of the names of scenes that only work when entered in the normal way, such as dreams and arenas. Players
    /// that left there continue at their last bench.
    /// </summary>
    private static readonly string[] BenchOnlyScenes = [
        "Dream_", "GG_", "White_Palace", "Room_Colosseum", "Grimm_Nightmare", "Cinematic_", "Cutscene_"
    ];

    /// <summary>
    /// Where a Godseeker file starts after its intro.
    /// </summary>
    private static readonly PlayerLocation GodseekerStart = new() { Scene = "GG_Atrium", X = 14.64f, Y = 35.41f };

    /// <summary>
    /// The scene with the intro of a Godseeker file.
    /// </summary>
    private const string GodseekerIntroScene = "GG_Entrance_Cutscene";

    /// <summary>
    /// Whether the loaded game is the world of a host that we joined. Stays true after disconnecting until we are back in
    /// the menu, because the game can still save on the way there.
    /// </summary>
    private bool _inHostWorld;

    /// <summary>
    /// Where to start the next time instead of the last location, or null.
    /// </summary>
    public PlayerLocation FixedLocation { get; set; }

    /// <summary>
    /// The location to continue from while the game is being loaded, otherwise null.
    /// </summary>
    private PlayerLocation _spawnLocation;

    /// <summary>
    /// Whether the player was sent to their bench after falling out of a room, until they are there.
    /// </summary>
    private bool _isRescuing;

    /// <summary>
    /// Since when the player is falling below the room, or null.
    /// </summary>
    private float? _fallOutStart;

    public void Initialize() {
        ModHooks.HeroUpdateHook += OnHeroUpdate;
        On.GameManager.SaveGame_int_Action1 += OnSaveGame;
        On.HeroController.LocateSpawnPoint += OnLocateSpawnPoint;
        On.HeroController.Respawn += OnRespawn;
        ModHooks.GetPlayerStringHook += (name, value) =>
            _spawnLocation != null && name == "respawnScene" ? _spawnLocation.Scene : value;
        // Type 1 is a bench, which there is none of at our location
        ModHooks.GetPlayerIntHook += (name, value) => _spawnLocation != null && name == "respawnType" ? 0 : value;
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;
    }

    /// <summary>
    /// Prepare for entering the world of a host.
    /// </summary>
    /// <param name="location">The location to continue from, or null to start at the last bench.</param>
    public void Enter(PlayerLocation location) {
        _inHostWorld = true;
        _spawnLocation = null;
        location = FixedLocation ?? location;
        FixedLocation = null;

        // Until its first bench, a Godseeker file continues with its intro. That waits for a button, but nobody sees the picture
        // of player 2 in local co-op, so they would never get out of it
        var fallback = SecondCopy.IsOn && PlayerData.instance.respawnScene == GodseekerIntroScene ? GodseekerStart : null;

        if (location == null || string.IsNullOrEmpty(location.Scene)) {
            _spawnLocation = fallback;
            return;
        }

        if (SceneUtil.IsNonGameplayScene(location.Scene) || BenchOnlyScenes.Any(location.Scene.StartsWith)) {
            Logger.Info($"Last location was in {location.Scene}, continuing from the last bench instead");
            _spawnLocation = fallback;
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded(location.Scene)) {
            Logger.Warn($"Last location was in unknown scene {location.Scene}, continuing from the last bench instead");
            return;
        }

        _spawnLocation = location;
    }

    private void OnSceneChanged(Scene oldScene, Scene newScene) {
        if (newScene.name == MenuScene) {
            _inHostWorld = false;
            _spawnLocation = null;
            _isRescuing = false;
        }
    }

    /// <summary>
    /// Prevents that the world of the host is written over a save file of the local player.
    /// </summary>
    private void OnSaveGame(
        On.GameManager.orig_SaveGame_int_Action1 orig,
        global::GameManager self,
        int saveSlot,
        Action<bool> callback
    ) {
        if (!_inHostWorld) {
            orig(self, saveSlot, callback);
            return;
        }

        Logger.Info("Playing in the world of a host, not writing to a local save file");

        // The game also uses this to remember the state of the scene
        self.SaveLevelState();

        // And it adds the time played to the play time, which the screen after the ending shows
        WorldPlayTime.Add();

        if (callback != null) {
            MonoBehaviourUtil.Instance.StartCoroutine(InvokeNextFrame());
        }

        return;

        IEnumerator InvokeNextFrame() {
            yield return null;

            callback.Invoke(true);
        }
    }

    /// <summary>
    /// Places the player at their last location instead of the bench.
    /// </summary>
    private Transform OnLocateSpawnPoint(On.HeroController.orig_LocateSpawnPoint orig, HeroController self) {
        if (_spawnLocation == null) {
            return orig(self);
        }

        var position = new Vector2(_spawnLocation.X, _spawnLocation.Y);

        // Without ground below it, the game would put the player at the origin of the scene. Use the closest safe spot then
        if (!Physics2D.Raycast(position, Vector2.down, MaxGroundDistance, TerrainMask).collider) {
            var marker = Object.FindObjectsOfType<HazardRespawnMarker>()
                .OrderBy(m => ((Vector2) m.transform.position - position).sqrMagnitude)
                .FirstOrDefault();

            if (!marker) {
                Logger.Warn("No ground at the last location, and no other safe spot found");
                return orig(self);
            }

            Logger.Info("No ground at the last location, using the closest safe spot");
            position = marker.transform.position;
        }

        var spawnObject = new GameObject("HKMP Spawn Point");
        spawnObject.transform.position = position;

        // Otherwise, touching spikes before passing a safe spot would move the player to an unrelated position
        PlayerData.instance.SetHazardRespawn(position, true);

        return spawnObject.transform;
    }

    private IEnumerator OnRespawn(On.HeroController.orig_Respawn orig, HeroController self) {
        var respawn = orig(self);
        while (respawn.MoveNext()) {
            yield return respawn.Current;
        }

        // Only the first spawn is at the last location, dying should go to the bench
        _spawnLocation = null;
        _isRescuing = false;
    }

    /// <summary>
    /// A player that fell out of the bottom of a room (as a lift could make happen) falls forever. On their own file,
    /// quitting and continuing brings them to their bench. In the world of a host they would continue where they last
    /// stood, which can be in the same room, so send them to their bench now.
    /// </summary>
    private void OnHeroUpdate() {
        var hc = HeroController.instance;
        var gm = global::GameManager.instance;
        if (!_inHostWorld || _isRescuing || !hc || !gm || gm.gameState != GlobalEnums.GameState.PLAYING ||
            hc.cState.dead || hc.cState.transitioning || hc.cState.onGround || gm.RespawningHero ||
            hc.transform.position.y > -FallOutDistance ||
            SceneUtil.IsNonGameplayScene(gm.sceneName) || BenchOnlyScenes.Any(gm.sceneName.StartsWith)) {
            _fallOutStart = null;
            return;
        }

        _fallOutStart ??= Time.unscaledTime;
        if (Time.unscaledTime - _fallOutStart < FallOutTime) {
            return;
        }

        Logger.Warn($"Fell out of {gm.sceneName} at {hc.transform.position}, continuing from the last bench");
        _isRescuing = true;

        BenchReturn.Go();
    }
}
