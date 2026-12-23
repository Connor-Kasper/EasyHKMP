// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Animation effect class for a downwards Sharp Shadow Dash
/// </summary>
internal class ShadowDashSharpDown : DashBase {
    /// <inheritdoc/>
    public override void Play(GameObject playerObject, bool[] effectInfo) {
        Play(playerObject, effectInfo, true, true, true);
    }

    /// <inheritdoc/>
    public override bool[] GetEffectInfo() {
        return RemoteNail.GetSharpShadowInfo();
    }
}
