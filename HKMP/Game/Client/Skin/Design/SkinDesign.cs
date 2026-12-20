using System;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// How one of the built-in skins looks. Everything is drawn onto the pictures that the player has from the game.
/// </summary>
internal class SkinDesign {
    /// <summary>
    /// The colors of the head at the top and at the bottom.
    /// </summary>
    public Paint HeadTop = new(255, 255, 255), HeadBottom = new(255, 255, 255);

    /// <summary>
    /// The colors of the eyes at the edge and in the middle.
    /// </summary>
    public Paint EyeEdge = new(0, 0, 0), EyeMiddle = new(0, 0, 0);

    /// <summary>
    /// How far the light of the eyes reaches in pixels, or 0 if they don't glow.
    /// </summary>
    public float EyeGlow;

    /// <summary>
    /// How much of the eyes is covered from above, towards the middle of the face for angry ones and the other way for
    /// friendly ones.
    /// </summary>
    public float Lid, LidSlope;

    /// <summary>
    /// The color of the cloak in a place: the distance from the neck (about 0 to 2.5), and the direction from it, which is 0
    /// for the middle of the cloak.
    /// </summary>
    public Func<float, float, Paint> Cloak = (_, _) => new Paint(80, 88, 120);

    /// <summary>
    /// The color of the nail.
    /// </summary>
    public Paint Nail = new(168, 160, 172);

    /// <summary>
    /// The color of the slashes.
    /// </summary>
    public Paint Slash = new(255, 255, 255);

    /// <summary>
    /// How the crystal dash looks.
    /// </summary>
    public DashDesign Dash = new();

    /// <summary>
    /// Whether the skin has the normal horns.
    /// </summary>
    public bool HasHorns;

    /// <summary>
    /// The colors of the normal horns at the base and at the tip.
    /// </summary>
    public Paint HornBase = new(255, 255, 255), HornTip = new(255, 255, 255);

    /// <summary>
    /// Draws what is on the head.
    /// </summary>
    public Action<HeadCanvas> Draw = _ => { };
}

/// <summary>
/// A color.
/// </summary>
internal readonly struct Paint(float red, float green, float blue) {
    public readonly float Red = red, Green = green, Blue = blue;

    /// <summary>
    /// Mix this color with another one.
    /// </summary>
    public Paint Mix(Paint other, float part) {
        part = System.Math.Max(0f, System.Math.Min(1f, part));
        return new Paint(Red + (other.Red - Red) * part, Green + (other.Green - Green) * part, Blue + (other.Blue - Blue) * part);
    }

    /// <summary>
    /// Make the color brighter or darker.
    /// </summary>
    public Paint Scale(float factor) => new(Red * factor, Green * factor, Blue * factor);
}
