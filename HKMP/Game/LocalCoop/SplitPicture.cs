// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// The picture of player 2, in memory that both copies of the game share. The hidden copy writes one part after the other, so
/// that the copy that is shown never reads the one that is being written.
/// </summary>
internal sealed class SplitPicture : IDisposable {
    /// <summary>
    /// The largest picture, which is half of a screen that is 1080 pixels high and up to 2.4 times as wide.
    /// </summary>
    public const int MaxWidth = 1296;
    public const int MaxHeight = 1080;

    private const int BytesPerPixel = 4;
    private const int NumParts = 3;
    private const int PartHeaderSize = 64;
    private const int HeaderSize = 64;
    private const int PartSize = PartHeaderSize + MaxWidth * MaxHeight * BytesPerPixel;
    private const long Size = HeaderSize + (long) NumParts * PartSize;

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly IntPtr _start;
    private readonly string _path;
    private int _number;

    /// <summary>
    /// Whether the last picture was read already.
    /// </summary>
    public bool HasNew => Marshal.ReadInt32(_start) != _number;

    /// <param name="token">The secret number that only both copies know.</param>
    /// <param name="isOwner">Whether this is the copy that is shown, which makes the memory and gives it back.</param>
    public SplitPicture(ulong token, bool isOwner) {
        // Not the token itself, because names can be seen by other programs
        var name = $"EasyHKMP-{(token * 0x9E3779B97F4A7C15UL) >> 16:x}";
        if (Computer.Kind is CoopSystem.Windows or CoopSystem.Proton) {
            _file = isOwner ? MemoryMappedFile.CreateNew(name, Size) : MemoryMappedFile.OpenExisting(name);
        } else {
            // Linux keeps this folder in memory
            var folder = Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath();
            var path = Path.Combine(folder, name);
            _file = MemoryMappedFile.CreateFromFile(path, isOwner ? FileMode.Create : FileMode.Open, null, Size);
            _path = isOwner ? path : null;
        }

        _view = _file.CreateViewAccessor(0, Size);
        _start = _view.SafeMemoryMappedViewHandle.DangerousGetHandle();
    }

    /// <summary>
    /// Give the other copy a new picture.
    /// </summary>
    public void Write(byte[] pixels, int width, int height) {
        var size = width * height * BytesPerPixel;
        if (width > MaxWidth || height > MaxHeight || pixels.Length < size) {
            return;
        }

        var number = _number + 1;
        var part = GetPart(number);
        Marshal.WriteInt32(part, width);
        Marshal.WriteInt32(part, 4, height);
        Marshal.Copy(pixels, 0, part + PartHeaderSize, size);

        _number = number;
        Marshal.WriteInt32(_start, number);
    }

    /// <summary>
    /// Get the newest picture.
    /// </summary>
    /// <returns>Where the pixels are, or zero if there is no new picture.</returns>
    public IntPtr Read(out int width, out int height, out int size) {
        width = height = size = 0;

        var number = Marshal.ReadInt32(_start);
        if (number == _number || number == 0) {
            return IntPtr.Zero;
        }

        _number = number;
        var part = GetPart(number);
        width = Marshal.ReadInt32(part);
        height = Marshal.ReadInt32(part, 4);
        size = width * height * BytesPerPixel;
        return width is <= 0 or > MaxWidth || height is <= 0 or > MaxHeight ? IntPtr.Zero : part + PartHeaderSize;
    }

    private IntPtr GetPart(int number) => _start + HeaderSize + number % NumParts * PartSize;

    public void Dispose() {
        _view.Dispose();
        _file.Dispose();

        if (_path != null) {
            try {
                File.Delete(_path);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                // It is gone after the next start of the computer
            }
        }
    }
}
