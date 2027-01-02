// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Save;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// The end of a trial in the Colosseum of Fools. The next trial is locked until the last one counts as completed, which the
/// game only stores when the player takes the reward, or for the last trial when the script of the arena ends. That was only
/// one of the players: the reward was gone for the others, or never there if the player who simulates the arena had won the
/// trial before. Now the trial counts for everyone in the arena, and everyone gets the reward that they don't have yet.
/// </summary>
internal class TrialSync {
    /// <summary>
    /// What stores that a trial is completed, by its scene.
    /// </summary>
    private static readonly Dictionary<string, string> Trials = new() {
        ["Room_Colosseum_Bronze"] = "colosseumBronzeCompleted",
        ["Room_Colosseum_Silver"] = "colosseumSilverCompleted",
        [GoldScene] = "colosseumGoldCompleted"
    };

    /// <summary>
    /// The scene of the last trial, which only gives Geo.
    /// </summary>
    private const string GoldScene = "Room_Colosseum_Gold";

    private const string ManagerName = "Colosseum Manager";
    private const string RewardName = "Shiny Item";

    /// <summary>
    /// The state in which the arena waits until the player has taken the reward.
    /// </summary>
    private const string RewardState = "Give Shiny?";

    /// <summary>
    /// The states of the arena after the trial was won.
    /// </summary>
    private static readonly string[] WonStates = [RewardState, "Geo Given Pause", "Open Gates"];

    /// <summary>
    /// What controls the waves, and the number in it that counts the enemies.
    /// </summary>
    private const string WavesFsmName = "Battle Control";
    private const string EnemiesVariable = "Battle Enemies";

    /// <summary>
    /// The states of a cage that is about to let its enemy go.
    /// </summary>
    private static readonly string[] BusyCageStates = ["Spawn Pause", "Anim", "Spawn", "Pause", "Summon", "Summon Init"];

    /// <summary>
    /// How far from the middle of the arena an enemy can be.
    /// </summary>
    private const float ArenaReach = 50f;

    /// <summary>
    /// How many checks in a row nobody has to be there before a wave is over, about 8 seconds.
    /// </summary>
    private const int EmptyChecks = 16;

    /// <summary>
    /// The number of seconds between checks.
    /// </summary>
    private const float Interval = 0.5f;

    private readonly Action<RoomEvent> _send;
    private readonly EntityManager _entityManager;
    private readonly Func<bool> _areBossesShared;

    private float _nextTime;

    /// <summary>
    /// For how many checks in a row nobody was left in the wave, although it goes on.
    /// </summary>
    private int _emptyChecks;

    /// <summary>
    /// Whether the trial in this room was won.
    /// </summary>
    private bool _isWon;

    /// <summary>
    /// The number of checks since the reward was gone while the arena still waits for the player to take it.
    /// </summary>
    private int _waitingChecks;

    /// <summary>
    /// The script that ends the trial, if this player runs it.
    /// </summary>
    private PlayMakerFSM _arena;

    /// <summary>
    /// The reward that was shown to the local player because another player ended the trial.
    /// </summary>
    private GameObject _reward;

    /// <summary>
    /// Whether a reward was shown in this room, also if it is gone now.
    /// </summary>
    private bool _isRewardShown;

    public TrialSync(Action<RoomEvent> send, EntityManager entityManager, Func<bool> areBossesShared) {
        _send = send;
        _entityManager = entityManager;
        _areBossesShared = areBossesShared;
    }

    /// <summary>
    /// Whether an object is the reward of a trial. Each player has their own, so it does not follow that of another player.
    /// The arena turns it on for a moment when it starts, which would leave it there for players who only have a copy.
    /// </summary>
    public static bool IsReward(Transform part) =>
        part.name == RewardName && part.parent && part.parent.name.StartsWith(ManagerName);

    /// <summary>
    /// Whether a trial is in the scene with the given name.
    /// </summary>
    public static bool IsTrial(string scene) => scene != null && Trials.ContainsKey(scene);

    /// <summary>
    /// Get the scene of the trial with the given tag, or null if there is none.
    /// </summary>
    public static string FindTrial(int tag) => Trials.Keys.FirstOrDefault(scene => SceneTag.Get(scene) == tag);

