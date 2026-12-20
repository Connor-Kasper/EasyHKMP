using System;
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Draws shapes onto a picture of the crystal dash.
/// </summary>
internal class DashCanvas {
    private readonly byte[] _pixels;
    private readonly int _width, _height;

    /// <summary>
    /// The pixel that is at 0, and how many pixels 1 has in each direction.
    /// </summary>
    private readonly float _x, _y, _scaleX, _scaleY;

    /// <summary>
    /// How much of everything is seen.
    /// </summary>
    private readonly float _opacity;

    /// <summary>
    /// The number of the picture, if there are several.
    /// </summary>
    public int Frame { get; }

    /// <summary>
    /// The size of 1 in pixels, so round things can be round although X and Y can have different sizes.
    /// </summary>
    private float Size => System.Math.Min(System.Math.Abs(_scaleX), System.Math.Abs(_scaleY));

    /// <param name="pixels">The pixels as red, green, blue and opacity, with the lowest row first.</param>
    /// <param name="width">The width of the picture.</param>
    /// <param name="height">The height of the picture.</param>
    /// <param name="x">The pixel that is at 0.</param>
    /// <param name="y">The row that is at 0.</param>
    /// <param name="scaleX">The number of pixels from 0 to 1, or less than 0 if X goes to the left.</param>
    /// <param name="scaleY">The number of rows from 0 to 1.</param>
    /// <param name="frame">The number of the picture.</param>
    /// <param name="opacity">How much of everything is seen.</param>
    public DashCanvas(
        byte[] pixels, int width, int height, float x, float y, float scaleX, float scaleY, int frame, float opacity = 1f
    ) {
        _pixels = pixels;
        _width = width;
        _height = height;
        _x = x;
        _y = y;
        _scaleX = scaleX;
        _scaleY = scaleY;
        Frame = frame;
        _opacity = opacity;
    }

    /// <summary>
    /// Draw a smooth shape.
    /// </summary>
    /// <param name="color">The color at the first corner.</param>
    /// <param name="tip">The color at the corner that is the farthest away from the first one.</param>
    /// <param name="points">The corners, each as X, Y, and 1 if it is sharp or 0 if it is round.</param>
    public void Shape(Paint color, Paint tip, params float[] points) => Draw(color, tip, null, 0f, 1f, points);

    /// <summary>
    /// The same with a line around it, which is as wide as the given number of pixels. The outlines of the game have 2 to 3.
    /// </summary>
    public void Outlined(Paint line, float width, Paint color, Paint tip, params float[] points) =>
        Draw(color, tip, line, width, 1f, points);

    /// <summary>
    /// Draw a smooth shape of which something behind it is still seen.
    /// </summary>
    public void Clear(float opacity, Paint color, Paint tip, params float[] points) => Draw(color, tip, null, 0f, opacity, points);

    /// <summary>
    /// Draw a round shape.
    /// </summary>
    public void Circle(Paint color, float x, float y, float radius) => Circle(color, color, x, y, radius);

    /// <summary>
    /// Draw a round shape with another color at its edge.
    /// </summary>
    public void Circle(Paint middle, Paint edge, float x, float y, float radius) {
        float pixelX = _x + x * _scaleX, pixelY = _y + y * _scaleY, size = radius * Size;
        ForEach(pixelX, pixelY, size + 1f, (i, distance) => {
            var part = System.Math.Min(1f, size + 0.5f - distance);
            if (part > 0f) {
                SkinArtist.Blend(_pixels, i, middle.Mix(edge, distance / System.Math.Max(1f, size)), part * _opacity);
            }
        });
    }

    /// <summary>
    /// Draw a light that gets weaker to the outside.
    /// </summary>
    public void Light(Paint color, float x, float y, float radius, float strength) {
        float pixelX = _x + x * _scaleX, pixelY = _y + y * _scaleY, size = radius * Size;
        ForEach(pixelX, pixelY, size, (i, distance) => {
            var part = 1f - distance / size;
            if (part > 0f) {
                SkinArtist.Blend(_pixels, i, color, part * part * strength * _opacity);
            }
        });
    }

