using System;
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Draws shapes on the head in a picture. The middle of the head is at 0 and its radius is 1. X goes to the left of the
/// viewer if negative, Y goes up, and Z to the face. The shapes turn and tilt together with the head.
/// </summary>
internal class HeadCanvas {
    /// <summary>
    /// The thickness of the outlines in pixels, like those of the game.
    /// </summary>
    private const float OutlineWidth = 2.6f;

    private static readonly Paint Black = new(0, 0, 0);

    private readonly SkinFrame _frame;
    private readonly HeadPose _pose;
    private readonly float _cosine, _sine;

    /// <summary>
    /// Whether the back of the head is seen.
    /// </summary>
    public bool IsBack => _pose.IsBack;

    /// <summary>
    /// Which side of the head is farther away: -1 for the left, 1 for the right.
    /// </summary>
    public int FarSide => _pose.Turn < 0f ? -1 : 1;

    public HeadCanvas(SkinFrame frame, HeadPose pose) {
        _frame = frame;
        _pose = pose;
        var angle = pose.IsBack ? System.Math.PI : pose.Turn * 0.85;
        _cosine = (float) System.Math.Cos(angle);
        _sine = (float) System.Math.Sin(angle);
    }

    /// <summary>
    /// Get the pixel for a point on the head.
    /// </summary>
    private (float X, float Y, float Depth) Project(float x, float y, float z) {
        var side = (x * _cosine + z * _sine) * _pose.Radius;
        y *= _pose.Radius;
        return (
            KeepInside(_pose.X + side * _pose.UpY + y * _pose.UpX, _frame.Width),
            KeepInside(_pose.Y - side * _pose.UpX + y * _pose.UpY, _frame.Height),
            z * _cosine - x * _sine
        );
    }

    /// <summary>
    /// The pictures are only as large as the normal horns need. Squeeze shapes near the edge instead of cutting them off.
    /// </summary>
    private static float KeepInside(float value, int size) {
        const float edge = OutlineWidth + 0.5f, soft = 7f;
        float Squeeze(float inside) => inside >= edge + soft
            ? inside
            : edge + soft * (float) System.Math.Exp((inside - edge - soft) / soft);

        return value < size / 2f ? Squeeze(value) : size - 1 - Squeeze(size - 1 - value);
    }

    /// <summary>
    /// Draw a shape behind the head and everything else.
    /// </summary>
    public void Behind(Paint color, Paint tip, params float[] points) => Draw(color, tip, points, true, OutlineWidth, false);

    /// <summary>
    /// Draw a shape in front of the head.
    /// </summary>
    public void Front(Paint color, Paint tip, params float[] points) => Draw(color, tip, points, false, OutlineWidth, false);

    /// <summary>
    /// Draw a shape without an outline in front of the others.
    /// </summary>
    public void Detail(Paint color, params float[] points) => Draw(color, color, points, false, 0f, false);

    /// <summary>
    /// Draw something on the face. It is not seen from behind, and doesn't cover the eyes.
    /// </summary>
    public void Face(Paint color, params float[] points) {
        if (!IsBack) {
            Draw(color, color, points, false, 0f, true);
        }
    }

    /// <summary>
    /// Draw a light that gets weaker to the outside.
    /// </summary>
    public void Glow(Paint color, float x, float y, float z, float radius, float strength) {
        var middle = Project(x, y, z);
        radius *= _pose.Radius;
        for (var row = (int) System.Math.Max(0, middle.Y - radius); row < System.Math.Min(_frame.Height, middle.Y + radius); row++) {
            for (var column = (int) System.Math.Max(0, middle.X - radius); column < System.Math.Min(_frame.Width, middle.X + radius); column++) {
                float dx = column - middle.X, dy = row - middle.Y;
                var part = 1f - (float) System.Math.Sqrt(dx * dx + dy * dy) / radius;
                if (part > 0f) {
                    SkinArtist.Blend(_frame.Pixels, (row * _frame.Width + column) * 4, color, part * part * strength);
                }
            }
        }
    }

