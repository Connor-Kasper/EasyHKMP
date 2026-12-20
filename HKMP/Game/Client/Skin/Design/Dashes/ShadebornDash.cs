using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Shadeborn: crystals of void, nearly black with a thin violet rim that glows.
/// </summary>
internal static class ShadebornDash {
    /// <summary>
    /// The colors of the void, and of the rim around it from the ground to the tip.
    /// </summary>
    private static readonly Paint Black = new(0, 0, 24), Dusk = new(22, 0, 96), Violet = new(116, 62, 230), Pale = new(206, 172, 255);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(92, 34, 226), LightCore = new Paint(172, 120, 255), Glow = new Paint(116, 44, 255),
        Growth = DrawCrystal, Piece = DrawSplinter, Trail = DrawWisps
    };

    /// <summary>
    /// Draw a crystal. The rim is a lighter crystal behind the dark one.
    /// </summary>
    private static void DrawCrystal(DashCanvas canvas) {
        canvas.Shape(Violet, Pale, -0.17f, -0.05f, 1f, -0.2f, 0.7f, 1f, -0.05f, 1.27f, 1f, 0.18f, 0.76f, 1f, 0.2f, -0.05f, 1f);
        canvas.Shape(Black, Black, -0.13f, -0.05f, 1f, -0.158f, 0.695f, 1f, -0.046f, 1.14f, 1f, 0.138f, 0.745f, 1f, 0.158f, -0.05f, 1f);

        // The light side, and the edge between the sides
        canvas.Shape(Black, Dusk, -0.02f, -0.05f, 1f, -0.03f, 0.64f, 1f, -0.046f, 1.14f, 1f, 0.138f, 0.745f, 1f, 0.158f, -0.05f, 1f);
        canvas.Shape(Violet, Violet, -0.158f, 0.695f, 1f, -0.03f, 0.625f, 1f, 0.138f, 0.745f, 1f, -0.03f, 0.665f, 1f);
    }

    /// <summary>
    /// Draw a small piece. Each of the three is bent in another way.
    /// </summary>
    private static void DrawSplinter(DashCanvas canvas) {
        var (size, bend) = canvas.Frame switch { 0 => (0.45f, 0.1f), 1 => (0.37f, -0.35f), _ => (0.29f, 0.4f) };
        canvas.Outlined(Violet.Mix(Pale, 0.45f), 3f, Black, Dusk,
            -0.15f * size, -0.9f * size, 1f, -0.42f * size, bend * size, 1f, 0.12f * size, 0.9f * size, 1f, 0.4f * size, -bend * size, 1f);
        canvas.Shape(Black, Violet,
            -0.15f * size, -0.9f * size, 1f, 0.02f * size, 0f, 1f, 0.12f * size, 0.9f * size, 1f, 0.12f * size, 0f, 1f);
    }

    /// <summary>
    /// Draw dark wisps into the light, curved like smoke. They get smaller on their way to the back.
    /// </summary>
    private static void DrawWisps(DashCanvas canvas) {
        foreach (var (place, height, size, angle) in canvas.Flow(6, 275)) {
            float x = place * 0.75f, y = height * 0.85f, scale = size * (1.2f - x), length = 0.18f * scale;
            var bend = (System.Math.Sin(angle) < 0 ? -0.026f : 0.026f) * scale;
            canvas.Outlined(Violet, 2f, Black, Black.Mix(Dusk, 0.5f),
                x, y - bend, 1f, x + length * 0.2f, y + bend * 0.8f + 0.032f * scale, 0f,
                x + length * 0.55f, y - bend * 0.6f + 0.018f * scale, 0f, x + length, y + bend * 1.4f, 1f,
                x + length * 0.55f, y - bend * 0.6f - 0.018f * scale, 0f, x + length * 0.2f, y + bend * 0.8f - 0.032f * scale, 0f);
        }
    }
}
