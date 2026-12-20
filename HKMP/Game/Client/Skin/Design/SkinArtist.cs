using System;
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Changes the pictures of the knight to a design.
/// </summary>
internal static class SkinArtist {
    /// <summary>
    /// The average brightness of the cloak in the game.
    /// </summary>
    private const float CloakBrightness = 78f;

    private static readonly Paint White = new(255, 255, 255);

    /// <summary>
    /// The thickness in pixels of the black line around the head, which is the same as in the game.
    /// </summary>
    private const float OutlineWidth = 3.4f;

    /// <summary>
    /// How far from a removed horn the line around the head is drawn again, in pixels. Over the last few, it changes to the
    /// line of the game.
    /// </summary>
    private const float NewLineSize = 9f, NewLineFade = 4f;

    /// <summary>
    /// How far the soft edge of the head goes into its outline, in pixels.
    /// </summary>
    private const float HeadEdge = 2.5f;

    /// <summary>
    /// The parts of the names of pictures with white effects that get the color of the slashes.
    /// </summary>
    private static readonly string[] SlashNames = [
        "slashes_effect", "up_slash_effect", "down_slash_effect", "charge_slash_effect", "cyclone_slash_effe",
        "dash_slash_effect", "nail_charge_effect", "mantis_"
    ];

    /// <summary>
    /// The parts of the names of pictures with shadow forms.
    /// </summary>
    private static readonly string[] ShadowNames = ["shadow", "cast_level_02", "cast_lvl_02"];

    /// <summary>
    /// Change a picture.
    /// </summary>
    /// <param name="frame">The picture.</param>
    /// <param name="pose">The head in the picture, or null if there is none.</param>
    /// <param name="design">How the skin looks.</param>
    public static void Draw(SkinFrame frame, HeadPose pose, SkinDesign design) {
        if (pose == null && SlashNames.Any(name => frame.Name.StartsWith(name))) {
            Tint(frame.Pixels, design.Slash);
            return;
        }

        if (DashArtist.IsLight(frame.Name)) {
            DashArtist.DrawLight(frame, design.Dash);
            return;
        }

        // The shadow forms stay black, only their eyes get the color
        if (pose == null && ShadowNames.Any(name => frame.Name.Contains(name))) {
            DrawShadow(frame, design);
            return;
        }

        // The flashes in which the knight arrives in a dream are only light
        if (pose == null && frame.Name.StartsWith("dream_teleport")) {
            return;
        }

        if (pose == null) {
            var head = GetUnknownHead(frame);
            DrawBody(frame, null, design);
            var color = design.HeadTop.Mix(design.HeadBottom, 0.5f);
            foreach (var p in head) {
                Set(frame.Pixels, p, color.Scale(frame.Pixels[p] / 255f));
            }

            return;
        }

        DrawBody(frame, pose, design);

        if (!design.HasHorns) {
            RemoveHorns(frame, pose);
        }

        DrawHead(frame, pose, design);
        design.Draw(new HeadCanvas(frame, pose));
    }

    /// <summary>
    /// Give the shine of the eyes in shadow forms the color of the skin's eyes.
    /// </summary>
    private static void DrawShadow(SkinFrame frame, SkinDesign design) {
        var pixels = frame.Pixels;
        var shine = design.EyeGlow > 0f ? design.EyeEdge.Mix(White, 0.35f) : design.Slash;
        for (var i = 0; i < pixels.Length; i += 4) {
            var light = System.Math.Max(pixels[i], System.Math.Max(pixels[i + 1], pixels[i + 2])) / 255f;
            if (light > 0.1f) {
                // Still white in the middle
                Set(pixels, i, shine.Mix(White, (light - 0.8f) / 0.2f).Scale(light));
            }
        }
    }

    /// <summary>
    /// Get the positions of the pixels in the head for a picture where it is too bent to know where its top is.
    /// </summary>
    private static List<int> GetUnknownHead(SkinFrame frame) {
        var head = new List<int>();
        var pixels = frame.Pixels;
        int numCloak = 0, numBlack = 0;
        for (var i = 0; i < pixels.Length; i += 4) {
            if (IsCloak(pixels, i)) numCloak++;
            if (pixels[i + 3] > 200 && pixels[i + 2] < 40) numBlack++;
        }

        // Effects don't have both
        if (numCloak < 150 || numBlack < 150) {
            return head;
        }

        for (var i = 0; i < pixels.Length; i += 4) {
            if (System.Math.Abs(pixels[i] - pixels[i + 2]) < 24 && pixels[i] > 170) {
                head.Add(i);
            }
        }

        return head;
    }

