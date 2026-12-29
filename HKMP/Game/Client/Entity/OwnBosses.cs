// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Knows which enemies every player has for themselves while normal enemies are shared: bosses, arenas with everything that
/// appears in them, the Colosseum and Godhome. These are not registered as entities, so the game handles them as if the
/// player is alone.
/// </summary>
internal static class OwnBosses {
    /// <summary>
    /// The starts of the names of scenes where nothing is shared.
    /// </summary>
    private static readonly string[] OwnScenes = [
        "Room_Colosseum_", "GG_", "Dream_01", "Dream_02", "Dream_03", "Dream_04", "Dream_Mighty", "Dream_Final",
        "Room_Final_Boss", "Grimm_"
    ];

    /// <summary>
    /// Rooms of the normal world whose names look like those of Godhome.
    /// </summary>
    private static readonly HashSet<string> SharedScenes = ["GG_Pipeway", "GG_Shortcut", "GG_Waterways"];

    /// <summary>
    /// The starts of the names of objects that control a fight and have everything that belongs to it as children.
    /// </summary>
    private static readonly string[] FightNames = [
        "Battle ", "Boss Control", "Boss Scene", "Gate Closers", "Grimm Holder", "Colosseum Manager",
        "Hornet Infected Knight Encounter", "Hornet Outskirts Battle Encounter",
        // Already in the room, but they appear when Gruz Mother or Flukemarm calls them
        "Fly Spawn", "Fluke Fly Spawner"
    ];

    /// <summary>
    /// Whether an object with this name controls a fight.
    /// </summary>
    public static bool IsFightName(string name) => FightNames.Any(name.StartsWith);

    /// <summary>
    /// The types of bosses, and of things that only exist in fights against them.
    /// </summary>
    private static readonly HashSet<EntityType> OwnTypes = [
        EntityType.BattleGate,
        EntityType.CameraLockArea,
        EntityType.FalseKnight, EntityType.FalseKnightBarrels, EntityType.FalseKnightFloor, EntityType.FailedChampion,
        EntityType.GruzMother,
        EntityType.BroodingMawlek,
        EntityType.MassiveMossCharger,
        EntityType.VengeflyKing, EntityType.VengeflySummon,
        EntityType.Hornet, EntityType.HornetSentinelSpike, EntityType.HornetSentinelSpikes,
        EntityType.Uumuu, EntityType.UumuuQuirrel,
        EntityType.MantisThrone, EntityType.MantisLordBattle, EntityType.MantisLordCage, EntityType.MantisLordFloor,
        EntityType.SoulWarrior,
        EntityType.SoulMaster, EntityType.SoulMasterOrbSpinner, EntityType.SoulMasterPhase2,
        EntityType.SoulMasterFakeQuake, EntityType.SoulMasterWindow,
        EntityType.SoulTyrant, EntityType.SoulTyrantPhase2,
        EntityType.WatcherKnight,
        EntityType.TheCollector, EntityType.CollectorJar,
        EntityType.DungDefender, EntityType.LargeDungBall, EntityType.SmallDungBall, EntityType.DungDefenderBurrow,
        EntityType.DungDefenderCorpse, EntityType.WhiteDefender,
        EntityType.Flukemarm,
        EntityType.CrystalGuardian, EntityType.CrystalGuardianLaser, EntityType.EnragedGuardian,
        EntityType.Nosk, EntityType.NoskBlob, EntityType.WingedNosk, EntityType.WingedNoskGlobDropper,
        EntityType.BrokenVessel, EntityType.BrokenVesselCorpse, EntityType.LostKin, EntityType.LostKinCorpse,
        EntityType.TraitorLord,
        EntityType.ColosseumManager, EntityType.ColosseumCageSmall, EntityType.ColosseumCageLarge,
        EntityType.ColosseumCageZote, EntityType.ColosseumPlatform, EntityType.ColosseumSpike, EntityType.ColosseumWall,
        EntityType.SharpBaldur, EntityType.ArmouredSquit, EntityType.ShieldedFool, EntityType.SturdyFool,
        EntityType.HeavyFool, EntityType.WingedFool, EntityType.BattleObble, EntityType.Oblobble, EntityType.Zote,
        EntityType.Tamer, EntityType.Beast,
        EntityType.Xero, EntityType.XeroNail, EntityType.Gorb, EntityType.ElderHu, EntityType.Marmu, EntityType.NoEyes,
        EntityType.Galien, EntityType.GalienScythe, EntityType.GalienMiniScythe, EntityType.Markoth,
        EntityType.MarkothShield, EntityType.Revek,
        EntityType.HollowKnight, EntityType.PureVessel, EntityType.PureVesselBlast,
        EntityType.Radiance, EntityType.RadianceOrb, EntityType.RadianceNailComb, EntityType.RadianceNail,
        EntityType.AbsoluteRadiance, EntityType.RadiancePlatform, EntityType.RadianceAbyss,
        EntityType.GreyPrinceZote, EntityType.Zoteling, EntityType.VolatileZoteling, EntityType.TurretZoteling,
        EntityType.LankyZoteling, EntityType.HeadOfZote, EntityType.FlukeZoteling, EntityType.ZoteCurse,
        EntityType.HeavyZoteling, EntityType.MightyZoteling,
        EntityType.GrimmkinSpawner, EntityType.GrimmkinNovice, EntityType.GrimmkinMaster, EntityType.GrimmkinNightmare,
        EntityType.Grimm, EntityType.GrimmBat, EntityType.GrimmSpikes, EntityType.GrimmFireball,
        EntityType.NightmareKingGrimm, EntityType.NightmareKingGrimmBat,
        EntityType.HiveKnight, EntityType.HiveKnightSpike, EntityType.HiveKnightBee,
        EntityType.OroMato, EntityType.Oro, EntityType.Mato, EntityType.Sheo, EntityType.Sly
    ];

