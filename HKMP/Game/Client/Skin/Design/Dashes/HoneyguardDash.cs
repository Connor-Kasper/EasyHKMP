using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Honeyguard: pieces of honeycomb with honey running down.
/// </summary>
internal static class HoneyguardDash {
    private static readonly Paint
        Line = new(44, 22, 14), WaxDark = new(160, 78, 14), WaxLight = new(236, 160, 40),
        Hole = new(70, 34, 16), HoleLight = new(122, 62, 18), HoneyDark = new(250, 150, 14), HoneyLight = new(255, 222, 84),
        Shine = new(255, 248, 200);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(255, 142, 0), LightCore = new Paint(255, 206, 56), Glow = new Paint(255, 176, 40),
        KeepsShape = true, Growth = DrawComb, Piece = DrawPiece, Trail = DrawTrail
    };

    /// <summary>
    /// Draw a few cells on top of each other. The honey runs down a bit further while the comb grows.
    /// </summary>
    private static void DrawComb(DashCanvas canvas) {
        const float size = 0.22f, side = size * 0.433f, row = size * 1.5f, bottom = 0.05f;
        (float X, float Y, bool IsFull)[] cells = [
            (-3f * side, bottom, true), (side, bottom, false), (-side, bottom + row, true),
            (side, bottom + 2f * row, false), (-side, bottom + 3f * row, true)
        ];

        // All lines come first, so there is only one around the whole comb
        foreach (var cell in cells) {
            canvas.Outlined(Line, 3f, WaxDark, WaxLight, GetCell(cell.X, cell.Y, size));
        }

        foreach (var cell in cells) {
            DrawCell(canvas, cell.X, cell.Y, size, cell.IsFull);
        }

        // The drop comes out of the cell at the top and hangs over its edge
        var end = canvas.Frame switch { 0 or 1 or 2 => 0.82f, 3 => 0.74f, 4 => 0.66f, _ => 0.6f };
        DrawDrop(canvas, -0.18f, 1.02f, end, 0.075f);
    }

    /// <summary>
    /// Draw a full cell, an empty one, or a drop.
    /// </summary>
    private static void DrawPiece(DashCanvas canvas) {
        if (canvas.Frame == 2) {
            DrawDrop(canvas, 0f, 0.32f, -0.12f, 0.16f);
            return;
        }

        var size = canvas.Frame == 0 ? 0.4f : 0.31f;
        canvas.Outlined(Line, 2.5f, WaxDark, WaxLight, GetCell(0f, 0f, size));
        DrawCell(canvas, 0f, 0f, size, canvas.Frame == 0);
    }

    /// <summary>
    /// Draw small drops that fly behind the player.
    /// </summary>
    private static void DrawTrail(DashCanvas canvas) {
        foreach (var (x, y, size, _) in canvas.Flow(6, 221)) {
            // The light is about three times as long as it is high
            float height = 0.065f * size, width = height * 0.34f;
            canvas.Outlined(new Paint(190, 92, 10), 1.5f, HoneyLight, HoneyDark,
                x - width, y, 0f, x, y + height, 0f, x + width * 2.4f, y, 1f, x, y - height, 0f);
        }
    }

    /// <summary>
    /// Draw the inside of a cell with honey or with a dark hole.
    /// </summary>
    private static void DrawCell(DashCanvas canvas, float x, float y, float size, bool isFull) {
        canvas.Shape(WaxDark, WaxLight, GetCell(x, y, size));
        if (isFull) {
            canvas.Outlined(Line.Mix(WaxDark, 0.5f), 1f, HoneyDark, HoneyLight, GetCell(x, y, size * 0.74f));
            canvas.Shape(Shine, Shine,
                x - size * 0.42f, y + size * 0.1f, 0f, x - size * 0.36f, y + size * 0.36f, 0f,
                x - size * 0.02f, y + size * 0.5f, 0f, x - size * 0.2f, y + size * 0.26f, 0f);
        } else {
            canvas.Shape(HoleLight, Hole, GetCell(x, y, size * 0.74f));
        }
    }

    /// <summary>
    /// Draw honey that runs down and ends in a drop.
    /// </summary>
    private static void DrawDrop(DashCanvas canvas, float x, float top, float y, float size) {
        canvas.Outlined(Line.Mix(WaxDark, 0.35f), 1.8f, HoneyDark, HoneyLight,
            x, y - size, 0f, x - size, y, 0f, x - size * 0.4f, y + size * 1.3f, 0f,
            x, top, 1f, x + size * 0.4f, y + size * 1.3f, 0f, x + size, y, 0f);
        canvas.Circle(Shine, x - size * 0.35f, y + size * 0.1f, size * 0.26f);
    }

    /// <summary>
    /// Get the six corners of a cell, with the one at the lower left first so that it is darker there.
    /// </summary>
    private static float[] GetCell(float x, float y, float size) {
        var points = new float[18];
        for (var i = 0; i < 6; i++) {
            var angle = (210 - 60 * i) * System.Math.PI / 180;
            points[i * 3] = x + size * (float) System.Math.Cos(angle);
            points[i * 3 + 1] = y + size * (float) System.Math.Sin(angle);
            points[i * 3 + 2] = 1f;
        }

        return points;
    }
}
