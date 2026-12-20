// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// How the health masks of a built-in character differ from the normal ones: a thin colored edge, and for most a small mark.
/// They stay white, so that the health is still seen at a glance.
/// </summary>
internal class MaskLook(Paint top, Paint bottom, Action<MaskCanvas> draw) {
    private static readonly Paint White = new(255, 255, 255);

    /// <summary>
    /// The looks by the names of the characters in <see cref="SkinDesigns"/>.
    /// </summary>
    private static readonly Dictionary<string, MaskLook> Looks = new() {
        ["Ember"] = new MaskLook(new Paint(255, 176, 60), new Paint(206, 36, 30), canvas => canvas.Fill(new Paint(250, 112, 34),
            0f, 0.78f, 0.12f, 0.5f, 0.22f, 0.28f, 0.1f, 0.06f, 0f, 0f, -0.1f, 0.06f, -0.22f, 0.28f, -0.14f, 0.42f, -0.06f, 0.5f)),
        ["Frostbite"] = new MaskLook(new Paint(160, 226, 255), new Paint(90, 160, 236), canvas => {
            foreach (var side in new[] { -1f, 1f }) {
                canvas.Fill(new Paint(132, 208, 250), 0f, 1f, side * 0.14f, 0.38f, side * 0.28f, 0.66f, side * 0.44f, 0.3f, side * 0.6f, 0.52f, side * 0.9f, 0.2f, side * 1f, 1f);
            }
        }),
        ["Sporeling"] = new MaskLook(new Paint(206, 64, 84), new Paint(90, 176, 160), canvas => {
            canvas.Fill(new Paint(216, 76, 94), -1f, 1f, 1f, 1f, 1f, 0.42f, 0.5f, 0.35f, 0f, 0.33f, -0.5f, 0.35f, -1f, 0.42f);
            canvas.Dot(White, -0.08f, 0.64f, 0.15f);
            canvas.Dot(White, 0.42f, 0.55f, 0.1f);
            canvas.Dot(White, -0.5f, 0.52f, 0.09f);
        }),
        ["Mossling"] = new MaskLook(new Paint(110, 178, 66), new Paint(60, 124, 60), canvas => {
            canvas.Fill(new Paint(112, 180, 70), 0f, 0.1f, 0.06f, 0.36f, 0.22f, 0.6f, 0.5f, 0.72f, 0.5f, 0.42f, 0.32f, 0.2f);
            canvas.Fill(new Paint(74, 140, 62), 0f, 0.1f, -0.06f, 0.36f, -0.22f, 0.6f, -0.5f, 0.72f, -0.5f, 0.42f, -0.32f, 0.2f);
        }),
        ["Foxfire"] = new MaskLook(new Paint(240, 124, 40), new Paint(246, 160, 84), canvas => {
            canvas.Fill(new Paint(240, 128, 46), 0f, 1f, -0.12f, 0.7f, -0.34f, 0.46f, -0.8f, 0.3f, -1f, 1f);
            canvas.Fill(new Paint(240, 128, 46), 0.24f, 1f, 0.36f, 0.7f, 0.56f, 0.46f, 1f, 0.3f, 1f, 1f);
        }),
        ["Shadeborn"] = new MaskLook(new Paint(150, 100, 236), new Paint(84, 50, 160), canvas => canvas.Fill(new Paint(120, 76, 206),
            0f, 0.82f, 0.13f, 0.4f, 0f, 0f, -0.13f, 0.4f)),
        ["Gilded"] = new MaskLook(new Paint(255, 206, 74), new Paint(222, 158, 34), canvas => {
            canvas.Fill(new Paint(236, 176, 48), 0f, 0.8f, 0.3f, 0.42f, 0f, 0.04f, -0.3f, 0.42f);
            canvas.Fill(new Paint(222, 36, 68), 0f, 0.62f, 0.16f, 0.42f, 0f, 0.22f, -0.16f, 0.42f);
        }),
        ["Stargazer"] = new MaskLook(new Paint(70, 72, 176), new Paint(130, 96, 206), canvas => canvas.Fill(new Paint(240, 184, 50),
            0f, 0.86f, 0.09f, 0.51f, 0.42f, 0.42f, 0.09f, 0.33f, 0f, -0.02f, -0.09f, 0.33f, -0.42f, 0.42f, -0.09f, 0.51f)),
        ["Honeyguard"] = new MaskLook(new Paint(250, 184, 40), new Paint(226, 150, 30), canvas => {
            foreach (var side in new[] { -1f, 1f }) {
                canvas.Fill(new Paint(96, 58, 30), side * 0.16f, 1f, side * 0.4f, 1f, side * 0.3f, 0.2f, side * 0.18f, 0.2f);
            }
        }),
        ["Waxwick"] = new MaskLook(new Paint(244, 176, 78), new Paint(214, 160, 96), canvas => canvas.Fill(new Paint(248, 206, 132),
            -1f, 1f, 1f, 1f, 1f, 0.36f, 0.82f, 0.24f, 0.68f, 0.5f, 0.5f, 0.54f, 0.36f, 0.3f, 0.2f, 0.52f, 0.06f, 0.56f, -0.1f, 0.06f, -0.28f, 0.1f,
            -0.36f, 0.5f, -0.5f, 0.46f, -0.6f, 0.2f, -0.72f, 0.2f, -1f, 0.4f)),
        ["Needle"] = new MaskLook(new Paint(198, 36, 66), new Paint(150, 24, 54), canvas => {
            foreach (var side in new[] { -1f, 1f }) {
                canvas.Fill(new Paint(198, 36, 66), side * 1f, 0.5f, side * 1f, 0.34f, side * 0.4f, 0.32f, side * 0.36f, 0.4f);
            }
        }),
        ["Thornrose"] = new MaskLook(new Paint(240, 104, 150), new Paint(84, 150, 84), canvas => {
            for (var i = 0; i < 5; i++) {
                var angle = i * 1.2566f + 1.5708f;
                canvas.Dot(new Paint(240, 104, 150), 0.22f * (float) System.Math.Cos(angle), 0.46f + 0.18f * (float) System.Math.Sin(angle), 0.15f);
            }

            canvas.Dot(new Paint(176, 34, 84), 0f, 0.46f, 0.12f);
        })
    };