    /// <summary>
    /// Draw a line through points, each as X and Y, that gets thinner to its end.
    /// </summary>
    /// <param name="color">The color at the start.</param>
    /// <param name="tip">The color at the end.</param>
    /// <param name="start">The width at the start in pixels.</param>
    /// <param name="end">The width at the end in pixels.</param>
    /// <param name="points">The points.</param>
    public void Line(Paint color, Paint tip, float start, float end, params float[] points) {
        const int steps = 8;
        var count = points.Length / 2;
        (float X, float Y) At(int i) {
            i = System.Math.Max(0, System.Math.Min(count - 1, i));
            return (_x + points[i * 2] * _scaleX, _y + points[i * 2 + 1] * _scaleY);
        }

        var line = new List<(float X, float Y)>();
        for (var i = 0; i < count - 1; i++) {
            (float X, float Y) a = At(i - 1), b = At(i), c = At(i + 1), d = At(i + 2);
            for (var step = 0; step < steps; step++) {
                float t = step / (float) steps, t2 = t * t, t3 = t2 * t;
                float Get(float p0, float p1, float p2, float p3) =>
                    0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
                line.Add((Get(a.X, b.X, c.X, d.X), Get(a.Y, b.Y, c.Y, d.Y)));
            }
        }

        line.Add(At(count - 1));
        var margin = System.Math.Max(start, end) / 2f + 1f;
        int minX = (int) System.Math.Max(0, line.Min(p => p.X) - margin), maxX = (int) System.Math.Min(_width - 1, line.Max(p => p.X) + margin + 1);
        int minY = (int) System.Math.Max(0, line.Min(p => p.Y) - margin), maxY = (int) System.Math.Min(_height - 1, line.Max(p => p.Y) + margin + 1);
        for (var y = minY; y <= maxY; y++) {
            for (var x = minX; x <= maxX; x++) {
                float best = -1000f, where = 0f;
                for (var i = 0; i + 1 < line.Count; i++) {
                    var a = line[i];
                    var b = line[i + 1];
                    float bx = b.X - a.X, by = b.Y - a.Y, length = bx * bx + by * by;
                    var t = length > 0f ? Limit(((x - a.X) * bx + (y - a.Y) * by) / length) : 0f;
                    float dx = x - a.X - bx * t, dy = y - a.Y - by * t, position = (i + t) / (line.Count - 1);
                    var inside = (start + (end - start) * position) / 2f - (float) System.Math.Sqrt(dx * dx + dy * dy);
                    if (inside > best) {
                        best = inside;
                        where = position;
                    }
                }

                if (best > -0.5f) {
                    SkinArtist.Blend(_pixels, (y * _width + x) * 4, color.Mix(tip, where), Limit(best + 0.5f) * _opacity);
                }
            }
        }
    }

    /// <summary>
    /// Draw a crystal like those of the game in other colors.
    /// </summary>
    public void Crystal(Paint dark, Paint middle, Paint light) {
        Shape(middle.Mix(dark, 0.35f), light, -0.16f, -0.05f, 1f, -0.17f, 0.72f, 1f, -0.05f, 1.2f, 1f, 0.15f, 0.74f, 1f, 0.18f, -0.05f, 1f);
        Shape(dark, middle, -0.16f, -0.05f, 1f, -0.17f, 0.72f, 1f, -0.05f, 1.2f, 1f, -0.06f, 0.66f, 1f, -0.07f, -0.05f, 1f);
        Clear(0.7f, middle, light.Mix(new Paint(255, 255, 255), 0.5f), 0.03f, 0.02f, 1f, 0.04f, 0.68f, 1f, -0.02f, 1.08f, 1f, 0.12f, 0.72f, 1f, 0.12f, 0.02f, 1f);
        Shape(light, light, -0.17f, 0.72f, 1f, -0.06f, 0.665f, 1f, 0.15f, 0.74f, 1f, -0.06f, 0.7f, 1f);
    }

    /// <summary>
    /// Draw a small piece of a crystal in other colors.
    /// </summary>
    public void Shard(Paint dark, Paint middle, Paint light) {
        var size = Frame switch { 0 => 0.45f, 1 => 0.36f, _ => 0.27f };
        Shape(middle, light, -0.15f * size, -size, 1f, -0.5f * size, 0.2f * size, 1f, 0.1f * size, size, 1f, 0.5f * size, 0.1f * size, 1f);
        Shape(dark, middle, -0.15f * size, -size, 1f, -0.5f * size, 0.2f * size, 1f, 0.1f * size, size, 1f, -0.05f * size, 0.1f * size, 1f);
    }

