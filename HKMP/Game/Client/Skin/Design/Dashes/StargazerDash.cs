using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Stargazer. The crystals are pieces of the night sky with stars in them.
/// </summary>
internal static class StargazerDash {
    private static readonly Paint Line = new(14, 14, 48), Night = new(26, 28, 92), Dusk = new(98, 54, 188), Star = new(255, 246, 190),
        Moon = new(255, 222, 120);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(84, 72, 255), LightCore = new Paint(184, 172, 255), Glow = new Paint(128, 108, 255),
        Growth = DrawCrystal, Piece = DrawPiece, Trail = DrawTrail
    };

    /// <summary>
    /// Draw a crystal with a dark and a light side, an edge like moonlight at the tip, and three stars.
    /// </summary>
    private static void DrawCrystal(DashCanvas canvas) {
        // The shine makes everything paler, so the colors are stronger then
        var shines = canvas.Frame > 2;
        Paint night = shines ? new Paint(4, 4, 96) : Night, dusk = shines ? new Paint(78, 20, 200) : Dusk;
        canvas.Outlined(shines ? Line.Scale(0.4f) : Line, 2f, night.Mix(dusk, 0.12f), dusk.Mix(Star, 0.12f),
            0.18f, -0.05f, 1f, 0.15f, 0.74f, 1f, -0.05f, 1.2f, 1f, -0.17f, 0.72f, 1f, -0.16f, -0.05f, 1f);
        canvas.Shape(night.Scale(0.8f), night.Mix(dusk, 0.45f),
            -0.16f, -0.05f, 1f, -0.17f, 0.72f, 1f, -0.05f, 1.2f, 1f, -0.06f, 0.66f, 1f, -0.07f, -0.05f, 1f);

        // The moonlight falls on the right side of the tip
        canvas.Shape(Moon, Star, 0.15f, 0.74f, 1f, -0.05f, 1.2f, 1f, -0.055f, 1.04f, 1f, 0.095f, 0.74f, 1f);
        canvas.Shape(Moon, Moon.Mix(Dusk, 0.6f), -0.05f, 1.2f, 1f, -0.17f, 0.72f, 1f, -0.145f, 0.74f, 1f, -0.055f, 1.04f, 1f);

        // They twinkle while the crystal shines
        var twinkle = canvas.Frame % 2 == 0 ? 1f : 0.8f;
        DrawStar(canvas, 0.05f, 0.56f, 0.085f * twinkle);
        DrawStar(canvas, -0.11f, 0.4f, 0.04f);
        DrawStar(canvas, 0.09f, 0.24f, 0.05f * (1.8f - twinkle));
    }

    /// <summary>
    /// Draw a small star, or one of two splinters of the night.
    /// </summary>
    private static void DrawPiece(DashCanvas canvas) {
        if (canvas.Frame == 0) {
            canvas.Outlined(Line, 2f, Moon, Star, GetStar(0f, 0f, 0.33f, 0.155f, 5, 0.2f));
            return;
        }

        var size = canvas.Frame == 1 ? 0.42f : 0.32f;
        var width = canvas.Frame == 1 ? size : -size;
        canvas.Outlined(Line, 2f, Dusk.Mix(Night, 0.3f), Dusk.Mix(Star, 0.15f),
            -0.15f * width, -size, 1f, -0.5f * width, 0.2f * size, 1f, 0.1f * width, size, 1f, 0.5f * width, 0.1f * size, 1f);
        canvas.Shape(Night, Night.Mix(Dusk, 0.4f),
            -0.15f * width, -size, 1f, -0.5f * width, 0.2f * size, 1f, 0.1f * width, size, 1f, -0.08f * width, 0.1f * size, 1f);
        canvas.Shape(Moon, Star,
            0.5f * width, 0.1f * size, 1f, 0.1f * width, size, 1f, 0.09f * width, 0.72f * size, 1f, 0.32f * width, 0.12f * size, 1f);
        if (canvas.Frame == 1) {
            DrawStar(canvas, 0.06f, -0.04f, 0.08f);
        }
    }

    /// <summary>
    /// Draw a few stars into the light.
    /// </summary>
    private static void DrawTrail(DashCanvas canvas) {
        foreach (var (x, y, size, angle) in canvas.Flow(6, 221)) {
            // One unit to the back is about three times as long as one to the top. A fifth of a turn looks
            // the same as none, so the loop has no jump
            canvas.Shape(Star, Moon, GetStar(x, y, 0.066f * size, 0.031f * size, 5, angle * 0.2f, 2.3f / 6.8f));
        }
    }

    /// <summary>
    /// Draw a star with four rays.
    /// </summary>
    private static void DrawStar(DashCanvas canvas, float x, float y, float size) {
        canvas.Light(Dusk.Mix(Star, 0.5f), x, y, size * 1.7f, 0.5f);
        canvas.Shape(Star, Star, GetStar(x, y, size, size * 0.3f, 4, 0f));
    }

    /// <summary>
    /// Get the corners of a star.
    /// </summary>
    private static float[] GetStar(float x, float y, float outer, float inner, int rays, float angle, float width = 1f) {
        var points = new float[rays * 6];
        for (var i = 0; i < rays * 2; i++) {
            var size = i % 2 == 0 ? outer : inner;
            var turn = angle + i * System.Math.PI / rays;
            points[i * 3] = x + size * width * (float) System.Math.Sin(turn);
            points[i * 3 + 1] = y + size * (float) System.Math.Cos(turn);
            points[i * 3 + 2] = 1f;
        }

        return points;
    }
}
