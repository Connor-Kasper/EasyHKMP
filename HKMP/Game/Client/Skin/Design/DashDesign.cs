using System;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// How the crystal dash of a built-in skin looks.
/// </summary>
internal class DashDesign {
    /// <summary>
    /// The colors of the light of the dash, where it is weak and where it is bright. The game's bloom makes bright colors
    /// white, so they need to be strong.
    /// </summary>
    public Paint LightEdge = new(255, 255, 255), LightCore = new(255, 255, 255);

    /// <summary>
    /// The color in which the whole surroundings light up, and that of the shine around the crystals.
    /// </summary>
    public Paint Glow = new(231, 168, 253);

    /// <summary>
    /// Whether what grows should not become wider or narrower. The crystals of the game all have the same width.
    /// </summary>
    public bool KeepsShape;

    /// <summary>
    /// Draws what grows out of the ground and the walls while the dash is charged. It stands on 0, is about 1.15 high, and can
    /// be from -0.55 to 0.55 wide and up to 1.4 high. The crystals of the game are from -0.17 to 0.17 wide.
    /// </summary>
    public Action<DashCanvas> Growth = canvas => canvas.Crystal(new Paint(150, 40, 170), new Paint(230, 130, 240), new Paint(255, 225, 255));

    /// <summary>
    /// Draws one of three small pieces that fly away at the start of the dash, from -0.5 to 0.5 in both directions. See
    /// <see cref="DashCanvas.Frame"/> for which one it is.
    /// </summary>
    public Action<DashCanvas> Piece = canvas => canvas.Shard(new Paint(150, 40, 170), new Paint(230, 130, 240), new Paint(255, 225, 255));

    /// <summary>
    /// Draws small things into the light behind the player, or null for only light. X is 0 at the player and 1 at the end, Y is
    /// -1 at the bottom and 1 at the top. See <see cref="DashCanvas.Flow"/>.
    /// </summary>
    public Action<DashCanvas> Trail;
}
