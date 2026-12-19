using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Where the head of the knight is in a picture, and how it is turned. Found by the shapes in the picture, so that it works
/// for all animations of every version of the game.
/// </summary>
internal class HeadPose {
    /// <summary>
    /// The radius in pixels that is removed from white shapes to find the head, which is more than half of a horn.
    /// </summary>
    private const int HornRadius = 8;

    /// <summary>
    /// The radius in pixels of the upper corners of the head.
    /// </summary>
    private const float CornerRadius = 10f;

    /// <summary>
    /// The normal size of the head, as the radius in pixels of a circle with the same area.
    /// </summary>
    private const float MinRadius = 16f, MaxRadius = 34f;

    /// <summary>
    /// The edge between the head and its outline is at least this light. The cloak is darker.
    /// </summary>
    private const int MinGray = 110;

    /// <summary>
    /// An eye that divides the head has at least this many pixels.
    /// </summary>
    private const int MinEyePixels = 100;

    /// <summary>
    /// A head has at least this many pixels of its color.
    /// </summary>
    private const int MinPixels = 400;

    /// <summary>
    /// The middle of the head without the horns, in pixels.
    /// </summary>
    public float X, Y;

    /// <summary>
    /// The radius of the head in pixels.
    /// </summary>
    public float Radius;

    /// <summary>
    /// The direction to the top of the head, with a length of 1.
    /// </summary>
    public float UpX, UpY;

    /// <summary>
    /// How far the head is turned to the side: -1 for left, 0 for the front and 1 for right.
    /// </summary>
    public float Turn;

    /// <summary>
    /// Whether the back of the head is seen.
    /// </summary>
    public bool IsBack;

    /// <summary>
    /// How bright the head is, from 0 to 1.
    /// </summary>
    public float Light;

    /// <summary>
    /// For each pixel, whether it is part of the head without horns and outlines.
    /// </summary>
    public bool[] Head;

    /// <summary>
    /// For each pixel, whether it is part of the horns.
    /// </summary>
    public bool[] Horns;

    /// <summary>
    /// For each pixel, whether it is part of the eyes.
    /// </summary>
    public bool[] Eyes;

    /// <summary>
    /// The number of pixels. The arrays can be longer.
    /// </summary>
    private int _size;

    /// <summary>
    /// The poses that were found, or null for pictures without a head. To find one takes longer than to draw a skin on it, and
    /// it is the same for all skins.
    /// </summary>
    private static readonly ConcurrentDictionary<string, HeadPose> Known = new();

    /// <summary>
    /// The arrays of a known pose, with one bit of each byte for each array.
    /// </summary>
    private byte[] _packed;

    /// <summary>
    /// Find the head, or remember where it was. The pose can be used until this is called again on the same thread.
    /// </summary>
    /// <param name="frame">The picture.</param>
    /// <param name="key">A text that only this picture has.</param>
    /// <returns>The pose, or null if there is no head in this picture.</returns>
    public static HeadPose Find(SkinFrame frame, string key) {
        if (!Known.TryGetValue(key, out var known)) {
            var pose = Find(frame);
            Known[key] = pose?.Pack();
            return pose;
        }

        Scratch.Reset();
        return known?.Unpack();
    }

    /// <summary>
    /// Get a copy that needs little memory.
    /// </summary>
    private HeadPose Pack() {
        var packed = new byte[(_size + 1) / 2];
        for (var i = 0; i < _size; i++) {
            var value = (Head[i] ? 1 : 0) | (Horns[i] ? 2 : 0) | (Eyes[i] ? 4 : 0);
            packed[i / 2] |= (byte) (i % 2 == 0 ? value : value << 4);
        }

        var pose = (HeadPose) MemberwiseClone();
        pose.Head = pose.Horns = pose.Eyes = null;
        pose._packed = packed;
        return pose;
    }

