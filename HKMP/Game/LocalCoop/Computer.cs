// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Hkmp.Logging;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Checks whether the computer has enough room for a second copy of the game.
/// </summary>
internal static class Computer {
    private const long Megabyte = 1024 * 1024;

    /// <summary>
    /// The memory that has to be free, in MB: what the hidden copy takes (1.6 GB), and how much
    /// more the game of player 1 takes in a room than in the menu.
    /// </summary>
    private const long NeededMemory = 2500;

    /// <summary>
    /// The space that has to be free on the drives of the game and of the settings, in MB. The folder of the hidden copy itself
    /// needs a lot less.
    /// </summary>
    private const long NeededSpace = 500;

    /// <summary>
    /// Whether this is Linux or Mac, where the version of the game for Windows runs through Wine or Proton.
    /// </summary>
    public static bool IsWine => GetProcAddress(GetModuleHandle("ntdll.dll"), "wine_get_version") != IntPtr.Zero;

    /// <summary>
    /// Get why there is not enough room, or null if there is.
    /// </summary>
    /// <param name="folders">The folders that will be written to.</param>
    public static string GetProblem(params string[] folders) {
        var status = new MemoryStatus { Length = (uint) Marshal.SizeOf(typeof(MemoryStatus)) };
        if (GlobalMemoryStatusEx(ref status)) {
            // Windows can also give out memory that it keeps on the drive, which has to be enough as well
            var free = (long) System.Math.Min(status.AvailablePhysical, status.AvailablePageFile) / Megabyte;
            Logger.Info($"Free memory: {free} MB");
            if (free < NeededMemory) {
                return $"Not enough free memory for a second player ({free / 1024f:F1} of {NeededMemory / 1024f:F1} GB).\n" +
                       "Close other programs, like your browser, and try again.";
            }
        }

        foreach (var folder in folders) {
            try {
                var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).AvailableFreeSpace / Megabyte;
                if (free < NeededSpace) {
                    return $"Not enough free space on drive {Path.GetPathRoot(folder)} for a second player.\n" +
                           $"Free up at least {NeededSpace} MB and try again.";
                }
            } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) {
                Logger.Warn($"Could not check the free space: {e.Message}");
            }
        }

        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
}