    /// <summary>
    /// Forget the previous room.
    /// </summary>
    public void Clear() {
        _isWon = false;
        _waitingChecks = 0;
        _emptyChecks = 0;
        _nextTime = 0f;
        _arena = null;
        _reward = null;
        _isRewardShown = false;
    }

    /// <summary>
    /// Another player entered the room, such as one who died in the last wave and came back. They don't know that the trial
    /// was won.
    /// </summary>
    public void OnPlayerEnter() {
        if (_isWon && _areBossesShared.Invoke() && _entityManager.IsSceneHost) {
            SendWon(SceneUtil.GetCurrentSceneName());
        }
    }

    /// <summary>
    /// The player that simulates the arena says that the trial was won. It can still arrive from the room before.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        var scene = SceneUtil.GetCurrentSceneName();
        if (Trials.ContainsKey(scene) && EntityManager.IsForCurrentScene((ushort) roomEvent.Key, "End of a trial")) {
            OnWon(scene);

            // The gates can open soon
            _nextTime = 0f;
        }
    }

    public void Update() {
        if (Time.time < _nextTime) {
            return;
        }

        _nextTime = Time.time + Interval;

        if (!HeroController.SilentInstance) {
            return;
        }

        CompleteTaken();

        var scene = SceneUtil.GetCurrentSceneName();
        if (!Trials.TryGetValue(scene, out var completed)) {
            return;
        }

        // With own bosses, each player has their own trial, but the reward can still be shared
        var isShared = _areBossesShared.Invoke();
        if (isShared && !_entityManager.IsSceneHostDetermined) {
            return;
        }

        var arena = !isShared || _entityManager.IsSceneHost ? FindArena(scene) : null;
        if (isShared && !_isWon && arena && WonStates.Contains(arena.ActiveStateName)) {
            OnWon(scene);
            SendWon(scene);
        }

        var isCompleted = PlayerData.instance.GetBoolInternal(completed);
        if (isShared && _isWon && !isCompleted && !_isRewardShown) {
            ShowReward();
        }

        OpenArena(arena, isCompleted);

        if (isShared && arena) {
            CheckWave(arena);
        }
    }

    /// <summary>
    /// The arena counts the enemies that are left in a wave. If one dies just when the player who simulates the arena
    /// leaves, the next one does not hear about it anymore, and the wave would never end. So if the cages are empty and no
    /// enemy has been there for a while, the wave is over.
    /// </summary>
    private void CheckWave(PlayMakerFSM arena) {
        var control = arena.GetComponents<PlayMakerFSM>().FirstOrDefault(fsm => fsm.FsmName == WavesFsmName);
        var enemies = control ? control.FsmVariables.FindFsmInt(EnemiesVariable) : null;
        if (enemies == null || enemies.Value <= 0 || !control.ActiveStateName.StartsWith("Wave") || IsAnyoneLeft(arena, control.ActiveStateName)) {
            _emptyChecks = 0;
            return;
        }

        _emptyChecks++;
        if (_emptyChecks > EmptyChecks) {
            _emptyChecks = 0;
            Logger.Info($"Nobody is left in {control.ActiveStateName}, but {enemies.Value} were counted, so it is over");
            enemies.Value = 0;
        }
    }

    /// <summary>
    /// Whether an enemy still waits for its own wave. The mages are not in cages, but in the arena from the start, unseen.
    /// </summary>
    private static bool IsOfOtherWave(Transform enemy, PlayMakerFSM arena, string wave) {
        for (var part = enemy.parent; part && part != arena.transform; part = part.parent) {
            if (part.name.StartsWith("Wave ")) {
                return part.name != wave && !wave.StartsWith(part.name + " ");
            }
        }

        return false;
    }

    private static bool IsAnyoneLeft(PlayMakerFSM arena, string wave) =>
        Object.FindObjectsOfType<HealthManager>().Any(enemy => !enemy.isDead && enemy.hp > 0 &&
            // The beast of the God Tamer waits far away from the arena
            Mathf.Abs(enemy.transform.position.x - arena.transform.position.x) < ArenaReach &&
            !IsOfOtherWave(enemy.transform, arena, wave)) ||
        Object.FindObjectsOfType<PlayMakerFSM>().Any(fsm =>
            fsm.name.StartsWith("Grub Mimic") ||
            fsm.FsmName == "Spawn" && fsm.transform.IsChildOf(arena.transform) &&
            BusyCageStates.Contains(fsm.ActiveStateName));

    private void SendWon(string scene) =>
        _send.Invoke(new RoomEvent { Type = RoomEventType.TrialWon, Key = SceneTag.Get(scene) });

    private void OnWon(string scene) {
        if (_isWon) {
            return;
        }

        _isWon = true;
        Logger.Info($"The trial in {scene} was won");

        Achievements.AwardTrial(Trials[scene]);
        if (scene == GoldScene) {
            PlayerData.instance.SetBoolInternal(Trials[scene], true);
        }
    }

    /// <summary>
    /// A trial counts as completed if its reward is taken, also if another player took it for everyone. This also repairs
    /// worlds from before. Who was there when the trial was won already has the achievement for it, the others don't get it.
    /// </summary>
    private static void CompleteTaken() {
        foreach (var pair in Trials) {
            if (pair.Key == GoldScene || PlayerData.instance.GetBoolInternal(pair.Value)) {
                continue;
            }

            var reward = SceneData.instance.FindMyState(new PersistentBoolData { id = RewardName, sceneName = pair.Key });
            if (reward is { activated: true }) {
                Logger.Info($"The reward of {pair.Key} is taken, so the trial is completed");
                Achievements.Skip(pair.Value);
                PlayerData.instance.SetBoolInternal(pair.Value, true);
            }
        }
    }

    /// <summary>
    /// Show the reward to the local player. It is taken out of the copy of the arena, which is turned off if this player
    /// takes over the arena, because the player could not move anymore if that happened while they take it.
    /// </summary>
    private void ShowReward() {
        var manager = _entityManager.Find(EntityType.ColosseumManager);
        var arena = _entityManager.IsSceneHost ? manager?.Object.Host : manager?.Object.Client;
        var part = arena && arena.activeInHierarchy ? arena.transform.Find(RewardName) : null;

        // The player who simulates the arena gets it from there, if they don't have it yet
        if (!part || part.gameObject.activeSelf) {
            return;
        }

        var reward = part.gameObject;
        _isRewardShown = true;
        if (reward.GetComponents<PlayMakerFSM>().Any(fsm => fsm.FsmVariables.FindFsmBool("Activated")?.Value == true)) {
            return;
        }

        Logger.Info("Showing the reward of the trial");
        _reward = reward;
        reward.transform.SetParent(null, true);
        reward.SetActive(true);
    }

    /// <summary>
    /// The arena opens when the player who simulates it took its reward. Nothing tells it if another player took it for
    /// everyone, or if this player took over the arena after they got a reward.
    /// </summary>
    private void OpenArena(PlayMakerFSM arena, bool isCompleted) {
        if (!arena || arena.ActiveStateName != RewardState) {
            _waitingChecks = 0;
            return;
        }

        var part = arena.transform.Find(RewardName);
        var isThere = part && part.gameObject.activeInHierarchy;
        if (isThere && _isRewardShown && _reward && _reward.activeInHierarchy) {
            // They already have one in front of them
            part.gameObject.SetActive(false);
        }

        if (isThere || _reward && _reward.activeInHierarchy || !isCompleted) {
            _waitingChecks = 0;
            return;
        }

        _waitingChecks++;
        if (_waitingChecks > 3) {
            _waitingChecks = 0;
            Logger.Info("The reward of the trial is taken, opening the arena");
            arena.SendEvent("SHINY PICKED UP");
        }
    }

    private PlayMakerFSM FindArena(string scene) {
        if (!_arena) {
            _arena = Object.FindObjectsOfType<PlayMakerFSM>().FirstOrDefault(fsm =>
                fsm.FsmName == "Geo Pool" && fsm.gameObject.scene.name == scene &&
                !Entity.Entity.IsClientObject(fsm.gameObject));
        }

        return _arena;
    }
}