    /// <summary>
    /// Get places for small things in the light behind the player. They move to the back from one picture to the next, and the
    /// last one goes on with the first one.
    /// </summary>
    /// <param name="count">The number of things.</param>
    /// <param name="seed">Another number gives other places.</param>
    /// <returns>The places, a size from 0.6 to 1 and an angle in radians that changes, for things that turn.</returns>
    public IEnumerable<(float X, float Y, float Size, float Angle)> Flow(int count, int seed = 0) {
        for (var i = 0; i < count; i++) {
            float Random(int n) {
                var value = System.Math.Abs(System.Math.Sin((i + 1) * 12.9898 + (n + seed * 7) * 78.233) * 43758.5453);
                return (float) (value - System.Math.Floor(value));
            }

            // The pictures 3 to 6 are repeated
            var time = Random(0) + Frame / 4f;
            time -= (float) System.Math.Floor(time);
            var x = 0.12f + 0.75f * time;
            yield return (
                x,
                (Random(1) * 2f - 1f) * (0.75f - 0.35f * x),
                0.6f + 0.4f * Random(2),
                (Random(3) + (Random(4) > 0.5f ? 1f : -1f) * Frame / 4f) * 2f * (float) System.Math.PI
            );
        }
    }

    private void ForEach(float x, float y, float radius, Action<int, float> draw) {
        for (var row = (int) System.Math.Max(0, y - radius); row <= System.Math.Min(_height - 1, y + radius + 1); row++) {
            for (var column = (int) System.Math.Max(0, x - radius); column <= System.Math.Min(_width - 1, x + radius + 1); column++) {
                float dx = column - x, dy = row - y;
                draw.Invoke((row * _width + column) * 4, (float) System.Math.Sqrt(dx * dx + dy * dy));
            }
        }
    }

    private void Draw(Paint color, Paint tip, Paint? outline, float outlineWidth, float opacity, float[] points) {
        var corners = new (float X, float Y, bool IsSharp)[points.Length / 3];
        for (var i = 0; i < corners.Length; i++) {
            corners[i] = (_x + points[i * 3] * _scaleX, _y + points[i * 3 + 1] * _scaleY, points[i * 3 + 2] > 0.5f);
        }

        var line = HeadCanvas.GetLine(corners);
        var first = line[0];
        var length = System.Math.Max(1f, (float) System.Math.Sqrt(line.Max(p => (p.X - first.X) * (p.X - first.X) + (p.Y - first.Y) * (p.Y - first.Y))));

        var margin = outlineWidth + 1f;
        int minX = (int) System.Math.Max(0, line.Min(p => p.X) - margin), maxX = (int) System.Math.Min(_width - 1, line.Max(p => p.X) + margin + 1);
        int minY = (int) System.Math.Max(0, line.Min(p => p.Y) - margin), maxY = (int) System.Math.Min(_height - 1, line.Max(p => p.Y) + margin + 1);
        int width = maxX - minX + 1, height = maxY - minY + 1;
        if (width <= 0 || height <= 0) {
            return;
        }

        var distances = HeadCanvas.GetDistances(line, minX, minY, width, height, margin);
        for (var y = minY; y <= maxY; y++) {
            for (var x = minX; x <= maxX; x++) {
                var distance = distances[(y - minY) * width + x - minX];
                var cover = Limit(outlineWidth + 0.5f - distance);
                if (cover <= 0f) {
                    continue;
                }

                float dx = x - first.X, dy = y - first.Y;
                var paint = color.Mix(tip, (float) System.Math.Sqrt(dx * dx + dy * dy) / length);
                if (outline != null) {
                    paint = outline.Value.Mix(paint, 0.5f - distance);
                }

                SkinArtist.Blend(_pixels, (y * _width + x) * 4, paint, cover * opacity * _opacity);
            }
        }
    }

    private static float Limit(float value) => System.Math.Max(0f, System.Math.Min(1f, value));
}
