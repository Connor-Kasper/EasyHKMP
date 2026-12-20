using System;

namespace Hkmp.Game.Client.Skin.Design.Dashes;

/// <summary>
/// The crystal dash of Foxfire: deep blue crystals with a ghost flame inside.
/// </summary>
internal static class FoxfireDash {
    public static DashDesign Get() {
        Paint night = new(6, 20, 96), dark = new(10, 44, 168), middle = new(24, 100, 236), light = new(140, 206, 255);
        Paint flame = new(96, 190, 255), heart = new(226, 250, 255);
        return new DashDesign {
            LightEdge = new Paint(28, 88, 255), LightCore = new Paint(120, 200, 255), Glow = new Paint(70, 150, 255),
            Growth = canvas => {
                canvas.Crystal(night, dark.Mix(middle, 0.5f), light);

                // The flame leans to another side in each picture, so it flickers
                var side = canvas.Frame % 2 == 0 ? 1f : -1f;
                canvas.Light(flame, 0f, 0.3f, 0.2f, 0.6f);
                canvas.Clear(0.75f, flame, middle, GetFlame(0.1f * side, 0.07f, 0.8f));
                canvas.Shape(heart, flame, GetFlame(0.06f * side, 0.11f, 0.48f));
            },
            Piece = canvas => {
                // Thin splinters, each with another length and direction
                var (size, turn) = canvas.Frame switch { 0 => (0.44f, -0.25f), 1 => (0.36f, 0.35f), _ => (0.27f, 0.05f) };
                float sin = (float) System.Math.Sin(turn) * size, cos = (float) System.Math.Cos(turn) * size;
                float[] Turn(params float[] points) {
                    for (var i = 0; i < points.Length; i += 3) {
                        float x = points[i], y = points[i + 1];
                        points[i] = x * cos - y * sin;
                        points[i + 1] = x * sin + y * cos;
                    }

                    return points;
                }

                canvas.Shape(middle, light, Turn(-0.05f, -1f, 1f, -0.32f, 0.25f, 1f, 0.05f, 1f, 1f, 0.32f, 0.05f, 1f));
                canvas.Shape(night, dark, Turn(-0.05f, -1f, 1f, -0.32f, 0.25f, 1f, 0.05f, 1f, 1f, -0.06f, 0.1f, 1f));
                canvas.Shape(flame, heart, Turn(-0.02f, -0.5f, 1f, -0.06f, 0.1f, 1f, 0.05f, 0.85f, 1f, 0.1f, 0.08f, 1f));
            },
            Trail = canvas => {
                foreach (var (x, y, size, angle) in canvas.Flow(6, 275)) {
                    // Small where it comes and where it goes
                    var part = size * (float) System.Math.Sqrt(System.Math.Sin(System.Math.PI * System.Math.Min(1f, System.Math.Max(0f, (x - 0.1f) / 0.8f))));
                    float height = 0.06f * part, length = 0.085f * part, wave = 0.5f * height * (float) System.Math.Sin(angle);
                    canvas.Outlined(dark, 2f * part, flame, middle, GetSpark(x, y, length, height, wave));
                    canvas.Shape(heart, heart, GetSpark(x + 0.003f, y, length * 0.5f, height * 0.5f, wave * 0.5f));
                }
            }
        };
    }

    /// <summary>
    /// Get the corners of a flame in a crystal, with a round bottom, a bent tip and a small second tip at its side.
    /// </summary>
    /// <param name="width">Half of its width, or less than 0 if it bends to the other side.</param>
    /// <param name="y">Where it starts.</param>
    /// <param name="height">Its height.</param>
    private static float[] GetFlame(float width, float y, float height) {
        const float x = 0.01f;
        return [
            x, y, 0f, x - width, y + height * 0.2f, 0f, x - width * 0.75f, y + height * 0.45f, 0f, x - width * 0.1f, y + height * 0.7f, 0f,
            x - width * 0.2f, y + height, 1f, x + width * 0.6f, y + height * 0.68f, 0f, x + width * 0.45f, y + height * 0.45f, 0f,
            x + width * 1.05f, y + height * 0.56f, 1f, x + width, y + height * 0.2f, 0f
        ];
    }

    /// <summary>
    /// Get the corners of a flame in the light. Its tail goes to the back.
    /// </summary>
    private static float[] GetSpark(float x, float y, float length, float height, float wave) => [
        x, y, 0f, x + length * 0.2f, y + height, 0f, x + length * 0.55f, y + height * 0.45f + wave * 0.5f, 0f, x + length, y + wave, 1f,
        x + length * 0.55f, y - height * 0.45f + wave * 0.5f, 0f, x + length * 0.2f, y - height, 0f
    ];
}