    private static void Tint(byte[] pixels, Paint color) {
        for (var i = 0; i < pixels.Length; i += 4) {
            pixels[i] = (byte) (pixels[i] * color.Red / 255f);
            pixels[i + 1] = (byte) (pixels[i + 1] * color.Green / 255f);
            pixels[i + 2] = (byte) (pixels[i + 2] * color.Blue / 255f);
        }
    }

    /// <summary>
    /// Change the cloak and the nail.
    /// </summary>
    private static void DrawBody(SkinFrame frame, HeadPose pose, SkinDesign design) {
        var pixels = frame.Pixels;
        int width = frame.Width, height = frame.Height;

        // Everything on the cloak is drawn from the neck, so that it stays in its place when the cloak moves
        float radius = pose?.Radius ?? 23f;
        float neckX = width / 2f, neckY = height * 0.5f;
        if (pose != null) {
            neckX = pose.X - pose.UpX * radius * 0.9f;
            neckY = pose.Y - pose.UpY * radius * 0.9f;
        }

        float middleX = 0f, middleY = 0f;
        for (var i = 0; i < width * height; i++) {
            if (GetCloakPart(pixels, i * 4) > 0.5f) {
                middleX += i % width - neckX;
                middleY += i / width - neckY;
            }
        }

        var middle = System.Math.Atan2(middleY, middleX);
        var toHead = pose == null ? null : HeadPose.GetDistance(pose.Head, width, height, false);
        for (var i = 0; i < width * height; i++) {
            if (pose != null && (pose.Head[i] || pose.Horns[i])) {
                continue;
            }

            var p = i * 4;
            float red = pixels[p], green = pixels[p + 1], blue = pixels[p + 2];
            if (pixels[p + 3] == 0) {
                continue;
            }

            var part = GetCloakPart(pixels, p);
            if (part > 0f) {
                float x = i % width - neckX, y = i / width - neckY;
                var distance = (float) System.Math.Sqrt(x * x + y * y) / radius;
                var angle = System.Math.Atan2(y, x) - middle;
                angle -= System.Math.Round(angle / (2 * System.Math.PI)) * 2 * System.Math.PI;
                var light = (0.3f * red + 0.59f * green + 0.11f * blue) / CloakBrightness;
                Set(pixels, p, new Paint(red, green, blue).Mix(design.Cloak(distance, (float) angle).Scale(light), part));
            } else if (toHead != null && toHead[i] > HeadEdge && red > 60f && System.Math.Abs(red - blue) < 30f && System.Math.Abs(red - green) < 30f) {
                Set(pixels, p, design.Nail.Scale(red / 168f));
            }
        }
    }

    /// <summary>
    /// Get how much a pixel belongs to the cloak, which is the only part that is blue.
    /// </summary>
    private static float GetCloakPart(byte[] pixels, int p) {
        float red = pixels[p], blue = pixels[p + 2];
        return pixels[p + 3] == 0 || blue <= red
            ? 0f
            : System.Math.Max(0f, System.Math.Min(1f, ((blue - red) / blue - 0.08f) / 0.14f));
    }

    /// <summary>
    /// Whether a pixel is in the cloak, and not in one of the black lines, which are a bit blue too.
    /// </summary>
    private static bool IsCloak(byte[] pixels, int p) => pixels[p + 2] > 55 && GetCloakPart(pixels, p) > 0.4f;

    /// <summary>
    /// Remove the horns, and close the line around the head.
    /// </summary>
    private static void RemoveHorns(SkinFrame frame, HeadPose pose) {
        var pixels = frame.Pixels;
        int width = frame.Width, height = frame.Height;
        var toHorn = HeadPose.GetDistance(pose.Horns, width, height, false);
        var toHead = HeadPose.GetDistance(pose.Head, width, height, false);
        var edge = GetSmoothEdge(pose, toHead, width, height);
        for (var i = 0; i < width * height; i++) {
            var p = i * 4;

            // Blurred horns have a wider edge
            var isBlurred = pixels[p + 3] < 250 && (pixels[p] > 40 || edge[i] > OutlineWidth + 1f);
            if (pose.Head[i] || toHorn[i] > (isBlurred ? 8f : 4.5f) || IsCloak(pixels, p) && toHorn[i] > 1.5f) {
                continue;
            }

            pixels[p] = pixels[p + 1] = pixels[p + 2] = 0;
            pixels[p + 3] = (byte) (255 * Limit(OutlineWidth + 0.5f - edge[i]));
        }

        // The tips of the horns are only black, and the line at their base goes into the head
        var rest = Scratch.GetFlags(width * height);
        for (var i = 0; i < width * height; i++) {
            rest[i] = pixels[i * 4 + 3] > 0;
            if (pose.Head[i] && !pose.Eyes[i] && pose.GetUp(i, width) > 0.45f) {
                Set(pixels, i * 4, White.Scale(pose.Light * Limit(0.5f - edge[i])));
            }
        }

        DrawLine(pixels, pose, toHorn, edge, width, height);

        foreach (var part in HeadPose.GetParts(rest, width, height)) {
            if (part.Count < 250 && part.Min(i => toHorn[i]) < 12f && part.All(i => !pose.Head[i] &&
                    (!IsCloak(pixels, i * 4) || part.Count < 40 && pose.GetUp(i, width) > 1f))) {
                foreach (var i in part) {
                    pixels[i * 4 + 3] = 0;
                }
            }
        }
    }

