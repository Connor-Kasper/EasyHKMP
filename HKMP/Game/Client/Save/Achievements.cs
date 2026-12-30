// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Gives players the achievements for what another player does in the shared world. The game hands most of them out where
/// something happens, such as at the body of a boss, which only runs for one of the players. Everyone else only got them
/// after loading a save file on their own, because the game also checks the progress then. This does the same check, but only
/// for progress that is made while playing together, so joining a finished world does not unlock everything at once.
/// </summary>
internal static class Achievements {
    /// <summary>
    /// The number of seconds between checks.
    /// </summary>
    private const float Interval = 1f;

    /// <summary>
    /// The number of checks after joining in which new items do not count. Those that the others already found arrive shortly
    /// after the player enters the first room. The game itself takes care of what the player finds.
    /// </summary>
    private const int JoinChecks = 20;

    /// <summary>
    /// The progress that comes from items.
    /// </summary>
    private static readonly HashSet<string> Items = [
        "dreamNailUpgraded", "maps", "charms", "health", "soul", "essence"
    ];

    /// <summary>
    /// Progress with an achievement of its own, the same as in GameManager.CheckAllAchievements.
    /// </summary>
    private static readonly Dictionary<string, string> Single = new() {
        ["dreamNailUpgraded"] = "AWAKENING",
        ["mothDeparted"] = "ASCENSION",
        ["hornet1Defeated"] = "HORNET_1",
        ["hornetOutskirtsDefeated"] = "HORNET_2",
        ["mageLordDefeated"] = "SOUL_MASTER_DEFEAT",
        ["mageLordDreamDefeated"] = "DREAM_SOUL_MASTER_DEFEAT",
        ["killedInfectedKnight"] = "BROKEN_VESSEL",
        ["infectedKnightDreamDefeated"] = "DREAM_BROKEN_VESSEL",
        ["killedDungDefender"] = "DUNG_DEFENDER",
        ["falseKnightDreamDefeated"] = "DREAM_FK",
        ["killedMantisLord"] = "MANTIS_LORDS",
        ["killedJarCollector"] = "COLLECTOR",
        ["killedTraitorLord"] = "TRAITOR_LORD",
        ["killedWhiteDefender"] = "WHITE_DEFENDER",
        ["killedGreyPrince"] = "GREY_PRINCE",
        ["hegemolDefeated"] = "BEAST",
        ["lurienDefeated"] = "WATCHER",
        ["monomonDefeated"] = "TEACHER",
        ["colosseumBronzeCompleted"] = "COLOSSEUM_1",
        ["colosseumSilverCompleted"] = "COLOSSEUM_2",
        ["colosseumGoldCompleted"] = "COLOSSEUM_3",
        ["killedGrimm"] = "GRIMM",
        ["defeatedNightmareGrimm"] = "NIGHTMARE_GRIMM",
        ["destroyedNightmareLantern"] = "BANISHMENT",
        ["nailsmithKilled"] = "NAILSMITH_KILL",
        ["nailsmithConvoArt"] = "NAILSMITH_SPARE"
    };

    /// <summary>
    /// The maps that count for the achievement of owning all of them.
    /// </summary>
    private static readonly string[] Maps = [
        "mapCrossroads", "mapGreenpath", "mapFogCanyon", "mapRoyalGardens", "mapFungalWastes", "mapCity", "mapWaterways",
        "mapMines", "mapDeepnest", "mapCliffs", "mapOutskirts", "mapRestingGrounds", "mapAbyss"
    ];

    /// <summary>
    /// The progress at the last check, or null if there was none in this world yet.
    /// </summary>
    private static Dictionary<string, int> _last;

    /// <summary>
    /// When to check next.
    /// </summary>
    private static float _nextTime;

    /// <summary>
    /// The number of checks since the player joined.
    /// </summary>
    private static int _checks;

    /// <summary>
    /// Forget the progress, because the player goes to another world.
    /// </summary>
    public static void Clear() => _last = null;

    /// <summary>
    /// Check whether there is new progress.
    /// </summary>
    public static void Update() {
        if (Time.unscaledTime < _nextTime) {
            return;
        }

        _nextTime = Time.unscaledTime + Interval;

        var gm = global::GameManager.instance;
        if (!gm || gm.gameState != GameState.PLAYING || !HeroController.SilentInstance) {
            return;
        }

        var now = GetProgress(PlayerData.instance);
        var last = _last;
        _last = now;

        if (last == null) {
            _checks = 0;
            return;
        }

        _checks++;

        // In Godhome, the game does not allow these achievements. The bosses there are not those of the world
        if (gm.GetCurrentMapZone() == nameof(MapZone.GODS_GLORY)) {
            return;
        }

        foreach (var name in now.Keys.Where(name => now[name] > last[name])) {
            if (_checks < JoinChecks && Items.Contains(name)) {
                continue;
            }

            Award(gm, name, now[name]);
        }
    }

    private static Dictionary<string, int> GetProgress(PlayerData pd) {
        var progress = Single.Keys.ToDictionary(name => name, name => pd.GetBoolInternal(name) ? 1 : 0);
        progress["maps"] = Maps.Count(pd.GetBoolInternal);
        progress["charms"] = Enumerable.Range(1, 40).Count(id => pd.GetBoolInternal("gotCharm_" + id)) +
                             (pd.salubraBlessing ? 1 : 0);
        progress["journal"] = pd.journalEntriesCompleted + (pd.killedHunterMark ? 1 : 0);
        progress["grubs"] = pd.grubsCollected;
        progress["stations"] = pd.stationsOpened;
        progress["health"] = pd.maxHealthBase;
        progress["soul"] = pd.MPReserveMax;
        progress["essence"] = pd.dreamOrbs;
        return progress;
    }

    /// <summary>
    /// The local player was there when a trial of the Colosseum was won.
    /// </summary>
    public static void AwardTrial(string name) {
        var gm = global::GameManager.instance;
        if (gm) {
            Award(gm, name, 1);
        }
    }

    /// <summary>
    /// The local player gets progress for something that they did not do themselves, so it gives no achievement.
    /// </summary>
    public static void Skip(string name) {
        if (_last != null && _last.ContainsKey(name)) {
            _last[name] = 1;
        }
    }

    /// <summary>
    /// Give the achievements that belong to something. The game ignores the ones that the player already has.
    /// </summary>
    private static void Award(global::GameManager gm, string name, int value) {
        var pd = gm.playerData;

        switch (name) {
            case "maps":
                gm.CheckMapAchievement();
                break;
            case "charms":
                gm.CheckCharmAchievements();
                break;
            case "journal":
                gm.CheckJournalAchievements();
                break;
            case "grubs":
                gm.CheckGrubAchievements();
                break;
            case "stations":
                gm.CheckStagStationAchievements();
                break;
            case "health":
                AwardIf(value > 5, "PROTECTED");
                AwardIf(value == pd.maxHealthCap, "MASKED");
                break;
            case "soul":
                AwardIf(value > 0, "SOULFUL");
                AwardIf(value == pd.MPReserveCap, "WORLDSOUL");
                break;
            case "essence":
                AwardIf(value >= 600, "ATTUNEMENT");
                break;
            default:
                Logger.Info($"New progress '{name}', giving its achievement");
                gm.AwardAchievement(Single[name]);
                break;
        }

        return;

        void AwardIf(bool isReached, string key) {
            if (isReached) {
                gm.AwardAchievement(key);
            }
        }
    }
}
