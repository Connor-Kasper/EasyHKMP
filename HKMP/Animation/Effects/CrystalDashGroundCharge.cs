// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Animation effect class for charging the Crystal Dash ability on the ground.
/// </summary>
internal class CrystalDashGroundCharge : CrystalDashChargeBase {
    /// <inheritdoc/>
    public override void Play(GameObject playerObject, bool[] effectInfo) {
        Play(playerObject, "Ground Charge", 11);
        CrystalDashCrystals.Create(playerObject, false);
    }

    /// <inheritdoc/>
    public override bool[] GetEffectInfo() {
        return null;
    }
}