    /// <summary>
    /// Draw the line around the head where the horns were. Without this, it has steps that are different in each picture, so
    /// it flickers while the knight moves.
    /// </summary>
    private static void DrawLine(byte[] pixels, HeadPose pose, float[] toHorn, float[] edge, int width, int height) {
        // The nail and the hands have lines too, which stay as they are
        var others = Scratch.GetFlags(width * height);
        for (var i = 0; i < width * height; i++) {
            others[i] = pixels[i * 4 + 3] > 150 && pixels[i * 4 + 2] > 60 && edge[i] > 1.5f;
        }

        var toOther = HeadPose.GetDistance(others, width, height, false);
        for (var i = 0; i < width * height; i++) {
            var p = i * 4;
            if (toHorn[i] >= NewLineSize || edge[i] < -2f || edge[i] > OutlineWidth + (toOther[i] > 5f ? 4f : 1f) || pose.Eyes[i] || IsCloak(pixels, p)) {
                continue;
            }

            var part = Limit((NewLineSize - toHorn[i]) / NewLineFade);
            var light = 255f * pose.Light * Limit(0.5f - edge[i]);
            var opacity = 255f * Limit(OutlineWidth + 0.5f - edge[i]);

            // Transparent pixels have no color that could be mixed
            var color = pixels[p + 3] == 0 ? light : pixels[p] + (light - pixels[p]) * part;
            pixels[p] = pixels[p + 1] = pixels[p + 2] = GetByte(color);
            pixels[p + 3] = GetByte(pixels[p + 3] + (opacity - pixels[p + 3]) * part);
        }
    }

    /// <summary>
    /// Get the distance of each pixel to the edge of the head, which is negative inside. The edge is smooth and between the
    /// pixels, not along them.
    /// </summary>
    private static float[] GetSmoothEdge(HeadPose pose, float[] toHead, int width, int height) {
        var size = width * height;
        var depth = HeadPose.GetDistance(pose.Head, width, height, true);
        var edge = Scratch.GetNumbers(size);
        for (var i = 0; i < size; i++) {
            edge[i] = pose.Head[i] ? 0.5f - depth[i] : toHead[i] - 0.5f;
        }

        // The average of the pixels around each one, first in the rows and then in the columns
        const int radius = 2;
        var other = Scratch.GetNumbers(size);
        for (var pass = 0; pass < 2; pass++) {
            Smooth(edge, other, 1, width);
            Smooth(other, edge, width, height);
        }

        return edge;

        void Smooth(float[] from, float[] to, int step, int length) {
            for (var i = 0; i < size; i++) {
                var position = i / step % length;
                var sum = 0f;
                for (var offset = -radius; offset <= radius; offset++) {
                    var otherPosition = System.Math.Max(0, System.Math.Min(length - 1, position + offset));
                    sum += from[i + (otherPosition - position) * step];
                }

                to[i] = sum / (2 * radius + 1);
            }
        }
    }

    private static float Limit(float value) => System.Math.Max(0f, System.Math.Min(1f, value));