    /// <summary>
    /// Whether the choice for shared enemies with own bosses is active.
    /// </summary>
    public static bool IsOn { get; set; }

    /// <summary>
    /// Whether every player has all enemies for themselves, so nothing should notice other players.
    /// </summary>
    public static bool IsEverythingOwn { get; set; }

    /// <summary>
    /// Whether the current room has something that every player has for themselves.
    /// </summary>
    public static bool IsInRoom { get; set; }

    /// <summary>
    /// Whether an object or one of its parents is registered as an entity. Set by the entity manager.
    /// </summary>
    public static Func<GameObject, bool> IsRegistered { get; set; } = _ => true;

    /// <summary>
    /// For each area that another player touched, whether only our own player counts there.
    /// </summary>
    private static readonly Dictionary<GameObject, bool> OwnAreas = new();

    public static void RegisterHooks() {
        On.PlayMakerUnity2DProxy.OnTriggerEnter2D += OnProxyEnter;
        On.PlayMakerUnity2DProxy.OnTriggerStay2D += OnProxyStay;
        On.PlayMakerUnity2DProxy.OnTriggerExit2D += OnProxyExit;
        On.AlertRange.OnTriggerEnter2D += OnAlertEnter;
        On.AlertRange.OnTriggerExit2D += OnAlertExit;
    }

    public static void DeregisterHooks() {
        On.PlayMakerUnity2DProxy.OnTriggerEnter2D -= OnProxyEnter;
        On.PlayMakerUnity2DProxy.OnTriggerStay2D -= OnProxyStay;
        On.PlayMakerUnity2DProxy.OnTriggerExit2D -= OnProxyExit;
        On.AlertRange.OnTriggerEnter2D -= OnAlertEnter;
        On.AlertRange.OnTriggerExit2D -= OnAlertExit;

        IsOn = false;
        IsEverythingOwn = false;
        IsInRoom = false;
        ClearAreas();
    }

