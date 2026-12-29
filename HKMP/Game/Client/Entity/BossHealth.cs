// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.Utils;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Makes bosses last longer when several players fight them, if the host turned that on. The health of a boss stays as it is,
/// because its phases start at a certain health and some FSMs set it. Instead, the damage is divided, which is the same for
/// how long the fight takes. The number of players counts at the moment of each hit, so nobody is left alone with a boss for
/// four. Only the player that simulates the boss does this, everyone else gets the health from them.
/// </summary>
internal class BossHealth {
    /// <summary>
    /// The bosses, with their other phases and the parts that have their own health. Nothing that they summon.
    /// </summary>
    private static readonly HashSet<EntityType> Bosses = [
        EntityType.FalseKnight, EntityType.FailedChampion, EntityType.FalseKnightHead,
        EntityType.GruzMother,
        EntityType.BroodingMawlek,
        EntityType.MassiveMossCharger,
        EntityType.VengeflyKing,
        EntityType.Hornet,
        EntityType.Uumuu,
        EntityType.MantisLord,
        EntityType.SoulWarrior,
        EntityType.SoulMaster, EntityType.SoulMasterPhase2, EntityType.SoulTyrant, EntityType.SoulTyrantPhase2,
        EntityType.WatcherKnight,
        EntityType.TheCollector,
        EntityType.DungDefender, EntityType.WhiteDefender,
        EntityType.Flukemarm,
        EntityType.CrystalGuardian, EntityType.EnragedGuardian,
        EntityType.Nosk, EntityType.WingedNosk,
        EntityType.BrokenVessel, EntityType.LostKin,
        EntityType.TraitorLord,
        EntityType.Oblobble, EntityType.Zote, EntityType.Tamer, EntityType.Beast,
        EntityType.Xero, EntityType.Gorb, EntityType.ElderHu, EntityType.Marmu, EntityType.NoEyes, EntityType.Galien,
        EntityType.Markoth,
        EntityType.HollowKnight, EntityType.PureVessel, EntityType.Radiance, EntityType.AbsoluteRadiance,
        EntityType.GreyPrinceZote,
        EntityType.GrimmkinNovice, EntityType.GrimmkinMaster, EntityType.GrimmkinNightmare,
        EntityType.Grimm, EntityType.NightmareKingGrimm,
        EntityType.HiveKnight,
        EntityType.Oro, EntityType.Mato, EntityType.Sheo, EntityType.Sly
    ];

    /// <summary>
    /// Function to get how much of its normal health a boss gets for every player after the first. The host chooses it, and
    /// it is 0 if they did not turn this on.
    /// </summary>
    public Func<float> GetHealthPerPlayer { get; set; } = () => 0f;

    /// <summary>
    /// Function to get the type of the enemy that has the given object, or null if we do not simulate it.
    /// </summary>
    private readonly Func<GameObject, EntityType?> _getSimulatedType;

    /// <summary>
    /// Function to get the number of players in the room.
    /// </summary>
    private readonly Func<int> _countPlayers;

    /// <summary>
    /// The part of the damage that was too small to take health from each boss yet. The next hit adds to it, so hits that do
    /// less than 1 damage after dividing also count.
    /// </summary>
    private readonly Dictionary<HealthManager, float> _remainders = new();

    /// <summary>
    /// The instance whose hooks are registered, for the helpers of charms that change the health in their own way.
    /// </summary>
    private static BossHealth _active;

    public BossHealth(Func<GameObject, EntityType?> getSimulatedType, Func<int> countPlayers) {
        _getSimulatedType = getSimulatedType;
        _countPlayers = countPlayers;
    }

    public void RegisterHooks() {
        _active = this;
#if GAME_12620
        // Everything that takes health goes through this method
        IL.HealthManager.SubtractHealth += ChangeDamage;
#else
        IL.HealthManager.TakeDamage += ChangeDamage;
        IL.HealthManager.ApplyExtraDamage += ChangeDamage;
        IL.SpellFluke.DoDamage += ChangeDamage;
        IL.SubtractHP.OnEnter += ChangeDamage;
#endif
    }

    public void DeregisterHooks() {
        _active = null;
#if GAME_12620
        IL.HealthManager.SubtractHealth -= ChangeDamage;
#else
        IL.HealthManager.TakeDamage -= ChangeDamage;
        IL.HealthManager.ApplyExtraDamage -= ChangeDamage;
        IL.SpellFluke.DoDamage -= ChangeDamage;
        IL.SubtractHP.OnEnter -= ChangeDamage;
#endif
        Clear();
    }

    /// <summary>
    /// Forget the bosses of the room.
    /// </summary>
    public void Clear() => _remainders.Clear();

    /// <summary>
    /// Get how much health a boss loses from the given damage, for damage that does not use the methods of the game.
    /// </summary>
    public static int GetLoss(HealthManager healthManager, int damage) =>
        _active?.Divide(damage, healthManager) ?? damage;

    /// <summary>
    /// IL Hook for the methods that subtract damage from the health of an enemy. This changes the damage right before that,
    /// so after the game decided for a few enemies that every hit does 1 damage.
    /// </summary>
    private void ChangeDamage(ILContext il) {
        try {
            var c = new ILCursor(il);
            var enemy = new VariableDefinition(il.Import(typeof(HealthManager)));
            il.Body.Variables.Add(enemy);

            c.GotoNext(i => i.MatchStfld(typeof(HealthManager), "hp"));
            c.GotoPrev(MoveType.Before, i => i.MatchSub());
            c.Emit(OpCodes.Ldloc, enemy);
            c.EmitDelegate<Func<int, HealthManager, int>>(Divide);

            // The enemy is on the stack here, to read its health
            c.GotoPrev(MoveType.Before, i => i.MatchLdfld(typeof(HealthManager), "hp"));
            c.Emit(OpCodes.Dup);
            c.Emit(OpCodes.Stloc, enemy);
        } catch (Exception e) {
            Logger.Error($"Could not change the damage of bosses in {il.Method.Name}:\n{e}");
        }
    }

    /// <summary>
    /// Divide the damage for a boss by how much more health it should have.
    /// </summary>
    private int Divide(int damage, HealthManager healthManager) {
        var healthPerPlayer = GetHealthPerPlayer.Invoke();
        if (damage <= 0 || !healthManager || healthPerPlayer <= 0f ||
            _getSimulatedType.Invoke(healthManager.gameObject) is not { } type || !Bosses.Contains(type)) {
            return damage;
        }

        _remainders.TryGetValue(healthManager, out var remainder);

        // A little more, because adding up thirds or so may end just below the next whole number
        var total = remainder + damage / (1f + healthPerPlayer * (_countPlayers.Invoke() - 1));
        var loss = Mathf.FloorToInt(total + 0.001f);
        _remainders[healthManager] = Mathf.Max(0f, total - loss);
        return loss;
    }
}
