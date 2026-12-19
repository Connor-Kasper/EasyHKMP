// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using UnityEngine;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Values of PlayerData that follow from other values, but that the game stores separately. Most of them are not part of the
/// data that the server has, so a player that joins would start with those of a new save file.
/// </summary>
internal static class DerivedData {
    /// <summary>
    /// The damage of the nail without upgrades, and what each upgrade adds.
    /// </summary>
    private const int BaseNailDamage = 5;
    private const int UpgradeNailDamage = 4;
    private const int MaxNailUpgrades = 4;

    /// <summary>
    /// The level of Grimmchild at which it is Carefree Melody instead, and how many notches that needs.
    /// </summary>
    private const int CarefreeMelodyLevel = 5;
    private const int CarefreeMelodyCost = 3;

    /// <summary>
    /// The abilities for which the game has a second value that says whether the player can use them.
    /// </summary>
    public static readonly Dictionary<string, string> AllowedNames = new() {
        ["hasDash"] = "canDash",
        ["hasWalljump"] = "canWallJump",
        ["hasSuperDash"] = "canSuperDash",
        ["hasShadowDash"] = "canShadowDash"
    };

    /// <summary>
    /// The state of charm 36 in which it is Void Heart.
    /// </summary>
    private const int VoidHeartState = 4;

    /// <summary>
    /// Correct the values for a player that joined the world of the host. Never makes the nail weaker.
    /// </summary>
    public static void Update() {
        var pd = PlayerData.instance;

        var upgrades = Mathf.Clamp(pd.nailSmithUpgrades, 0, MaxNailUpgrades);
        pd.nailDamage = Mathf.Max(pd.nailDamage, BaseNailDamage + UpgradeNailDamage * upgrades);

        foreach (var pair in AllowedNames) {
            if (pd.GetBoolInternal(pair.Key)) {
                pd.SetBoolInternal(pair.Value, true);
            }
        }

        // With the last value, the game turns charm 36 into Void Heart when it loads a save file, which is what happens next
        if (pd.gotCharm_36 && (pd.royalCharmState == VoidHeartState || pd.gotShadeCharm)) {
            pd.charmCost_36 = 0;
        }

        if (pd.grimmChildLevel == CarefreeMelodyLevel) {
            pd.charmCost_40 = CarefreeMelodyCost;
        }

        UpdateNotches(pd);
    }

    /// <summary>
    /// Make sure that Void Heart needs no notches. Nothing else in the save file is changed.
    /// </summary>
    public static void UpdateVoidHeart() {
        var pd = PlayerData.instance;
        if (!pd.gotCharm_36 || pd.royalCharmState != VoidHeartState || pd.charmCost_36 == 0) {
            return;
        }

        pd.charmCost_36 = 0;

        if (pd.equippedCharm_36) {
            UpdateNotches(pd);
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
        }
    }

    /// <summary>
    /// Count the used notches again, like the game does when the inventory is opened.
    /// </summary>
    private static void UpdateNotches(PlayerData pd) {
        pd.CalculateNotchesUsed();
        pd.overcharmed = pd.charmSlotsFilled > pd.charmSlots;
    }
}
