using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Mossling: a young plant with pointed leaves.
/// </summary>
internal static class MosslingDash {
    private static readonly Paint Line = new(8, 32, 22), Dark = new(16, 66, 38), Green = new(72, 144, 54),
        Light = new(164, 214, 84), Rib = new(220, 242, 150);

    /// <summary>
    /// The light behind the player is wider than it is high by this much.
    /// </summary>
    private const float TrailShape = 2.3f / 6.8f;

    public static DashDesign Get() => new() {
        LightEdge = new Paint(60, 185, 45), LightCore = new Paint(190, 245, 105), Glow = new Paint(150, 230, 85),
        KeepsShape = true,
        Growth = canvas => {
            // The leaves at the back are darker
            Leaf(canvas, -0.03f, -0.06f, -0.34f, 0.84f, 0.115f, -0.13f, 2f, 0.35f);
            Leaf(canvas, 0.03f, -0.06f, 0.42f, 0.68f, 0.11f, 0.14f, 2f, 0.35f);
            Leaf(canvas, 0f, -0.08f, -0.03f, 1.28f, 0.145f, 0.06f, 2f, 0f);
        },
        Piece = canvas => {
            switch (canvas.Frame) {
                case 0: Leaf(canvas, -0.2f, -0.36f, 0.4f, 0.84f, 0.17f, 0.1f, 2f, 0f); break;
                case 1: Leaf(canvas, 0.16f, -0.3f, -0.35f, 0.66f, 0.15f, -0.14f, 2f, 0f); break;
                default: Leaf(canvas, -0.06f, -0.24f, 0.15f, 0.48f, 0.13f, 0.08f, 2f, 0.2f); break;
            }
        },
        Trail = canvas => {
            foreach (var (x, y, size, angle) in canvas.Flow(7, 569)) {
                var length = 0.12f * size;
                Leaf(
                    canvas, x - (float) System.Math.Sin(angle) * length / 2f * TrailShape, y - (float) System.Math.Cos(angle) * length / 2f,
                    angle, length, 0.25f * length, 0.1f * length, 1f, 0f, TrailShape
                );
            }
        }
    };

    /// <summary>
    /// Draw a leaf with a dark and a light side.
    /// </summary>
    /// <param name="canvas">The canvas to draw on.</param>
    /// <param name="x">Where the leaf starts.</param>
    /// <param name="y">The height at which it starts.</param>
    /// <param name="angle">How far it leans to the right, in radians.</param>
    /// <param name="length">The length.</param>
    /// <param name="width">Half of the width.</param>
    /// <param name="bend">How far the tip bends to the right.</param>
    /// <param name="line">The width of the line around it in pixels.</param>
    /// <param name="shade">How much darker it is.</param>
    /// <param name="shape">What to multiply the width with if X and Y have different sizes.</param>
    private static void Leaf(
        DashCanvas canvas, float x, float y, float angle, float length, float width, float bend, float line, float shade, float shape = 1f
    ) {
        float sin = (float) System.Math.Sin(angle), cos = (float) System.Math.Cos(angle);
        float[] At(float along, float side) {
            float up = along * length, right = side * width + bend * along * along;
            return [x + (right * cos + up * sin) * shape, y + up * cos - right * sin];
        }

        float[] Corner(float along, float side, float sharp) => [..At(along, side), sharp];

        float[] start = Corner(0f, 0f, 1f), tip = Corner(1f, 0f, 1f);
        float[] left = [..Corner(0.2f, -0.62f, 0f), ..Corner(0.45f, -1f, 0f), ..Corner(0.75f, -0.6f, 0f)];
        float[] right = [..Corner(0.75f, 0.6f, 0f), ..Corner(0.45f, 1f, 0f), ..Corner(0.2f, 0.62f, 0f)];
        float[] middle = [..Corner(0.66f, 0f, 0f), ..Corner(0.33f, 0f, 0f)];
        canvas.Outlined(Line, line, Green.Mix(Dark, shade), Light.Mix(Dark, shade), [..start, ..left, ..tip, ..right]);
        canvas.Shape(Dark.Mix(Line, shade), Green.Mix(Dark, 0.25f + shade), [..start, ..left, ..tip, ..middle]);
        canvas.Line(
            Rib.Mix(Green, shade + 0.15f), Rib.Mix(Green, shade), line * 1.5f, line * 0.5f,
            [..At(0.04f, 0f), ..At(0.5f, 0f), ..At(0.9f, 0f)]
        );
    }
}