    /// <summary>
    /// Get the look of the masks of a character.
    /// </summary>
    /// <param name="name">The name of the character.</param>
    /// <returns>The look, or null if the masks are the normal ones.</returns>
    public static MaskLook Get(string name) => Looks.TryGetValue(name, out var look) ? look : null;

    /// <summary>
    /// Draw this look onto a picture of a mask.
    /// </summary>
    /// <param name="pixels">The colors of the pixels with transparency, from the bottom to the top.</param>
    /// <param name="size">The width and height of the picture.</param>
    public void Draw(byte[] pixels, int size) {
        var canvas = new MaskCanvas(pixels, size);
        draw.Invoke(canvas);
        canvas.Edge(top, bottom);
    }
}

/// <summary>
/// A picture of a health mask to draw on. The mask reaches from about -1 to 1 in both directions. Its black outline and eyes
/// stay as they are, and its shading is kept.
/// </summary>
internal class MaskCanvas(byte[] pixels, int size) {
    /// <summary>
    /// Half of the size of the mask in parts of the picture.
    /// </summary>
    private const float HalfWidth = 0.275f, HalfHeight = 0.345f;

    /// <summary>
    /// Where the colored edge ends, in parts of the picture from the outside of the mask. It starts with the black outline.
    /// </summary>
    private const float EdgeEnd = 0.068f, EdgeFade = 0.012f;

    /// <summary>
    /// Color the edge of the mask inside its outline.
    /// </summary>
    public void Edge(Paint top, Paint bottom) {
        var distances = GetDistances();
        for (var y = 0; y < size; y++) {
            var color = bottom.Mix(top, ((y + 0.5f) / size - 0.5f) / HalfHeight * 0.5f + 0.5f);
            for (var x = 0; x < size; x++) {
                Paint(y * size + x, color, (EdgeEnd - distances[y * size + x] / size) / EdgeFade + 0.5f);
            }
        }
    }