    /// <summary>
    /// Change the colors of the head, the horns and the eyes.
    /// </summary>
    private static void DrawHead(SkinFrame frame, HeadPose pose, SkinDesign design) {
        var pixels = frame.Pixels;
        int width = frame.Width, height = frame.Height;
        var toEye = HeadPose.GetDistance(pose.Eyes, width, height, false);
        var toHead = HeadPose.GetDistance(pose.Head, width, height, false);

        // The head is gray in some animations
        var shade = pose.Light > 0.9f ? 1f : 0.4f / pose.Light + 0.6f;
        for (var i = 0; i < width * height; i++) {
            var p = i * 4;
            var isHead = pose.Head[i] || toHead[i] <= HeadEdge && !pose.Horns[i] && GetCloakPart(pixels, p) < 0.5f;
            if (!isHead && !(pose.Horns[i] && design.HasHorns) || pose.Eyes[i]) {
                continue;
            }

            var up = pose.GetUp(i, width);
            var color = isHead
                ? design.HeadBottom.Mix(design.HeadTop, (up + 0.9f) / 1.8f).Scale(shade)
                : design.HornBase.Mix(design.HornTip, (up - 0.8f) / 1.3f);
            if (toEye[i] < 2.5f) {
                Set(pixels, p, design.EyeEdge.Mix(color, pixels[p + 1] / 255f));
            } else {
                Set(pixels, p, new Paint(
                    pixels[p] * color.Red / 255f, pixels[p + 1] * color.Green / 255f, pixels[p + 2] * color.Blue / 255f
                ));
            }
        }

        DrawEyes(frame, pose, design);
    }

    private static void DrawEyes(SkinFrame frame, HeadPose pose, SkinDesign design) {
        var pixels = frame.Pixels;
        int width = frame.Width, height = frame.Height;
        foreach (var eye in HeadPose.GetParts(pose.Eyes, width, height)) {
            float eyeX = (float) eye.Average(i => i % width), eyeY = (float) eye.Average(i => i / width);
            var side = ((eyeX - pose.X) * pose.UpY - (eyeY - pose.Y) * pose.UpX) / pose.Radius;
            var direction = side - pose.Turn * 0.4f < 0f ? -1f : 1f;
            var shape = Scratch.GetFlags(width * height);
            float top = 0f;
            foreach (var i in eye) {
                top = System.Math.Max(top, (i % width - eyeX) * pose.UpX + (i / width - eyeY) * pose.UpY);
            }

            foreach (var i in eye) {
                float x = i % width - eyeX, y = i / width - eyeY;
                var up = x * pose.UpX + y * pose.UpY;
                var outside = (x * pose.UpY - y * pose.UpX) * direction;
                shape[i] = up <= top * (1f - design.Lid * 2f) + outside * design.LidSlope;
            }

            var depth = HeadPose.GetDistance(shape, width, height, true);
            var toShape = HeadPose.GetDistance(shape, width, height, false);
            var most = System.Math.Max(2f, eye.Max(i => depth[i]));
            foreach (var i in eye) {
                if (!shape[i]) {
                    var head = design.HeadBottom.Mix(design.HeadTop, (pose.GetUp(i, width) + 0.9f) / 1.8f);
                    Set(pixels, i * 4, head.Scale(toShape[i] < 2f ? 0.3f : 0.92f));
                } else {
                    Set(pixels, i * 4, design.EyeEdge.Mix(design.EyeMiddle, (depth[i] - 1f) / (0.75f * most)));
                }
            }

            for (var i = 0; i < width * height; i++) {
                if (toShape[i] > 0f && toShape[i] < design.EyeGlow && pixels[i * 4 + 3] > 0) {
                    var part = 1f - toShape[i] / design.EyeGlow;
                    Blend(pixels, i * 4, design.EyeEdge, 0.7f * part * part);
                }
            }
        }
    }

    private static byte GetByte(float value) => (byte) System.Math.Max(0f, System.Math.Min(255f, value + 0.5f));

    private static void Set(byte[] pixels, int p, Paint color) {
        pixels[p] = GetByte(color.Red);
        pixels[p + 1] = GetByte(color.Green);
        pixels[p + 2] = GetByte(color.Blue);
    }

    /// <summary>
    /// Draw a color over a pixel.
    /// </summary>
    public static void Blend(byte[] pixels, int p, Paint color, float opacity) {
        var below = pixels[p + 3] / 255f * (1f - opacity);
        var all = opacity + below;
        if (all <= 0f) {
            return;
        }

        Set(pixels, p, new Paint(pixels[p], pixels[p + 1], pixels[p + 2]).Mix(color, opacity / all));
        pixels[p + 3] = GetByte(all * 255f);
    }

    /// <summary>
    /// Draw a color under a pixel.
    /// </summary>
    public static void BlendBehind(byte[] pixels, int p, Paint color, float opacity) {
        var above = pixels[p + 3] / 255f;
        var all = above + opacity * (1f - above);
        if (all <= 0f) {
            return;
        }

        Set(pixels, p, color.Mix(new Paint(pixels[p], pixels[p + 1], pixels[p + 2]), above / all));
        pixels[p + 3] = GetByte(all * 255f);
    }
}
