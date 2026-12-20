namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Sporeling. Mushrooms like its cap grow instead of crystals, and spores fly in the light.
/// </summary>
internal static class SporelingDash {
    private static readonly Paint Line = new(46, 14, 32), CapDark = new(138, 34, 66), Cap = new(214, 66, 86), CapLight = new(240, 104, 108),
        Cream = new(252, 238, 214), CreamDark = new(184, 146, 138), Teal = new(40, 190, 160), TealLight = new(190, 255, 226);

    public static DashDesign Get() => new() {
        LightEdge = new Paint(30, 190, 156), LightCore = new Paint(190, 255, 222), Glow = new Paint(130, 250, 208),
        KeepsShape = true,
        Growth = DrawMushroom,
        Piece = DrawPiece,
        Trail = canvas => {
            foreach (var (x, y, size, _) in canvas.Flow(7, 2)) {
                DrawSpore(canvas, x, y, 0.06f * size * size);
            }
        }
    };

    private static void DrawMushroom(DashCanvas canvas) {
        // The stem, with its dark side on the left and the shadow of the cap
        canvas.Outlined(Line, 2f, Cream, Cream,
            -0.11f, -0.06f, 1f, -0.075f, 0.3f, 0f, -0.06f, 0.75f, 1f, 0.07f, 0.75f, 1f, 0.075f, 0.3f, 0f, 0.12f, -0.06f, 1f);
        canvas.Shape(CreamDark, CreamDark,
            -0.11f, -0.06f, 1f, -0.075f, 0.3f, 0f, -0.06f, 0.75f, 1f, 0f, 0.75f, 1f, -0.025f, 0.3f, 0f, -0.03f, -0.06f, 1f);
        canvas.Shape(CreamDark, CreamDark, -0.06f, 0.7f, 1f, 0.07f, 0.7f, 1f, 0.065f, 0.56f, 1f, 0f, 0.6f, 0f, -0.06f, 0.54f, 1f);
        DrawCap(canvas, 0f, 0.66f, 0.34f, 0.46f, canvas.Frame > 2);
    }

    /// <summary>
    /// Draw a cap with its spots, with the middle of its lower edge at the given place. The shine makes colors pale, so a cap that
    /// shines starts with stronger ones.
    /// </summary>
    private static void DrawCap(DashCanvas canvas, float x, float y, float width, float height, bool shines = false) {
        Paint dark = shines ? new Paint(128, 0, 38) : CapDark, middle = shines ? new Paint(226, 10, 40) : Cap;
        var light = shines ? new Paint(255, 56, 62) : CapLight;
        float X(float value) => x + value * width;
        float Y(float value) => y + value * height;
        canvas.Outlined(Line, 2.2f, middle, light,
            X(-0.98f), Y(0.06f), 0f, X(-0.82f), Y(0.6f), 0f, X(-0.4f), Y(0.95f), 0f, X(0.05f), Y(1.04f), 0f, X(0.5f), Y(0.92f), 0f,
            X(0.86f), Y(0.56f), 0f, X(0.98f), Y(0.06f), 0f, X(0.5f), Y(0f), 0f, X(0f), Y(0.04f), 0f, X(-0.5f), Y(0f), 0f);
        canvas.Shape(dark, dark,
            X(-0.98f), Y(0.06f), 0f, X(-0.82f), Y(0.6f), 0f, X(-0.4f), Y(0.95f), 0f, X(-0.5f), Y(0.6f), 0f, X(-0.45f), Y(0.28f), 0f,
            X(0.2f), Y(0.17f), 0f, X(0.94f), Y(0.14f), 0f, X(0.5f), Y(0f), 0f, X(0f), Y(0.04f), 0f, X(-0.5f), Y(0f), 0f);
        canvas.Circle(Cream, X(0.1f), Y(0.62f), 0.27f * width);
        canvas.Circle(Cream, X(-0.58f), Y(0.42f), 0.18f * width);
        canvas.Circle(Cream, X(0.68f), Y(0.38f), 0.16f * width);
    }

    private static void DrawPiece(DashCanvas canvas) {
        if (canvas.Frame == 2) {
            DrawSpore(canvas, 0f, 0f, 0.16f);
            return;
        }

        if (canvas.Frame == 0) {
            canvas.Outlined(Line, 2f, CreamDark, Cream, -0.09f, -0.38f, 0f, -0.07f, 0.05f, 1f, 0.07f, 0.05f, 1f, 0.09f, -0.38f, 0f);
            DrawCap(canvas, 0f, -0.04f, 0.36f, 0.42f);
        } else {
            DrawCap(canvas, 0f, -0.16f, 0.32f, 0.36f);
        }
    }

    private static void DrawSpore(DashCanvas canvas, float x, float y, float radius) {
        canvas.Light(Teal, x, y, radius * 2.6f, 1f);
        canvas.Light(Teal, x, y, radius * 1.7f, 1f);
        canvas.Circle(TealLight, TealLight.Mix(Teal, 0.5f), x, y, radius * 0.6f);
    }
}