    /// <summary>
    /// Forget the areas of the room.
    /// </summary>
    public static void ClearAreas() => OwnAreas.Clear();

    /// <summary>
    /// Whether an area should not notice the body of another player, because that would start our fight without us. Attacks
    /// are different objects, so they still reach for example levers.
    /// </summary>
    private static bool IsIgnored(MonoBehaviour area, Collider2D collider) {
        if (!IsEverythingOwn && !(IsOn && IsInRoom) ||
            !collider || collider.name != PlayerManager.PlayerObjectPrefabName) {
            return false;
        }

        if (IsEverythingOwn) {
            return true;
        }

        if (!OwnAreas.TryGetValue(area.gameObject, out var isOwn)) {
            OwnAreas[area.gameObject] = isOwn = !IsRegistered.Invoke(area.gameObject);
        }

        return isOwn;
    }

    private static void OnProxyEnter(
        On.PlayMakerUnity2DProxy.orig_OnTriggerEnter2D orig, PlayMakerUnity2DProxy self, Collider2D coll
    ) {
        if (!IsIgnored(self, coll)) {
            orig(self, coll);
        }
    }

    private static void OnProxyStay(
        On.PlayMakerUnity2DProxy.orig_OnTriggerStay2D orig, PlayMakerUnity2DProxy self, Collider2D coll
    ) {
        if (!IsIgnored(self, coll)) {
            orig(self, coll);
        }
    }

    private static void OnProxyExit(
        On.PlayMakerUnity2DProxy.orig_OnTriggerExit2D orig, PlayMakerUnity2DProxy self, Collider2D coll
    ) {
        if (!IsIgnored(self, coll)) {
            orig(self, coll);
        }
    }

    private static void OnAlertEnter(On.AlertRange.orig_OnTriggerEnter2D orig, AlertRange self, Collider2D other) {
        if (!IsIgnored(self, other)) {
            orig(self, other);
        }
    }

    private static void OnAlertExit(On.AlertRange.orig_OnTriggerExit2D orig, AlertRange self, Collider2D other) {
        if (!IsIgnored(self, other)) {
            orig(self, other);
        }
    }

    /// <summary>
    /// Whether an enemy, or something that belongs to it, only exists in the game of the local player although normal enemies
    /// are shared. Always false for the other choices.
    /// </summary>
    public static bool IsOwnBoss(GameObject gameObject) =>
        // Enemies that are called by a boss or arena look like normal enemies, but they are not registered. The few enemies
        // that are never registered are handled like with all enemies shared
        IsOn && gameObject && (IsOwnKind(gameObject) ||
                               EntityRegistry.TryGetEntry(gameObject, out _) && !IsRegistered.Invoke(gameObject));

    /// <summary>
    /// Whether an object is a boss or part of a fight, based on what and where it is.
    /// </summary>
    /// <param name="gameObject">The object to check.</param>
    /// <param name="known">The results for objects that were checked before, to check many objects of a room.</param>
    public static bool IsOwnKind(GameObject gameObject, Dictionary<Transform, bool> known = null) {
        if (!IsOn) {
            return false;
        }

        var sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (OwnScenes.Any(sceneName.StartsWith) && !SharedScenes.Contains(sceneName)) {
            return true;
        }

        // Fights can be in a separate scene, which depends on whether the player already won
        var objectScene = gameObject.scene.name;
        if (objectScene != null && objectScene != sceneName && objectScene.StartsWith(sceneName)) {
            return true;
        }

        return Check(gameObject.transform);

        bool Check(Transform transform) {
            if (!transform) {
                return false;
            }

            if (known != null && known.TryGetValue(transform, out var isOwn)) {
                return isOwn;
            }

            isOwn = IsFightName(transform.name) ||
                    EntityRegistry.TryGetEntry(transform.gameObject, out var entry) && OwnTypes.Contains(entry.Type) ||
                    Check(transform.parent);

            if (known != null) {
                known[transform] = isOwn;
            }

            return isOwn;
        }
    }
}
