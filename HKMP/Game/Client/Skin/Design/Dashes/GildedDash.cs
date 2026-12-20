using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Gilded: crystals of polished gold, each with a ruby.
/// </summary>
internal static class GildedDash {
    private static readonly Paint Line = new(80, 26, 40), Bronze = new(146, 66, 14), Gold = new(240, 168, 36), Bright = new(255, 214, 92),
        Shine = new(255, 248, 200), DarkRuby = new(138, 8, 46), Ruby = new(230, 14, 54), LightRuby = new(255, 150, 160),
        Sparkle = new(255, 238, 160);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(255, 160, 20), LightCore = new Paint(255, 222, 100), Glow = new Paint(255, 196, 70),
        Growth = DrawCrystal,
        Piece = DrawPiece,
        Trail = DrawSparkles
    };

    /// <summary>
    /// Draw a crystal with a dark side, a light side and bright edges, and a ruby where the edges meet.
    /// </summary>
    private static void DrawCrystal(DashCanvas canvas) {
        // The whole crystal, then the dark side, and the two sides of the tip
        canvas.Outlined(Line, 2f, Gold, Bright,
            -0.16f, -0.06f, 1f, -0.18f, 0.72f, 1f, -0.05f, 1.2f, 1f, 0.16f, 0.74f, 1f, 0.18f, -0.06f, 1f);
        canvas.Shape(Bronze, Bronze.Mix(Gold, 0.5f), -0.16f, -0.06f, 1f, -0.18f, 0.72f, 1f, -0.05f, 0.64f, 1f, -0.05f, -0.06f, 1f);
        canvas.Shape(Gold, Bronze.Mix(Gold, 0.4f), -0.05f, 1.2f, 1f, -0.18f, 0.72f, 1f, -0.05f, 0.64f, 1f);
        canvas.Shape(Shine, Bright, -0.05f, 1.2f, 1f, -0.05f, 0.64f, 1f, 0.16f, 0.74f, 1f);

        // A reflection, as on metal
        canvas.Clear(0.8f, Bright, Shine, 0.07f, 0.04f, 1f, 0.07f, 0.6f, 1f, 0.12f, 0.63f, 1f, 0.125f, 0.04f, 1f);

        // The edges
        canvas.Line(Shine, Shine, 2.6f, 2.6f, -0.18f, 0.72f, -0.05f, 0.64f);
        canvas.Line(Shine, Shine, 2.6f, 2.6f, -0.05f, 0.64f, 0.16f, 0.74f);
        canvas.Line(Shine, Bright, 2.6f, 1.2f, -0.05f, 0.64f, -0.05f, 0.02f);

        DrawRuby(canvas, -0.05f, 0.65f, 0.085f, 0.125f, 1.6f);
    }

    /// <summary>
    /// Draw two splinters of gold and a small ruby.
    /// </summary>
    private static void DrawPiece(DashCanvas canvas) {
        switch (canvas.Frame) {
            case 0:
                canvas.Outlined(Line, 1.6f, Gold, Bright, -0.1f, -0.44f, 1f, -0.18f, 0.1f, 1f, 0.06f, 0.44f, 1f, 0.2f, 0f, 1f);
                canvas.Shape(Bronze, Gold, -0.1f, -0.44f, 1f, -0.18f, 0.1f, 1f, 0.06f, 0.44f, 1f, 0f, 0.02f, 1f);
                canvas.Line(Shine, Shine, 1.4f, 2.4f, -0.1f, -0.42f, 0f, 0.02f, 0.06f, 0.42f);
                break;
            case 1:
                canvas.Outlined(Line, 1.6f, Gold, Bright, 0.12f, -0.32f, 1f, -0.16f, -0.1f, 1f, -0.1f, 0.3f, 1f, 0.16f, 0.06f, 1f);
                canvas.Shape(Bronze, Gold, 0.12f, -0.32f, 1f, -0.16f, -0.1f, 1f, -0.1f, 0.3f, 1f, 0.02f, -0.02f, 1f);
                canvas.Line(Shine, Shine, 1.4f, 2.4f, 0.12f, -0.3f, 0.02f, -0.02f, -0.1f, 0.28f);
                break;
            default:
                DrawRuby(canvas, 0f, 0f, 0.17f, 0.24f, 1.6f);
                break;
        }
    }

    /// <summary>
    /// Draw a ruby with a dark half and a light corner.
    /// </summary>
    private static void DrawRuby(DashCanvas canvas, float x, float y, float width, float height, float line) {
        canvas.Outlined(Line, line, Ruby, Ruby, x, y - height, 1f, x - width, y, 1f, x, y + height, 1f, x + width, y, 1f);
        canvas.Shape(DarkRuby, Ruby, x, y - height, 1f, x - width, y, 1f, x, y, 1f, x + width, y, 1f);
        canvas.Shape(LightRuby, Ruby, x, y + height * 0.85f, 1f, x - width * 0.8f, y, 1f, x, y, 1f);
    }

    /// <summary>
    /// Draw stars with four points, which twinkle.
    /// </summary>
    private static void DrawSparkles(DashCanvas canvas) {
        foreach (var (x, y, size, angle) in canvas.Flow(7, 2)) {
            // The light is longer than it is high, so X is smaller
            const float narrow = 0.34f;
            var radius = 0.06f * size * (0.8f + 0.2f * (float) System.Math.Cos(angle));
            canvas.Light(Bright, x, y, radius, 0.7f);
            var points = new float[24];
            for (var i = 0; i < 8; i++) {
                var length = i % 2 == 0 ? radius : radius * 0.26f;
                points[i * 3] = x + length * narrow * (float) System.Math.Sin(i * System.Math.PI / 4);
                points[i * 3 + 1] = y + length * (float) System.Math.Cos(i * System.Math.PI / 4);
                points[i * 3 + 2] = 1f;
            }

            canvas.Shape(Sparkle, Sparkle, points);
        }
    }
}