    /// <summary>
    /// Get a copy that can be used for drawing.
    /// </summary>
    private HeadPose Unpack() {
        var pose = (HeadPose) MemberwiseClone();
        pose.Head = Scratch.GetFlags(_size);
        pose.Horns = Scratch.GetFlags(_size);
        pose.Eyes = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            var value = i % 2 == 0 ? _packed[i / 2] : _packed[i / 2] >> 4;
            pose.Head[i] = (value & 1) != 0;
            pose.Horns[i] = (value & 2) != 0;
            pose.Eyes[i] = (value & 4) != 0;
        }

        return pose;
    }

    /// <summary>
    /// Find the head. The pose can be used until this is called again on the same thread.
    /// </summary>
    /// <returns>The pose, or null if there is no head in this picture.</returns>
    public static HeadPose Find(SkinFrame frame) {
        int width = frame.Width, height = frame.Height, size = width * height;
        var pixels = frame.Pixels;
        if (width < 2 * MinRadius || height < 2 * MinRadius) {
            return null;
        }

        Scratch.Reset();
        var white = Scratch.GetFlags(size);
        var count = 0;
        for (var i = 0; i < size; i++) {
            var min = System.Math.Min(pixels[i * 4], System.Math.Min(pixels[i * 4 + 1], pixels[i * 4 + 2]));
            if (min >= 175 && pixels[i * 4 + 3] >= 200) {
                white[i] = true;
                count++;
            }
        }

        var pose = count < MinPixels ? null : Find(frame, white);
        if (pose == null && GetMainColor(frame) is { } mainColor) {
            pose = Find(frame, mainColor);
        }

        return pose;
    }

    /// <summary>
    /// Get the pixels with the color that most of the picture has, because the head is dark in some animations.
    /// </summary>
    /// <returns>The pixels, or null if there is no such color.</returns>
    private static bool[] GetMainColor(SkinFrame frame) {
        var pixels = frame.Pixels;
        var counts = new int[4096];
        for (var i = 0; i < pixels.Length; i += 4) {
            if (pixels[i + 3] >= 250 && pixels[i + 2] >= 60) {
                counts[(pixels[i] >> 4) << 8 | (pixels[i + 1] >> 4) << 4 | pixels[i + 2] >> 4]++;
            }
        }

        var most = counts.Max();
        if (most < MinPixels / 4) {
            return null;
        }

        var color = Array.IndexOf(counts, most);
        int red = (color >> 8) * 16 + 8, green = (color >> 4 & 15) * 16 + 8, blue = (color & 15) * 16 + 8;
        var result = Scratch.GetFlags(pixels.Length / 4);
        for (int i = 0, p = 0; p < pixels.Length; i++, p += 4) {
            result[i] = pixels[p + 3] >= 200 && System.Math.Abs(pixels[p] - red) < 18 &&
                        System.Math.Abs(pixels[p + 1] - green) < 18 && System.Math.Abs(pixels[p + 2] - blue) < 18;
        }

        return result;
    }

    /// <summary>
    /// Find the head by the pixels that have its color.
    /// </summary>
    private static HeadPose Find(SkinFrame frame, bool[] white) {
        int width = frame.Width, height = frame.Height, size = width * height;
        var pixels = frame.Pixels;

        // Eyes are holes in the white
        var filled = FillHoles(white, width, height);

        // The side of the head next to an eye can be so thin that it is only gray
        var light = Scratch.GetFlags(size);
        for (var i = 0; i < size; i++) {
            light[i] = white[i] || pixels[i * 4 + 3] >= 200 && pixels[i * 4] >= MinGray;
        }

        var lightFilled = FillHoles(light, width, height);
        var holes = Scratch.GetFlags(size);
        for (var i = 0; i < size; i++) {
            holes[i] = lightFilled[i] && !light[i] && !filled[i];
        }

        foreach (var hole in GetParts(holes, width, height)) {
            if (hole.Count < MinEyePixels) {
                continue;
            }

            foreach (var i in hole) {
                int x = i % width, y = i / width;
                for (var otherY = System.Math.Max(0, y - 2); otherY <= System.Math.Min(height - 1, y + 2); otherY++) {
                    for (var otherX = System.Math.Max(0, x - 2); otherX <= System.Math.Min(width - 1, x + 2); otherX++) {
                        filled[otherY * width + otherX] |= lightFilled[otherY * width + otherX];
                    }
                }
            }
        }

        // Without the thin parts, only the head is left
        var distance = GetDistance(filled, width, height, true);
        var inner = Scratch.GetFlags(size);
        for (var i = 0; i < size; i++) {
            inner[i] = distance[i] > HornRadius;
        }

        inner = GetLargest(inner, width, height);
        if (inner == null) {
            return null;
        }

        var toInner = GetDistance(inner, width, height, false);
        var core = Scratch.GetFlags(size);
        for (var i = 0; i < size; i++) {
            core[i] = filled[i] && toInner[i] <= HornRadius + 0.5f;
        }

        var head = FillConvex(core, width, height);
        var pose = new HeadPose { Head = head, _size = size };
        pose.Measure(width);
        var count = Count(head, size);
        if (pose.Radius < MinRadius || pose.Radius > MaxRadius) {
            return null;
        }

        // Effects are white too, but their shape is another one
        var numCore = Count(core, size);
        if (numCore < 0.8f * count) {
            return null;
        }

        // The head has a black outline, effects have none
        var toHead = GetDistance(head, width, height, false);
        int numAround = 0, numDark = 0;
        for (var i = 0; i < size; i++) {
            if (toHead[i] > 1.5f && toHead[i] < 3.5f) {
                numAround++;
                if (pixels[i * 4 + 3] >= 150 && pixels[i * 4] < 100) {
                    numDark++;
                }
            }
        }

        if (numDark < 0.45f * numAround) {
            return null;
        }

        // The brightness that half of the pixels have
        var brightness = new int[256];
        for (var i = 0; i < size; i++) {
            if (core[i]) {
                brightness[pixels[i * 4 + 1]]++;
            }
        }

        int middle = 0, darker = brightness[0];
        while (darker <= numCore / 2) {
            darker += brightness[++middle];
        }

        pose.Light = middle / 255f;
        pose.FindEyes(pixels, width, height);
        pose.FindHorns(white, pixels, width, height);
        pose.AddCorners(white, width, height);
        pose.FindEyes(pixels, width, height);
        pose.FindHorns(white, pixels, width, height);
        pose.FindEyes(pixels, width, height);
        pose.FindTurn(width);
        pose.AddRest(white, width, height);
        pose.RoundTop(width, height);
        pose.AddBlurredHorns(pixels, width, height);
        return pose;
    }

    /// <summary>
    /// Add the thin white parts next to an eye at the edge, so that this eye is inside the head.
    /// </summary>
    private void AddCorners(bool[] white, int width, int height) {
        var toHead = GetDistance(Head, width, height, false);
        var all = Scratch.GetFlags(_size);
        var added = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            all[i] = Head[i] || white[i] && toHead[i] < 14f && GetUp(i, width) < 0.5f;
            added[i] = all[i] && !Head[i];
        }

        // Where something sticks out far, it is a horn, even if the head is upside down
        foreach (var part in GetParts(added, width, height)) {
            if (part.Max(i => toHead[i]) > 12.5f && part.Average(i => GetUp(i, width)) > -0.1f && !part.Any(i => IsNextTo(Eyes, i, width, height))) {
                foreach (var i in part) {
                    all[i] = false;
                }
            }
        }

        Head = FillConvex(GetLargest(all, width, height), width, height);
        Measure(width);
    }

    /// <summary>
    /// Add the small parts of the head that the line of a horn separates from the rest of it. The middle and the size stay the
    /// same, so nothing else moves.
    /// </summary>
    private void AddRest(bool[] white, int width, int height) {
        var toHead = GetDistance(Head, width, height, false);
        var rest = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            rest[i] = white[i] && !Head[i] && !Horns[i];
        }

        var all = Scratch.GetFlags(_size);
        Array.Copy(Head, all, _size);
        var isFound = false;
        foreach (var part in GetParts(rest, width, height)) {
            if (part.Count <= 200 && part.Min(i => toHead[i]) < 4.5f && part.Max(i => toHead[i]) < 9f) {
                isFound = true;
                foreach (var i in part) {
                    all[i] = true;
                }
            }
        }

        if (!isFound) {
            return;
        }

        Head = FillConvex(all, width, height);
        for (var i = 0; i < _size; i++) {
            Horns[i] &= !Head[i];
        }
    }

    /// <summary>
    /// Round the upper corners of the head. What sticks out there is the base of a horn.
    /// </summary>
    private void RoundTop(int width, int height) {
        var depth = GetDistance(Head, width, height, true);
        var inner = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            inner[i] = depth[i] > CornerRadius;
        }

        var toInner = GetDistance(inner, width, height, false);
        for (var i = 0; i < _size; i++) {
            if (Head[i] && toInner[i] > CornerRadius + 0.5f && !Eyes[i] && GetUp(i, width) > 0.35f) {
                Head[i] = false;
                Horns[i] = true;
            }
        }
    }

    private static bool IsNextTo(bool[] shape, int i, int width, int height) {
        int x = i % width, y = i / width;
        for (var otherY = System.Math.Max(0, y - 3); otherY <= System.Math.Min(height - 1, y + 3); otherY++) {
            for (var otherX = System.Math.Max(0, x - 3); otherX <= System.Math.Min(width - 1, x + 3); otherX++) {
                if (shape[otherY * width + otherX]) {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Find the middle and the size of the head.
    /// </summary>
    private void Measure(int width) {
        float sumX = 0f, sumY = 0f;
        var count = 0;
        for (var i = 0; i < _size; i++) {
            if (Head[i]) {
                sumX += i % width;
                sumY += i / width;
                count++;
            }
        }

        X = sumX / count;
        Y = sumY / count;
        Radius = (float) System.Math.Sqrt(count / System.Math.PI);
    }

    /// <summary>
    /// Add the parts of the horns that are gray because they move fast.
    /// </summary>
    private void AddBlurredHorns(byte[] pixels, int width, int height) {
        var toHead = GetDistance(Head, width, height, false);
        var gray = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            int red = pixels[i * 4], blue = pixels[i * 4 + 2];
            gray[i] = Horns[i] || !Head[i] && pixels[i * 4 + 3] > 20 && red > 70 && blue - red < 14 && red - blue < 14 && GetUp(i, width) > 0.6f;
        }

        foreach (var part in GetParts(gray, width, height)) {
            if (part.Any(i => Horns[i] || toHead[i] < 6f && GetUp(i, width) > 0.85f)) {
                foreach (var i in part) {
                    Horns[i] = true;
                }
            }
        }
    }

    /// <summary>
    /// Get how far up in the head a pixel is, as a part of the radius.
    /// </summary>
    public float GetUp(int i, int width) => ((i % width - X) * UpX + (i / width - Y) * UpY) / Radius;

    /// <summary>
    /// Find the direction in which the head looks.
    /// </summary>
    private void FindTurn(int width) {
        float side = 0f;
        var numEyes = 0;
        for (var i = 0; i < _size; i++) {
            if (Eyes[i]) {
                side += ((i % width - X) * UpY - (i / width - Y) * UpX) / Radius;
                numEyes++;
            }
        }

        IsBack = numEyes == 0;
        Turn = IsBack ? 0f : System.Math.Max(-1f, System.Math.Min(1f, side / numEyes / 0.42f));
    }

    /// <summary>
    /// Find the dark pixels inside the head.
    /// </summary>
    private void FindEyes(byte[] pixels, int width, int height) {
        var depth = GetDistance(Head, width, height, true);
        Eyes = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            Eyes[i] = depth[i] > 0f && pixels[i * 4 + 3] >= 200 &&
                      System.Math.Max(pixels[i * 4], System.Math.Max(pixels[i * 4 + 1], pixels[i * 4 + 2])) < System.Math.Min(128f, 140f * Light);
        }

        // Some have light in the middle
        var headSize = Count(Head, _size);
        foreach (var part in GetParts(FillHoles(Eyes, width, height), width, height)) {
            if (part.Count < 0.22f * headSize) {
                foreach (var i in part) {
                    Eyes[i] = true;
                }
            }
        }

        // Cracks and scratches are no eyes
        foreach (var part in GetParts(Eyes, width, height)) {
            var up = UpX == 0f && UpY == 0f ? 0f : part.Average(i => GetUp(i, width));
            if (part.Count < 18 || part.Max(i => depth[i]) < System.Math.Max(1.9f, 0.27f * System.Math.Sqrt(part.Count)) || up < (part.Count < 80 ? -0.66f : -1.1f) || up > 0.45f) {
                foreach (var i in part) {
                    Eyes[i] = false;
                }
            }
        }
    }

    /// <summary>
    /// Find the horns, and with them and the eyes the direction of the head.
    /// </summary>
    private void FindHorns(bool[] white, byte[] pixels, int width, int height) {
        Horns = Scratch.GetFlags(_size);
        var toHead = GetDistance(Head, width, height, false);
        var around = Scratch.GetFlags(_size);
        for (var i = 0; i < _size; i++) {
            around[i] = white[i] && !Head[i];
        }

        float eyeX = 0f, eyeY = 0f;
        var numEyes = 0;
        for (var i = 0; i < _size; i++) {
            if (Eyes[i]) {
                eyeX += i % width;
                eyeY += i / width;
                numEyes++;
            }
        }

        if (numEyes > 0) {
            eyeX /= numEyes;
            eyeY /= numEyes;
        }

        var bases = new List<(float X, float Y, int Size)>();
        float hornX = 0f, hornY = 0f;
        var numHorn = 0;
        foreach (var part in GetParts(around, width, height)) {
            // Black lines can separate a horn from the head. Other white things have no outline
            var near = part.Min(i => toHead[i]);
            if (near > 4.5f && (near > 12f || part.Count > 900 || !IsOutlined(part, pixels, width, height))) {
                continue;
            }

            // The side of the head can be in the same part, so only what is near the rest of the horn is its base
            var touching = part.Where(i => toHead[i] < near + 4.5f).ToList();
            var away = part.Where(i => toHead[i] > near + 6f).DefaultIfEmpty(part[0]).ToList();
            float awayX = (float) away.Average(i => i % width), awayY = (float) away.Average(i => i / width);
            touching = touching.OrderBy(i => (i % width - awayX) * (i % width - awayX) + (i / width - awayY) * (i / width - awayY))
                .Take(System.Math.Max(20, touching.Count / 3)).ToList();
            if (touching.Count == 0 || part.Count < 30 || part.Max(i => toHead[i]) < 6f) {
                continue;
            }

            foreach (var i in part) {
                Horns[i] = true;
                hornX += i % width;
                hornY += i / width;
            }

            numHorn += part.Count;
            bases.Add(((float) touching.Average(i => i % width), (float) touching.Average(i => i / width), part.Count));
        }

        float x = 0f, y = 1f;
        if (numHorn > 0) {
            x = hornX / numHorn - X;
            y = hornY / numHorn - Y;
        } else if (numEyes > 0) {
            x = X - eyeX;
            y = Y - eyeY;
        }

        // The line between the horns is level in the head, also from the side
        var main = bases.OrderByDescending(hornBase => hornBase.Size).Take(2).ToList();
        if (main.Count == 2) {
            float alongX = main[1].X - main[0].X, alongY = main[1].Y - main[0].Y;
            if (alongX * alongX + alongY * alongY > 0.15f * Radius * Radius) {
                var side = -alongY * x + alongX * y < 0f ? -1f : 1f;
                float levelX = -alongY * side, levelY = alongX * side;
                var levelLength = (float) System.Math.Sqrt(levelX * levelX + levelY * levelY);
                var length = (float) System.Math.Sqrt(x * x + y * y);
                x = levelX / levelLength + 0.5f * x / length;
                y = levelY / levelLength + 0.5f * y / length;
            }
        }

        // Both horns point up from their base
        if (main.Count == 1) {
            x = hornX / numHorn - main[0].X;
            y = hornY / numHorn - main[0].Y;
        }

        var upLength = (float) System.Math.Sqrt(x * x + y * y);
        UpX = x / upLength;
        UpY = y / upLength;

    }

    /// <summary>
    /// Whether there is black around something.
    /// </summary>
    private static bool IsOutlined(List<int> part, byte[] pixels, int width, int height) {
        int numAround = 0, numDark = 0;
        foreach (var i in part) {
            int x = i % width, y = i / width;
            foreach (var (offsetX, offsetY) in new[] { (-4, 0), (4, 0), (0, -4), (0, 4) }) {
                int otherX = x + offsetX, otherY = y + offsetY;
                if (otherX < 0 || otherY < 0 || otherX >= width || otherY >= height) {
                    continue;
                }

                var p = (otherY * width + otherX) * 4;
                if (pixels[p + 3] < 150 || pixels[p] < 100) {
                    numAround++;
                    if (pixels[p + 3] >= 150) {
                        numDark++;
                    }
                }
            }
        }

        return numDark > 0.6f * numAround;
    }

    /// <summary>
    /// Fill the areas that are surrounded.
    /// </summary>
    private static bool[] FillHoles(bool[] shape, int width, int height) {
        var size = width * height;
        var result = Scratch.GetFlags(size);
        for (var i = 0; i < size; i++) {
            result[i] = true;
        }

        var queue = Scratch.GetList();
        void Add(int i) {
            if (!shape[i] && result[i]) {
                result[i] = false;
                queue.Add(i);
            }
        }

        for (var x = 0; x < width; x++) {
            Add(x);
            Add((height - 1) * width + x);
        }

        for (var y = 0; y < height; y++) {
            Add(y * width);
            Add(y * width + width - 1);
        }

        for (var next = 0; next < queue.Count; next++) {
            int i = queue[next], x = i % width;
            if (x > 0) Add(i - 1);
            if (x < width - 1) Add(i + 1);
            if (i >= width) Add(i - width);
            if (i < size - width) Add(i + width);
        }

        return result;
    }

    private static int Count(bool[] shape, int size) {
        var count = 0;
        for (var i = 0; i < size; i++) {
            if (shape[i]) {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Get the connected parts of a shape.
    /// </summary>
    public static List<List<int>> GetParts(bool[] shape, int width, int height) {
        var parts = new List<List<int>>();
        var size = width * height;
        var isDone = Scratch.GetFlags(size);
        for (var first = 0; first < size; first++) {
            if (!shape[first] || isDone[first]) {
                continue;
            }

            var part = Scratch.GetList();
            part.Add(first);
            isDone[first] = true;
            for (var next = 0; next < part.Count; next++) {
                int x = part[next] % width, y = part[next] / width;
                for (var otherY = System.Math.Max(0, y - 1); otherY <= System.Math.Min(height - 1, y + 1); otherY++) {
                    for (var otherX = System.Math.Max(0, x - 1); otherX <= System.Math.Min(width - 1, x + 1); otherX++) {
                        var i = otherY * width + otherX;
                        if (shape[i] && !isDone[i]) {
                            isDone[i] = true;
                            part.Add(i);
                        }
                    }
                }
            }

            parts.Add(part);
        }

        return parts;
    }

    private static bool[] GetLargest(bool[] shape, int width, int height) {
        List<int> largest = null;
        foreach (var part in GetParts(shape, width, height)) {
            if (largest == null || part.Count > largest.Count) {
                largest = part;
            }
        }

        if (largest == null) {
            return null;
        }

        var result = Scratch.GetFlags(width * height);
        foreach (var i in largest) {
            result[i] = true;
        }

        return result;
    }

    /// <summary>
    /// Get the distance of each pixel to the next one outside the shape, or to the shape.
    /// </summary>
    public static float[] GetDistance(bool[] shape, int width, int height, bool isInside) {
        const float far = 1e6f, diagonal = 1.41421f;
        var size = width * height;
        var result = Scratch.GetNumbers(size);
        for (var i = 0; i < size; i++) {
            result[i] = shape[i] == isInside ? far : 0f;
        }

        // Outside the picture is nothing
        var edge = isInside ? 0f : far;
        for (int y = 0, i = 0; y < height; y++) {
            for (var x = 0; x < width; x++, i++) {
                var distance = result[i];
                if (distance == 0f) {
                    continue;
                }

                bool isLeft = x == 0, isRight = x == width - 1, isLow = y == 0;
                Reduce(ref distance, (isLeft ? edge : result[i - 1]) + 1f);
                Reduce(ref distance, (isLow ? edge : result[i - width]) + 1f);
                Reduce(ref distance, (isLeft || isLow ? edge : result[i - width - 1]) + diagonal);
                Reduce(ref distance, (isRight || isLow ? edge : result[i - width + 1]) + diagonal);
                result[i] = distance;
            }
        }

        for (int y = height - 1, i = size - 1; y >= 0; y--) {
            for (var x = width - 1; x >= 0; x--, i--) {
                var distance = result[i];
                if (distance == 0f) {
                    continue;
                }

                bool isLeft = x == 0, isRight = x == width - 1, isHigh = y == height - 1;
                Reduce(ref distance, (isRight ? edge : result[i + 1]) + 1f);
                Reduce(ref distance, (isHigh ? edge : result[i + width]) + 1f);
                Reduce(ref distance, (isRight || isHigh ? edge : result[i + width + 1]) + diagonal);
                Reduce(ref distance, (isLeft || isHigh ? edge : result[i + width - 1]) + diagonal);
                result[i] = distance;
            }
        }

        return result;
    }

    private static void Reduce(ref float value, float other) {
        if (other < value) {
            value = other;
        }
    }

    /// <summary>
    /// Get the smallest shape without dents around a shape.
    /// </summary>
    private static bool[] FillConvex(bool[] shape, int width, int height) {
        var points = new List<(int X, int Y)>();
        for (var y = 0; y < height; y++) {
            int first = -1, last = -1;
            for (var x = 0; x < width; x++) {
                if (shape[y * width + x]) {
                    if (first < 0) first = x;
                    last = x;
                }
            }

            if (first >= 0) {
                points.Add((first, y));
                points.Add((last, y));
            }
        }

        points = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        List<(int X, int Y)> GetHalf(IEnumerable<(int X, int Y)> source) {
            var half = new List<(int X, int Y)>();
            foreach (var p in source) {
                while (half.Count > 1) {
                    var a = half[half.Count - 2];
                    var b = half[half.Count - 1];
                    if ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) > 0) break;
                    half.RemoveAt(half.Count - 1);
                }

                half.Add(p);
            }

            half.RemoveAt(half.Count - 1);
            return half;
        }

        var corners = GetHalf(points).Concat(GetHalf(Enumerable.Reverse(points))).ToList();
        var result = Scratch.GetFlags(width * height);
        for (var y = 0; y < height; y++) {
            // Each side of the shape limits the row
            int first = 0, last = width - 1;
            for (var c = 0; c < corners.Count; c++) {
                var a = corners[c];
                var b = corners[(c + 1) % corners.Count];
                int sideY = b.Y - a.Y, area = (b.X - a.X) * (y - a.Y);
                if (sideY > 0) {
                    last = System.Math.Min(last, a.X + (int) System.Math.Floor((double) area / sideY));
                } else if (sideY < 0) {
                    first = System.Math.Max(first, a.X + (int) System.Math.Ceiling((double) area / sideY));
                } else if (area < 0) {
                    last = -1;
                }
            }

            for (var x = first; x <= last; x++) {
                result[y * width + x] = true;
            }
        }

        return result;
    }
}