    /// <summary>
    /// Draw a smooth shape.
    /// </summary>
    /// <param name="color">The color at the first point.</param>
    /// <param name="tip">The color at the point that is the farthest away from the first one.</param>
    /// <param name="points">The corners as X, Y and Z. Those with a Z of more than 10 are sharp, with 20 added to it.</param>
    /// <param name="isBehind">Whether it is behind everything.</param>
    /// <param name="outline">The width of the outline.</param>
    /// <param name="isOnFace">Whether only the head is drawn on, without the eyes.</param>
    private void Draw(Paint color, Paint tip, float[] points, bool isBehind, float outline, bool isOnFace) {
        var line = GetLine(points);
        var first = line[0];
        var length = System.Math.Max(1f, line.Max(p => (p.X - first.X) * (p.X - first.X) + (p.Y - first.Y) * (p.Y - first.Y)));
        length = (float) System.Math.Sqrt(length);

        var margin = outline + 1f;
        int minX = (int) System.Math.Max(0, line.Min(p => p.X) - margin), maxX = (int) System.Math.Min(_frame.Width - 1, line.Max(p => p.X) + margin + 1);
        int minY = (int) System.Math.Max(0, line.Min(p => p.Y) - margin), maxY = (int) System.Math.Min(_frame.Height - 1, line.Max(p => p.Y) + margin + 1);
        int width = maxX - minX + 1, height = maxY - minY + 1;
        if (width <= 0 || height <= 0) {
            return;
        }

        var distances = GetDistances(line, minX, minY, width, height, margin);
        for (var y = minY; y <= maxY; y++) {
            for (var x = minX; x <= maxX; x++) {
                var i = y * _frame.Width + x;
                if (isOnFace && (!_pose.Head[i] || _pose.Eyes[i])) {
                    continue;
                }

                var distance = distances[(y - minY) * width + x - minX];
                var cover = System.Math.Min(1f, outline + 0.5f - distance);
                if (cover <= 0f) {
                    continue;
                }

                float dx = x - first.X, dy = y - first.Y;
                var paint = color.Mix(tip, (float) System.Math.Sqrt(dx * dx + dy * dy) / length);
                if (outline > 0f) {
                    paint = Black.Mix(paint, 0.5f - distance);
                }

                if (isBehind) {
                    SkinArtist.BlendBehind(_frame.Pixels, i * 4, paint, cover);
                } else {
                    SkinArtist.Blend(_frame.Pixels, i * 4, paint, cover);
                }
            }
        }
    }

    /// <summary>
    /// Get the outline of a shape as short lines.
    /// </summary>
    private List<(float X, float Y)> GetLine(float[] points) {
        var count = points.Length / 3;
        var corners = new (float X, float Y, bool IsSharp)[count];
        for (var i = 0; i < count; i++) {
            var isSharp = points[i * 3 + 2] > 10f;
            var p = Project(points[i * 3], points[i * 3 + 1], points[i * 3 + 2] - (isSharp ? 20f : 0f));
            corners[i] = (p.X, p.Y, isSharp);
        }

        return GetLine(corners);
    }

    /// <summary>
    /// Get a smooth outline through the given corners as short lines.
    /// </summary>
    public static List<(float X, float Y)> GetLine((float X, float Y, bool IsSharp)[] corners) {
        var count = corners.Length;
        const int steps = 5;
        var line = new List<(float X, float Y)>();
        for (var i = 0; i < count; i++) {
            var a = corners[i];
            var b = corners[(i + 1) % count];
            var before = a.IsSharp ? a : corners[(i + count - 1) % count];
            var after = b.IsSharp ? b : corners[(i + 2) % count];
            for (var step = 0; step < steps; step++) {
                float t = step / (float) steps, t2 = t * t, t3 = t2 * t;
                float Get(float p0, float p1, float p2, float p3) =>
                    0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
                line.Add((Get(before.X, a.X, b.X, after.X), Get(before.Y, a.Y, b.Y, after.Y)));
            }
        }

        return line;
    }

    /// <summary>
    /// Get the distances of pixels to the edge of a shape, which are negative inside. They are only exact near the edge.
    /// </summary>
    public static float[] GetDistances(List<(float X, float Y)> line, int minX, int minY, int width, int height, float margin) {
        var result = Scratch.GetNumbers(width * height);
        var isInside = Scratch.GetFlags(width * height);
        for (var i = 0; i < width * height; i++) {
            result[i] = margin * margin;
        }

        for (var i = 0; i < line.Count; i++) {
            var a = line[i];
            var b = line[i + 1 == line.Count ? 0 : i + 1];
            float bx = b.X - a.X, by = b.Y - a.Y, size = bx * bx + by * by;

            int firstX = System.Math.Max(0, (int) (System.Math.Min(a.X, b.X) - margin) - minX);
            int lastX = System.Math.Min(width - 1, (int) (System.Math.Max(a.X, b.X) + margin) + 1 - minX);
            int firstY = System.Math.Max(0, (int) (System.Math.Min(a.Y, b.Y) - margin) - minY);
            int lastY = System.Math.Min(height - 1, (int) (System.Math.Max(a.Y, b.Y) + margin) + 1 - minY);
            for (var row = firstY; row <= lastY; row++) {
                for (var column = firstX; column <= lastX; column++) {
                    float px = column + minX - a.X, py = row + minY - a.Y;
                    var t = size > 0f ? System.Math.Max(0f, System.Math.Min(1f, (px * bx + py * by) / size)) : 0f;
                    float dx = px - bx * t, dy = py - by * t, distance = dx * dx + dy * dy;
                    if (distance < result[row * width + column]) {
                        result[row * width + column] = distance;
                    }
                }

                // Each line that is crossed changes between inside and outside
                float y = row + minY;
                if (a.Y > y != b.Y > y) {
                    var crossing = bx * (y - a.Y) / by + a.X;
                    for (var column = 0; column < width && column + minX < crossing; column++) {
                        isInside[row * width + column] ^= true;
                    }
                }
            }
        }

        for (var i = 0; i < width * height; i++) {
            result[i] = (float) System.Math.Sqrt(result[i]);
            if (isInside[i]) {
                result[i] = -result[i];
            }
        }

        return result;
    }
}