    /// <summary>
    /// Draw a round dot. Its size is in the same unit as the height.
    /// </summary>
    public void Dot(Paint color, float x, float y, float radius) {
        var points = new float[24];
        for (var i = 0; i < 12; i++) {
            points[i * 2] = x + radius * (float) System.Math.Cos(i * System.Math.PI / 6) * HalfHeight / HalfWidth;
            points[i * 2 + 1] = y + radius * (float) System.Math.Sin(i * System.Math.PI / 6);
        }

        Fill(color, points);
    }

    /// <summary>
    /// Fill a shape.
    /// </summary>
    /// <param name="color">The color.</param>
    /// <param name="points">The positions of its corners, two numbers for each.</param>
    public void Fill(Paint color, params float[] points) {
        const int samples = 3;
        float left = 1f, right = -1f, below = 1f, above = -1f;
        for (var i = 0; i < points.Length; i += 2) {
            left = System.Math.Min(left, points[i]);
            right = System.Math.Max(right, points[i]);
            below = System.Math.Min(below, points[i + 1]);
            above = System.Math.Max(above, points[i + 1]);
        }

        var lastX = System.Math.Min(size - 1, (int) ((right * HalfWidth + 0.5f) * size));
        var lastY = System.Math.Min(size - 1, (int) ((above * HalfHeight + 0.5f) * size));
        for (var y = System.Math.Max(0, (int) ((below * HalfHeight + 0.5f) * size)); y <= lastY; y++) {
            for (var x = System.Math.Max(0, (int) ((left * HalfWidth + 0.5f) * size)); x <= lastX; x++) {
                if (pixels[(y * size + x) * 4 + 3] == 0) {
                    continue;
                }

                var count = 0;
                for (var i = 0; i < samples * samples; i++) {
                    if (IsInside(points,
                            ((x + (i % samples + 0.5f) / samples) / size - 0.5f) / HalfWidth,
                            ((y + (i / samples + 0.5f) / samples) / size - 0.5f) / HalfHeight)) {
                        count++;
                    }
                }

                Paint(y * size + x, color, (float) count / (samples * samples));
            }
        }
    }

    private static bool IsInside(float[] points, float x, float y) {
        var isInside = false;
        for (int i = 0, j = points.Length - 2; i < points.Length; j = i, i += 2) {
            if (points[i + 1] > y != points[j + 1] > y &&
                x < (points[j] - points[i]) * (y - points[i + 1]) / (points[j + 1] - points[i + 1]) + points[i]) {
                isInside = !isInside;
            }
        }

        return isInside;
    }

    /// <summary>
    /// Color one pixel, as far as it is not part of the outline or the eyes.
    /// </summary>
    private void Paint(int index, Paint color, float part) {
        index *= 4;
        if (part <= 0f || pixels[index + 3] == 0) {
            return;
        }

        // The white of the mask is the brightest, and everything drawn so far is based on it
        var brightness = System.Math.Max(pixels[index], System.Math.Max(pixels[index + 1], pixels[index + 2])) / 235f;
        part = System.Math.Min(1f, part) * System.Math.Max(0f, System.Math.Min(1f, (brightness - 0.15f) / 0.45f));
        pixels[index] = Mix(pixels[index], color.Red * brightness, part);
        pixels[index + 1] = Mix(pixels[index + 1], color.Green * brightness, part);
        pixels[index + 2] = Mix(pixels[index + 2], color.Blue * brightness, part);
    }

    private static byte Mix(byte from, float to, float part) =>
        (byte) System.Math.Max(0f, System.Math.Min(255f, from + (to - from) * part));

    /// <summary>
    /// Get how far each pixel is from the outside of the mask, in pixels.
    /// </summary>
    private float[] GetDistances() {
        var distances = new float[size * size];
        for (var i = 0; i < distances.Length; i++) {
            distances[i] = pixels[i * 4 + 3] < 128 ? 0f : size;
        }

        for (var i = size + 1; i < distances.Length - size - 1; i++) {
            Reach(i, -1, -size);
        }

        for (var i = distances.Length - size - 2; i > size; i--) {
            Reach(i, 1, size);
        }

        return distances;

        void Reach(int i, int beside, int below) {
            const float diagonal = 1.4142f;
            distances[i] = System.Math.Min(
                System.Math.Min(distances[i], System.Math.Min(distances[i + beside], distances[i + below]) + 1f),
                System.Math.Min(distances[i + below + 1], distances[i + below - 1]) + diagonal
            );
        }
    }
}
