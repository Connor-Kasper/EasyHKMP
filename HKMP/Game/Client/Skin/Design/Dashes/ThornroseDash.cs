using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Thornrose: thorny vines with a bud that opens to a rose when they shine, and petals that fly away.
/// </summary>
internal static class ThornroseDash {
    private static readonly Paint
        Line = new(18, 40, 32), Vine = new(44, 84, 50), Leaf = new(84, 150, 80), LightLeaf = new(170, 214, 130),
        RoseLine = new(96, 16, 50), Rose = new(226, 60, 110), Petal = new(255, 150, 186), LightPetal = new(255, 208, 222);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(240, 60, 130), LightCore = new Paint(255, 150, 192), Glow = new Paint(255, 110, 170),
        KeepsShape = true, Growth = DrawVine, Piece = DrawPiece, Trail = DrawTrail
    };

    private static void DrawVine(DashCanvas canvas) {
        // The light of the later pictures makes the green weaker, so it is stronger in them
        var shines = canvas.Frame > 2;
        Paint dark = shines ? new Paint(14, 78, 34) : Vine, middle = shines ? new Paint(44, 150, 50) : Leaf;
        var light = shines ? new Paint(130, 220, 80) : LightLeaf;

        // The thorns are behind the vine, so they grow out of it
        canvas.Outlined(Line, 2f, middle, light, -0.08f, 0.1f, 1f, -0.33f, 0.36f, 1f, -0.12f, 0.31f, 1f);
        canvas.Outlined(Line, 2f, dark, light, -0.04f, 0.26f, 1f, 0.24f, 0.5f, 1f, -0.02f, 0.45f, 1f);
        canvas.Outlined(Line, 2f, dark, light, 0.1f, 0.82f, 1f, 0.37f, 1.04f, 1f, 0.1f, 0.98f, 1f);

        canvas.Outlined(Line, 2f, dark, middle,
            -0.08f, -0.08f, 1f, -0.16f, 0.2f, 0f, -0.1f, 0.48f, 0f, 0.04f, 0.78f, 0f, 0.03f, 1.02f, 0f, -0.22f, 1.22f, 1f,
            0.1f, 1.12f, 0f, 0.19f, 0.84f, 0f, 0.07f, 0.48f, 0f, 0.02f, 0.2f, 0f, 0.12f, -0.08f, 1f);
        canvas.Shape(middle, light,
            -0.05f, -0.06f, 1f, -0.14f, 0.2f, 0f, -0.08f, 0.48f, 0f, 0.06f, 0.78f, 0f, 0f, 0.5f, 0f, -0.06f, 0.2f, 0f, 0.02f, -0.06f, 1f);
        canvas.Shape(middle, light, 0.07f, 0.88f, 1f, 0.05f, 1.03f, 0f, -0.16f, 1.2f, 1f, 0.07f, 1.1f, 0f, 0.13f, 0.94f, 0f);

        if (shines) {
            DrawRose(canvas, 0.03f, 0.67f, 0.2f);
        } else {
            DrawBud(canvas, 0.03f, 0.58f);
        }
    }

    private static void DrawBud(DashCanvas canvas, float x, float y) {
        canvas.Outlined(RoseLine, 2f, Rose, Petal,
            x, y - 0.14f, 0f, x - 0.18f, y + 0.04f, 0f, x - 0.1f, y + 0.22f, 0f, x + 0.03f, y + 0.36f, 1f,
            x + 0.14f, y + 0.2f, 0f, x + 0.18f, y + 0.02f, 0f);
        canvas.Shape(Petal, LightPetal,
            x - 0.12f, y + 0.02f, 0f, x - 0.08f, y + 0.18f, 0f, x + 0.02f, y + 0.31f, 1f, x + 0.01f, y + 0.1f, 0f);
        canvas.Outlined(Line, 2f, Vine, LightLeaf,
            x, y - 0.18f, 0f, x - 0.17f, y - 0.1f, 0f, x - 0.21f, y + 0.07f, 1f, x - 0.08f, y - 0.05f, 1f, x, y + 0.06f, 1f,
            x + 0.08f, y - 0.05f, 1f, x + 0.21f, y + 0.05f, 1f, x + 0.16f, y - 0.1f, 0f);
    }

    private static void DrawRose(DashCanvas canvas, float x, float y, float size) {
        // Five petals around the middle, and a turn of petals inside
        for (var i = 0; i < 5; i++) {
            float X(double angle, float radius) => x + radius * size * (float) System.Math.Sin(angle);
            float Y(double angle, float radius) => y + radius * size * (float) System.Math.Cos(angle);
            var middle = 3.6 + i * System.Math.PI * 0.4;
            canvas.Outlined(RoseLine, 2f, Rose, i is 1 or 2 ? LightPetal : Petal,
                x, y, 1f, X(middle - 0.75, 0.75f), Y(middle - 0.75, 0.75f), 0f, X(middle - 0.35, 1.08f), Y(middle - 0.35, 1.08f), 0f,
                X(middle + 0.35, 1.08f), Y(middle + 0.35, 1.08f), 0f, X(middle + 0.75, 0.75f), Y(middle + 0.75, 0.75f), 0f);
        }

        canvas.Circle(Rose, RoseLine, x, y, 0.52f * size);
        canvas.Shape(Petal, LightPetal,
            x + 0.36f * size, y - 0.1f * size, 1f, x + 0.1f * size, y + 0.42f * size, 0f, x - 0.38f * size, y + 0.2f * size, 0f,
            x - 0.3f * size, y - 0.3f * size, 1f, x - 0.12f * size, y + 0.08f * size, 0f);
    }

    private static void DrawPiece(DashCanvas canvas) {
        if (canvas.Frame == 1) {
            canvas.Outlined(Line, 2f, Vine, Leaf,
                -0.3f, -0.2f, 1f, -0.16f, 0.06f, 0f, 0.3f, 0.34f, 1f, 0.12f, 0f, 0f, 0.14f, -0.3f, 1f, -0.08f, -0.2f, 0f);
            canvas.Shape(Leaf, LightLeaf,
                -0.25f, -0.17f, 1f, -0.12f, 0.05f, 0f, 0.24f, 0.28f, 1f, 0f, 0.02f, 0f, -0.08f, -0.16f, 1f);
            return;
        }

        var isBig = canvas.Frame == 0;
        DrawPetal(canvas, 0f, 0f, isBig ? 0.38f : 0.28f, isBig ? 0.38f : 0.28f, isBig ? 0.5f : -0.7f, 2f);
    }

    private static void DrawTrail(DashCanvas canvas) {
        // The light is about 3 times as long as half of its height
        foreach (var (x, y, size, angle) in canvas.Flow(7, 192)) {
            DrawPetal(canvas, x, y, 0.06f * size * 0.34f, 0.06f * size, angle, 1f);
        }
    }

    /// <summary>
    /// Draw a petal with a notch at its wide end.
    /// </summary>
    private static void DrawPetal(DashCanvas canvas, float x, float y, float sizeX, float sizeY, float angle, float line) {
        float sin = (float) System.Math.Sin(angle), cos = (float) System.Math.Cos(angle);
        float[] Turn(params float[] points) {
            for (var i = 0; i < points.Length; i += 3) {
                float a = points[i], b = points[i + 1];
                points[i] = x + (a * cos + b * sin) * sizeX;
                points[i + 1] = y + (b * cos - a * sin) * sizeY;
            }

            return points;
        }

        canvas.Outlined(RoseLine, line, Rose, Petal, Turn(
            0f, -1f, 1f, -0.62f, -0.2f, 0f, -0.66f, 0.55f, 0f, -0.3f, 0.95f, 0f, 0f, 0.7f, 1f,
            0.36f, 0.9f, 0f, 0.68f, 0.45f, 0f, 0.5f, -0.3f, 0f
        ));
        canvas.Shape(Petal, LightPetal,
            Turn(0f, -0.75f, 1f, -0.48f, -0.1f, 0f, -0.5f, 0.5f, 0f, -0.28f, 0.75f, 0f, -0.05f, 0.4f, 0f));
    }
}
