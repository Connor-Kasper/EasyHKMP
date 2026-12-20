using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Needle: slim needles with a silk thread around them, and threads that wave in the light.
/// </summary>
internal static class NeedleDash {
    private static readonly Paint Line = new(48, 6, 24), Deep = new(84, 10, 38), Red = new(184, 26, 54),
        Pale = new(255, 230, 234), Silk = new(255, 246, 248);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(225, 10, 36), LightCore = new Paint(255, 124, 136), Glow = new Paint(255, 66, 92),
        KeepsShape = true,
        Growth = DrawNeedle,
        Piece = DrawSplinter,
        Trail = DrawThreads
    };

    /// <summary>
    /// Draw a needle that stands on the ground, with a dark and a light side.
    /// </summary>
    private static void DrawNeedle(DashCanvas canvas) {
        canvas.Outlined(Line, 2f, Red, Pale,
            0.01f, -0.06f, 1f, -0.075f, -0.06f, 1f, -0.11f, 0.3f, 1f, -0.03f, 1.34f, 1f, 0.105f, 0.32f, 1f, 0.085f, -0.06f, 1f);
        canvas.Shape(Deep, Red.Mix(Pale, 0.4f),
            0.01f, -0.06f, 1f, -0.075f, -0.06f, 1f, -0.11f, 0.3f, 1f, -0.03f, 1.34f, 1f, 0f, 0.26f, 1f);

        // The thread goes around the needle once, and its end hangs loose
        canvas.Line(Silk, Silk, 3f, 3f, -0.1f, 0.5f, 0f, 0.49f, 0.085f, 0.56f);
        canvas.Line(Silk, Pale, 3f, 0.5f, 0.085f, 0.56f, 0.135f, 0.55f, 0.155f, 0.47f, 0.2f, 0.42f);
    }

    /// <summary>
    /// Draw a thin splinter. The second one is bent, and the third one is short.
    /// </summary>
    private static void DrawSplinter(DashCanvas canvas) {
        var (length, width, side) = canvas.Frame switch {
            0 => (0.46f, 0.08f, 0.04f), 1 => (0.38f, 0.07f, -0.09f), _ => (0.27f, 0.065f, 0.02f)
        };
        canvas.Outlined(Line, 1.5f, Red, Pale,
            -0.02f, -length, 1f, side - width, -length * 0.35f, 1f, 0.02f, length, 1f, side + width, -length * 0.2f, 1f);
        canvas.Shape(Deep, Red.Mix(Pale, 0.4f),
            -0.02f, -length, 1f, side - width, -length * 0.35f, 1f, 0.02f, length, 1f, side, -length * 0.3f, 1f);
    }

    /// <summary>
    /// Draw three silk threads. Their waves move to the back by one whole wave in the 4 pictures that are repeated.
    /// </summary>
    private static void DrawThreads(DashCanvas canvas) {
        for (var i = 0; i < 3; i++) {
            float y = i switch { 0 => 0.42f, 1 => 0.04f, _ => -0.36f }, start = 0.2f + 0.07f * (i * 2 % 3), length = 0.62f - 0.06f * i;
            var offset = i * 0.37f - canvas.Frame / 4f;

            // Get the points from one part of the thread to another one
            float[] Get(float from, float to, int count) {
                var points = new float[count * 2];
                for (var point = 0; point < count; point++) {
                    var part = from + (to - from) * point / (count - 1);
                    points[point * 2] = start + length * part;
                    points[point * 2 + 1] = y * (1f - 0.45f * part) +
                        (0.02f + 0.035f * part) * (float) System.Math.Sin((part * 2f + offset) * 2f * System.Math.PI);
                }

                return points;
            }

            // Both ends are thin
            canvas.Line(Silk, Silk, 2.4f, -0.8f, Get(0.3f, 0f, 7));
            canvas.Line(Silk, Pale, 2.4f, -0.8f, Get(0.3f, 1f, 15));
        }
    }
}
