using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Frostbite: slim spikes of ice that stand in a bit of snow.
/// </summary>
internal static class FrostbiteDash {
    /// <summary>
    /// The colors of the ice, from the line around it to the snow.
    /// </summary>
    private static readonly Paint Line = new(22, 46, 108), Deep = new(30, 88, 176), Ice = new(150, 212, 246), Snow = new(244, 251, 255);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(50, 140, 255), LightCore = new Paint(170, 232, 255), Glow = new Paint(120, 200, 255),
        KeepsShape = true,
        Growth = canvas => {
            Spike(canvas, 0.17f, 0.1f, 0.09f, 0.56f);
            Spike(canvas, -0.05f, -0.03f, 0.13f, 1.22f);

            // The snow at the foot
            canvas.Outlined(Line, 1.5f, Ice, Snow,
                0.03f, -0.11f, 0f, -0.2f, -0.08f, 0f, -0.21f, 0f, 0f, -0.12f, 0.08f, 0f, 0f, 0.04f, 0f, 0.12f, 0.09f, 0f,
                0.24f, 0.01f, 0f, 0.23f, -0.08f, 0f);
        },
        Piece = canvas => {
            switch (canvas.Frame) {
                case 0:
                    Splinter(canvas, 0.46f, 0.12f);
                    break;
                case 1:
                    Flake(canvas, 0f, 0f, 0.27f, 0.27f, 0.2f, 5f);
                    break;
                default:
                    Splinter(canvas, 0.31f, -0.16f);
                    break;
            }
        },
        Trail = canvas => {
            foreach (var (x, y, size, angle) in canvas.Flow(6, 235)) {
                // 1 has about three times as many pixels to the side as it has up
                Flake(canvas, x, y, 0.02f * size, 0.06f * size, angle, 1.6f);
            }
        }
    };

    /// <summary>
    /// Draw an icicle that stands upside down, with a dark left side and a small shine.
    /// </summary>
    private static void Spike(DashCanvas canvas, float x, float tipX, float width, float height) {
        float At(float side, float y) => x + (tipX - x) * y + side * width;
        canvas.Outlined(Line, 2f, Ice, Snow,
            At(-1f, 0f), -0.05f, 1f, At(-0.8f, 0.3f), 0.3f * height, 0f, At(-0.4f, 0.65f), 0.65f * height, 0f, tipX, height, 1f,
            At(0.46f, 0.65f), 0.65f * height, 0f, At(0.8f, 0.3f), 0.3f * height, 0f, At(1f, 0f), -0.05f, 1f);
        canvas.Shape(Deep, Ice.Mix(Deep, 0.35f),
            At(-1f, 0f), -0.05f, 1f, At(-0.8f, 0.3f), 0.3f * height, 0f, At(-0.4f, 0.65f), 0.65f * height, 0f, tipX, height, 1f,
            At(-0.05f, 0.6f), 0.6f * height, 0f, At(-0.25f, 0.3f), 0.3f * height, 0f, At(-0.15f, 0f), -0.05f, 1f);
        canvas.Shape(Snow, Snow,
            At(0.45f, 0.2f), 0.2f * height, 1f, At(0.28f, 0.45f), 0.45f * height, 0f, At(0.15f, 0.7f), 0.7f * height, 1f,
            At(0.5f, 0.42f), 0.42f * height, 0f);
    }

    /// <summary>
    /// Draw a thin piece of ice that is as long as two times the given size.
    /// </summary>
    private static void Splinter(DashCanvas canvas, float size, float lean) {
        canvas.Outlined(Line, 1.5f, Ice, Snow,
            -lean, -size, 1f, -0.2f * size, -0.25f * size, 1f, lean, size, 1f, 0.26f * size, -0.1f * size, 1f);
        canvas.Shape(Deep, Ice, -lean, -size, 1f, -0.2f * size, -0.25f * size, 1f, lean, size, 1f, 0f, -0.2f * size, 1f);
    }

    /// <summary>
    /// Draw a snowflake with six arms.
    /// </summary>
    private static void Flake(DashCanvas canvas, float x, float y, float width, float height, float angle, float line) {
        void Arm(float turn, float from, float to, float side) {
            float sin = (float) System.Math.Sin(turn), cos = (float) System.Math.Cos(turn);
            canvas.Line(Snow, Snow, line, line * 0.7f,
                x + cos * from * width, y + sin * from * height,
                x + (cos * to - sin * side) * width, y + (sin * to + cos * side) * height);
        }

        for (var i = 0; i < 6; i++) {
            var turn = angle + i * (float) System.Math.PI / 3f;
            Arm(turn, 0f, 1f, 0f);
            Arm(turn, 0.5f, 0.8f, 0.32f);
            Arm(turn, 0.5f, 0.8f, -0.32f);
        }
    }
}
