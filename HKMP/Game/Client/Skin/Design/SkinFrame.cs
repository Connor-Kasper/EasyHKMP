using System;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// One picture of the knight from the texture with all of them, turned upright. The first row is the lowest one.
/// </summary>
internal class SkinFrame {
    /// <summary>
    /// The name of the sprite.
    /// </summary>
    public readonly string Name;

    public readonly int Width;
    public readonly int Height;

    /// <summary>
    /// The pixels as red, green, blue and opacity.
    /// </summary>
    public readonly byte[] Pixels;

    /// <summary>
    /// The index in the texture of the first pixel, and the steps to the next pixel and the next row.
    /// </summary>
    private readonly int _start, _stepX, _stepY;

    /// <param name="name">The name of the sprite.</param>
    /// <param name="texture">The pixels of the whole texture.</param>
    /// <param name="textureWidth">The width of the texture.</param>
    /// <param name="corners">The lower left, lower right and upper left corner of the sprite, each as x and y in the texture.
    /// Sprites can be turned in the texture.</param>
    public SkinFrame(string name, byte[] texture, int textureWidth, int[] corners) {
        Name = name;
        int x = corners[0], y = corners[1], rightX = corners[2] - x, rightY = corners[3] - y, upX = corners[4] - x, upY = corners[5] - y;
        Width = System.Math.Abs(rightX) + System.Math.Abs(rightY);
        Height = System.Math.Abs(upX) + System.Math.Abs(upY);

        // A corner is between pixels
        var firstX = rightX < 0 || upX < 0 ? x - 1 : x;
        var firstY = rightY < 0 || upY < 0 ? y - 1 : y;
        _start = firstY * textureWidth + firstX;
        _stepX = System.Math.Sign(rightX) + System.Math.Sign(rightY) * textureWidth;
        _stepY = System.Math.Sign(upX) + System.Math.Sign(upY) * textureWidth;

        Pixels = new byte[Width * Height * 4];
        for (var row = 0; row < Height; row++) {
            for (var column = 0; column < Width; column++) {
                Buffer.BlockCopy(texture, (_start + row * _stepY + column * _stepX) * 4, Pixels, (row * Width + column) * 4, 4);
            }
        }
    }

    private SkinFrame(SkinFrame other) {
        Name = other.Name;
        Width = other.Width;
        Height = other.Height;
        _start = other._start;
        _stepX = other._stepX;
        _stepY = other._stepY;
        Pixels = (byte[]) other.Pixels.Clone();
    }

    /// <summary>
    /// Get a copy that can be changed.
    /// </summary>
    public SkinFrame Copy() => new(this);

    /// <summary>
    /// Put the pixels back into the texture.
    /// </summary>
    public void Write(byte[] texture) {
        for (var row = 0; row < Height; row++) {
            for (var column = 0; column < Width; column++) {
                Buffer.BlockCopy(Pixels, (row * Width + column) * 4, texture, (_start + row * _stepY + column * _stepX) * 4, 4);
            }
        }
    }
}
