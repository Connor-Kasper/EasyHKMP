// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Animation effect class for charging the Crystal Dash ability on the wall.
/// </summary>
internal class CrystalDashWallCharge : CrystalDashChargeBase {
    /// <inheritdoc/>
    public override void Play(GameObject playerObject, bool[] effectInfo) {
        Play(playerObject, "Wall Charge", 16);
        CrystalDashCrystals.Create(playerObject, true);
    }

    /// <inheritdoc/>
    public override bool[] GetEffectInfo() {
        return null;
    }
}
