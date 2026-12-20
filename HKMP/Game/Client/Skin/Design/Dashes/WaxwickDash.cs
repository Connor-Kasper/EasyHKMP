namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Waxwick: small candles, which are lit when the dash is charged.
/// </summary>
internal static class WaxwickDash {
    /// <summary>
    /// The number of the first picture in which the candles burn.
    /// </summary>
    private const int FirstLit = 3;

    private static readonly Paint Line = new(84, 36, 30), Shade = new(186, 122, 72), Wax = new(236, 190, 130), Pale = new(255, 236, 196),
        Flame = new(255, 124, 20), Core = new(255, 240, 160);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(255, 112, 14), LightCore = new Paint(255, 206, 96), Glow = new Paint(255, 160, 60),
        KeepsShape = true,
        Growth = DrawCandle,
        Piece = canvas => {
            switch (canvas.Frame) {
                case 0:
                    DrawLump(canvas);
                    break;
                case 1:
                    DrawFlame(canvas, -0.24f, 0.55f, 0.04f);
                    break;
                default:
                    DrawDrop(canvas);
                    break;
            }
        },
        Trail = canvas => {
            // The tips of the flames point away from the player. X is about three times as long as Y
            foreach (var (x, y, size, angle) in canvas.Flow(7)) {
                float length = 0.065f * size, width = 0.055f * size, bend = 0.025f * Sin(angle);
                canvas.Shape(Flame, Flame,
                    x - length * 0.3f, y, 0f, x, y + width, 0f, x + length * 0.45f, y + width * 0.6f, 0f, x + length, y + bend, 1f,
                    x + length * 0.45f, y - width * 0.6f, 0f, x, y - width, 0f);
                canvas.Shape(Core, Core,
                    x - length * 0.15f, y, 0f, x, y + width * 0.5f, 0f, x + length * 0.5f, y + bend * 0.3f, 1f, x, y - width * 0.5f, 0f);
            }
        }
    };

    private static float Sin(double value) => (float) System.Math.Sin(value);

    /// <summary>
    /// Draw a candle with a wick, and a flame if it burns.
    /// </summary>
    private static void DrawCandle(DashCanvas canvas) {
        var isLit = canvas.Frame >= FirstLit;
        canvas.Line(Line, Line, 4f, 3.5f, 0f, 0.74f, 0.005f, 0.88f, isLit ? 0.01f : 0.05f, isLit ? 0.95f : 1.04f);
        if (isLit) {
            DrawFlame(canvas, 0.82f, 0.46f, 0.03f * Sin(canvas.Frame * 2.2));
        }

        canvas.Outlined(Line, 2.5f, Wax, Wax.Mix(Pale, 0.4f),
            -0.14f, -0.06f, 1f, -0.14f, 0.7f, 1f, 0.14f, 0.7f, 1f, 0.15f, -0.06f, 1f);
        canvas.Shape(Shade, Shade, -0.14f, -0.06f, 1f, -0.14f, 0.7f, 1f, -0.05f, 0.7f, 1f, -0.04f, -0.06f, 1f);

        // The melted top, which runs down at the sides
        canvas.Outlined(Line, 2f, Pale, Pale.Mix(Wax, 0.5f),
            -0.1f, 0.81f, 0f, 0.02f, 0.77f, 0f, 0.12f, 0.8f, 0f, 0.175f, 0.7f, 0f, 0.175f, 0.35f, 0f, 0.13f, 0.27f, 0f, 0.085f, 0.36f, 0f,
            0.07f, 0.55f, 0f, 0.03f, 0.6f, 0f, -0.01f, 0.52f, 0f, -0.05f, 0.53f, 0f, -0.07f, 0.58f, 0f, -0.09f, 0.45f, 0f,
            -0.135f, 0.39f, 0f, -0.175f, 0.47f, 0f, -0.175f, 0.7f, 0f);
    }

    /// <summary>
    /// Draw a flame with a lighter middle.
    /// </summary>
    private static void DrawFlame(DashCanvas canvas, float y, float height, float bend) {
        var w = height * 0.32f;
        canvas.Outlined(new Paint(190, 60, 10), 1.5f, Flame, new Paint(255, 176, 50),
            0f, y, 0f, -w, y + height * 0.3f, 0f, -w * 0.5f, y + height * 0.62f, 0f, bend, y + height, 1f,
            w * 0.6f, y + height * 0.6f, 0f, w, y + height * 0.3f, 0f);
        canvas.Shape(Core, Core,
            0f, y + height * 0.06f, 0f, -w * 0.5f, y + height * 0.28f, 0f, bend * 0.5f, y + height * 0.65f, 1f,
            w * 0.5f, y + height * 0.28f, 0f);
    }

    /// <summary>
    /// Draw a lump of wax that has run down.
    /// </summary>
    private static void DrawLump(DashCanvas canvas) {
        canvas.Outlined(Line, 2f, Wax, Pale,
            -0.07f, -0.36f, 0f, -0.14f, -0.27f, 0f, -0.16f, -0.07f, 0f, -0.29f, 0.04f, 0f, -0.27f, 0.22f, 0f,
            0f, 0.27f, 0f, 0.25f, 0.23f, 0f, 0.29f, 0.05f, 0f, 0.14f, -0.04f, 0f, 0.02f, -0.11f, 0f, 0f, -0.29f, 0f);
        canvas.Shape(Shade, Wax,
            -0.07f, -0.34f, 0f, -0.13f, -0.27f, 0f, -0.14f, -0.05f, 0f, -0.27f, 0.05f, 0f, -0.25f, 0.18f, 0f,
            -0.13f, 0.07f, 0f, -0.07f, -0.11f, 0f);
    }

    /// <summary>
    /// Draw a drop of wax.
    /// </summary>
    private static void DrawDrop(DashCanvas canvas) {
        canvas.Outlined(Line, 2f, Wax, Pale,
            -0.02f, -0.18f, 0f, -0.13f, -0.08f, 0f, -0.07f, 0.06f, 0f, 0.05f, 0.22f, 1f, 0.09f, 0.04f, 0f, 0.11f, -0.1f, 0f);
        canvas.Shape(Shade, Wax,
            -0.02f, -0.17f, 0f, -0.12f, -0.08f, 0f, -0.06f, 0.05f, 0f, 0.03f, 0.17f, 1f, -0.03f, -0.03f, 0f, 0.03f, -0.14f, 0f);
    }
}
