using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Ember: crystals of glowing coal, and sparks that fly out of the fire.
/// </summary>
internal static class EmberDash {
    private static readonly Paint Soot = new(58, 6, 8), Dark = new(112, 10, 6), Red = new(204, 34, 10),
        Orange = new(255, 128, 28), Yellow = new(255, 222, 100);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(255, 56, 8), LightCore = new Paint(255, 176, 60), Glow = new Paint(255, 100, 0),
        Growth = DrawCoal, Piece = DrawPiece, Trail = DrawSparks
    };

    /// <summary>
    /// Draw a crystal that is dark at its foot and hot at its tip.
    /// </summary>
    private static void DrawCoal(DashCanvas canvas) {
        // The whole crystal with its line, then the side in the shadow, then the two sides of the tip
        canvas.Outlined(Soot, 2f, Dark, Orange,
            0.02f, -0.05f, 1f, -0.16f, -0.05f, 1f, -0.17f, 0.72f, 1f, -0.05f, 1.2f, 1f, 0.15f, 0.74f, 1f, 0.18f, -0.05f, 1f);
        canvas.Shape(Soot, Red, -0.16f, -0.05f, 1f, -0.17f, 0.72f, 1f, -0.06f, 0.66f, 1f, -0.07f, -0.05f, 1f);
        canvas.Shape(Orange, Yellow, -0.06f, 0.66f, 1f, -0.05f, 1.2f, 1f, 0.15f, 0.74f, 1f);
        canvas.Shape(Red, Orange, -0.17f, 0.72f, 1f, -0.05f, 1.2f, 1f, -0.06f, 0.66f, 1f);

        // The fire inside is seen through cracks
        Crack(canvas, 4f, -0.06f, 0.67f, 0.05f, 0.47f, -0.02f, 0.3f, 0.07f, 0.08f);
        Crack(canvas, 3f, 0.05f, 0.47f, 0.15f, 0.36f);
    }

    /// <summary>
    /// Draw a small broken coal with a hot side and a crack. Each of the three is turned and wide in another way.
    /// </summary>
    private static void DrawPiece(DashCanvas canvas) {
        var (size, width, turn) = canvas.Frame switch { 0 => (0.42f, 0.8f, 0.3f), 1 => (0.34f, -1f, -0.5f), _ => (0.27f, 0.65f, 1.1f) };
        float sin = (float) System.Math.Sin(turn), cos = (float) System.Math.Cos(turn);

        // Turn the points, and leave what is between them as it is
        float[] Turn(int step, params float[] points) {
            for (var i = 0; i < points.Length; i += step) {
                float x = points[i] * width * size, y = points[i + 1] * size;
                points[i] = x * cos - y * sin;
                points[i + 1] = x * sin + y * cos;
            }

            return points;
        }

        canvas.Outlined(Soot, 2f, Dark, Orange, Turn(3,
            -0.3f, -0.95f, 1f, -0.8f, -0.25f, 1f, -0.65f, 0.45f, 1f, 0.1f, 1f, 1f, 0.6f, 0.5f, 1f, 0.8f, -0.4f, 1f, 0.3f, -0.8f, 1f));
        canvas.Shape(Orange, Yellow, Turn(3, 0f, 0.15f, 1f, -0.65f, 0.45f, 1f, 0.1f, 1f, 1f, 0.6f, 0.5f, 1f));
        Crack(canvas, 4f, Turn(2, 0f, 0.15f, -0.25f, -0.2f, 0.12f, -0.4f, -0.05f, -0.75f));
    }

    /// <summary>
    /// Draw a crack with sharp bends that gets thinner and darker to its end.
    /// </summary>
    private static void Crack(DashCanvas canvas, float width, params float[] points) {
        var count = points.Length / 2 - 1;
        for (var i = 0; i < count; i++) {
            float start = i / (float) count, end = (i + 1) / (float) count;
            canvas.Line(
                Yellow.Mix(Orange, start), Yellow.Mix(Orange, end), width * (1f - 0.7f * start), width * (1f - 0.7f * end),
                points[i * 2], points[i * 2 + 1], points[i * 2 + 2], points[i * 2 + 3]
            );
        }
    }

    /// <summary>
    /// Draw a few sparks that fly to the back, each with a short tail.
    /// </summary>
    private static void DrawSparks(DashCanvas canvas) {
        foreach (var (x, y, size, _) in canvas.Flow(7)) {
            float height = 0.032f * size, length = 0.06f * size;
            canvas.Light(Red, x, y, 0.1f * size, 0.9f);
            canvas.Shape(Yellow, Orange, x - length * 0.3f, y, 0f, x, y + height, 0f, x + length, y, 1f, x, y - height, 0f);
        }
    }
}
