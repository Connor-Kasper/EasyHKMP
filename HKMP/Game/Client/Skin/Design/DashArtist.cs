using System;
using System.Linq;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Draws the pictures of the crystal dash for a design.
/// </summary>
internal static class DashArtist {
    /// <summary>
    /// The number of pictures of what grows: 3 while the dash is charged, and 5 in which it shines. The game has as many.
    /// </summary>
    public const int GrowthFrames = 8;

    /// <summary>
    /// The size of one of those pictures, how many pixels 1 has, and the row that is on the ground.
    /// </summary>
    public const int GrowthWidth = 128, GrowthHeight = 176, GrowthScale = 96, GrowthGround = 24;

    /// <summary>
    /// The number and the size of the pictures of small pieces.
    /// </summary>
    public const int PieceFrames = 3, PieceSize = 80;

    /// <summary>
    /// The start of the names of the pictures with light behind the player.
    /// </summary>
    private const string TrailName = "superdash_effect";

    /// <summary>
    /// The starts of the names of all pictures with light.
    /// </summary>
    private static readonly string[] LightNames = [TrailName, "superdash_break_effect", "dash_burst", "charge_v01", "bling0"];

    /// <summary>
    /// The width and height of what grows in each picture. It is smaller until it shines.
    /// </summary>
    private static readonly (float Width, float Height)[] GrowthSizes = [
        (0.5f, 0.3f), (0.85f, 0.6f), (0.8f, 0.55f), (0.95f, 0.9f), (1.08f, 1.1f), (1f, 1f), (1f, 1f), (1.02f, 1.02f)
    ];

    /// <summary>
    /// How much lighter it is in each picture, and how strong the light around it is.
    /// </summary>
    private static readonly (float Light, float Shine)[] GrowthLights = [
        (0f, 0f), (0f, 0f), (0f, 0f), (0.15f, 0.15f), (0.4f, 0.9f), (0.25f, 0.35f), (0.22f, 0.55f), (0.27f, 0.7f)
    ];

    /// <summary>
    /// How much of the small things in the light behind the player is seen in each picture.
    /// </summary>
    private static readonly float[] TrailOpacities = [0.3f, 0.7f, 1f, 1f, 1f, 1f, 1f, 0.7f, 0.4f, 0.15f];

    /// <summary>
    /// Where the lower left corners of the pictures of that light are from the place that all of them have in common, in units of
    /// the game, which are 64 pixels.
    /// </summary>
    private static readonly (float X, float Y)[] TrailCorners = [
        (-0.84f, -1.94f), (-3.97f, -2.66f), (-2.95f, -2.64f), (-3.09f, -2.23f), (-3.95f, -2.45f), (-3.19f, -2.45f),
        (-3.97f, -2.39f), (-3.73f, -2.19f), (-3.97f, -2.13f), (-3.61f, -2.06f)
    ];

    /// <summary>
    /// Where the light starts, how long it is, and half of its height, all in units of the game.
    /// </summary>
    private const float TrailStart = 3.9f, TrailLength = 6.8f, TrailHeight = 2.3f, UnitSize = 64f;

    /// <summary>
    /// Whether a picture of the knight's texture is light of the dash.
    /// </summary>
    public static bool IsLight(string name) => LightNames.Any(name.StartsWith);

    /// <summary>
    /// Change the color of the light.
    /// </summary>
    public static void DrawLight(SkinFrame frame, DashDesign design) {
        var pixels = frame.Pixels;
        for (var i = 0; i < pixels.Length; i += 4) {
            if (pixels[i + 3] == 0) {
                continue;
            }

            var light = pixels[i] / 255f * pixels[i + 3] / 255f;
            var color = design.LightEdge.Mix(design.LightCore, light * light).Scale(pixels[i] / 255f);
            pixels[i] = (byte) color.Red;
            pixels[i + 1] = (byte) color.Green;
            pixels[i + 2] = (byte) color.Blue;
        }

        if (design.Trail == null || !frame.Name.StartsWith(TrailName) ||
            !int.TryParse(new string(frame.Name.Skip(TrailName.Length).TakeWhile(char.IsDigit).ToArray()), out var number) ||
            number >= TrailOpacities.Length) {
            return;
        }

        // The player is at the right
        var corner = TrailCorners[number];
        design.Trail.Invoke(new DashCanvas(
            pixels, frame.Width, frame.Height, (TrailStart - corner.X) * UnitSize, -corner.Y * UnitSize,
            -TrailLength * UnitSize, TrailHeight * UnitSize, number, TrailOpacities[number]
        ));
    }

    /// <summary>
    /// Draw what grows out of the ground, with all pictures next to each other.
    /// </summary>
    public static byte[] DrawGrowth(DashDesign design) {
        const int width = GrowthWidth, height = GrowthHeight;
        var result = new byte[width * GrowthFrames * height * 4];
        for (var frame = 0; frame < GrowthFrames; frame++) {
            Scratch.Reset();
            var pixels = new byte[width * height * 4];
            var size = GrowthSizes[frame];
            design.Growth.Invoke(new DashCanvas(
                pixels, width, height, width / 2f, GrowthGround, GrowthScale * size.Width, GrowthScale * size.Height, frame
            ));
            AddLight(pixels, width, height, design.Glow, GrowthLights[frame].Light, GrowthLights[frame].Shine);
            Copy(pixels, width, height, result, width * GrowthFrames, frame * width, 0);
        }

        return result;
    }

    /// <summary>
    /// Draw the small pieces, with all pictures above each other. The first one is at the top.
    /// </summary>
    public static byte[] DrawPieces(DashDesign design) {
        const int size = PieceSize;
        var result = new byte[size * size * PieceFrames * 4];
        for (var frame = 0; frame < PieceFrames; frame++) {
            Scratch.Reset();
            var pixels = new byte[size * size * 4];
            design.Piece.Invoke(new DashCanvas(pixels, size, size, size / 2f, size / 2f, size, size, frame));
            Copy(pixels, size, size, result, size, 0, (PieceFrames - 1 - frame) * size);
        }

        return result;
    }

    /// <summary>
    /// Make a picture lighter, and draw a light around it.
    /// </summary>
    private static void AddLight(byte[] pixels, int width, int height, Paint glow, float light, float shine) {
        if (light <= 0f && shine <= 0f) {
            return;
        }

        const float radius = 16f;
        var shape = Scratch.GetFlags(width * height);
        for (var i = 0; i < width * height; i++) {
            shape[i] = pixels[i * 4 + 3] > 127;
        }

        var distances = HeadPose.GetDistance(shape, width, height, false);
        var white = new Paint(255, 255, 255);
        for (var i = 0; i < width * height; i++) {
            var p = i * 4;
            if (pixels[p + 3] > 0) {
                // What is dark stays so
                var brightness = (0.3f * pixels[p] + 0.59f * pixels[p + 1] + 0.11f * pixels[p + 2]) / 255f;
                var color = new Paint(pixels[p], pixels[p + 1], pixels[p + 2]).Mix(glow.Mix(white, 0.6f), light * (0.3f + 0.7f * brightness));
                pixels[p] = (byte) color.Red;
                pixels[p + 1] = (byte) color.Green;
                pixels[p + 2] = (byte) color.Blue;
            }

            // Nothing is under the ground
            var part = 1f - distances[i] / radius;
            var ground = System.Math.Min(1f, i / width / (float) GrowthGround);
            if (part > 0f) {
                SkinArtist.BlendBehind(pixels, p, glow, part * part * shine * ground);
            }
        }
    }

    private static void Copy(byte[] from, int width, int height, byte[] to, int toWidth, int x, int y) {
        for (var row = 0; row < height; row++) {
            Buffer.BlockCopy(from, row * width * 4, to, ((row + y) * toWidth + x) * 4, width * 4);
        }
    }
}
