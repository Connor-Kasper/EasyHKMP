// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// The kind of computer that the game runs on. Wine on anything but Linux, such as CrossOver on a Mac, is <see cref="CrossOver"/>.
/// </summary>
internal enum CoopSystem {
    Windows,
    Proton,
    Linux,
    Mac,
    CrossOver,
    Unknown
}

/// <summary>
/// Checks what system this is, and whether the computer has enough room for a second copy of the game.
/// </summary>
internal static class Computer {
    private const long Megabyte = 1024 * 1024;
    private const long Kilobyte = 1024;

    /// <summary>
    /// The memory that has to be free, in MB: what the hidden copy takes (0.8 GB), and how much
    /// more the game of player 1 takes in a room than in the menu.
    /// </summary>
    private const long NeededMemory = 1400;

    /// <summary>
    /// The same for split screen, where the hidden copy needs all pictures of the game as well.
    /// </summary>
    private const long NeededSplitMemory = 2200;

    /// <summary>
    /// The space that has to be free on the drives of the game and of the settings, in MB. The folder of the hidden copy itself
    /// needs a lot less.
    /// </summary>
    private const long NeededSpace = 200;

    /// <summary>
    /// The Mach flavor for 64-bit virtual memory statistics on Mac.
    /// </summary>
    private const int HostVmInfo64 = 4;

    private const string LibC = "libc.so.6";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    /// <summary>
    /// Cached <see cref="CoopSystem"/> as an int, or -1 before <see cref="Init"/> ran.
    /// </summary>
    private static int _kind = -1;

    /// <summary>
    /// Cached Mach host port on Mac so each check does not leak a send right.
    /// </summary>
    private static int _macHost;

    /// <summary>
    /// The system that the game runs on. Found out once, and safe on any thread after <see cref="Init"/> ran on the main thread.
    /// </summary>
    public static CoopSystem Kind {
        get {
            var kind = Volatile.Read(ref _kind);
            if (kind >= 0) {
                return (CoopSystem) kind;
            }

            try {
                Init();
                return (CoopSystem) Volatile.Read(ref _kind);
            } catch (UnityException) {
                // Fallback if a background thread asked before Init() ran on the main thread
                return DetectWithoutUnity();
            }
        }
    }

    /// <summary>
    /// Whether the game that runs is the one for Windows, on Windows itself or with Wine.
    /// </summary>
    public static bool IsWindowsGame => Kind is CoopSystem.Windows or CoopSystem.Proton or CoopSystem.CrossOver;

    /// <summary>
    /// Find out what system this is. Has to be called on the main thread before <see cref="Kind"/> is used on other threads.
    /// </summary>
    public static void Init() {
        if (Volatile.Read(ref _kind) >= 0) {
            return;
        }

        var kind = Detect(Application.platform);
        Interlocked.CompareExchange(ref _kind, (int) kind, -1);
    }

    /// <summary>
    /// Get why there is not enough room, or null if there is.
    /// </summary>
    /// <param name="isSplit">Whether each player gets their own half of the screen.</param>
    /// <param name="folders">The folders that will be written to.</param>
    public static string GetProblem(bool isSplit, params string[] folders) {
        var kind = Kind;
        var neededMemory = isSplit ? NeededSplitMemory : NeededMemory;

        var freeMemory = GetFreeMemoryMb(kind);
        if (freeMemory != null) {
            Logger.Info($"Free memory: {freeMemory.Value} MB");

            // A Mac uses nearly all of its memory for something and makes room when it is needed, which Wine does not count
            if (freeMemory.Value < neededMemory && kind != CoopSystem.CrossOver) {
                return $"Not enough free memory for a second player ({freeMemory.Value / 1024f:F1} of {neededMemory / 1024f:F1} GB).\n" +
                       (isSplit && freeMemory.Value >= NeededMemory
                           ? "Choose the shared screen, or close other programs, like your browser."
                           : "Close other programs, like your browser, and try again.");
            }
        }

        foreach (var folder in folders) {
            try {
                var free = GetFreeSpaceMb(kind, folder);
                if (free != null && free.Value < NeededSpace) {
                    var location = kind == CoopSystem.Windows
                        ? $"drive {Path.GetPathRoot(folder)}"
                        : $"the drive with \"{folder}\"";
                    return $"Not enough free space on {location} for a second player.\n" +
                           $"Free up at least {NeededSpace} MB and try again.";
                }
            } catch (Exception e) when (
                e is IOException or ArgumentException or UnauthorizedAccessException
                    or DllNotFoundException or EntryPointNotFoundException
            ) {
                Logger.Warn($"Could not check the free space: {e.Message}");
            }
        }

        return null;
    }

    private static CoopSystem Detect(RuntimePlatform platform) => platform switch {
        RuntimePlatform.WindowsPlayer => DetectWindowsOrWine(),
        RuntimePlatform.LinuxPlayer => CoopSystem.Linux,
        RuntimePlatform.OSXPlayer => CoopSystem.Mac,
        _ => CoopSystem.Unknown
    };

    private static CoopSystem DetectWithoutUnity() {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            return DetectWindowsOrWine();
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
            return CoopSystem.Linux;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) {
            return CoopSystem.Mac;
        }

        return CoopSystem.Unknown;
    }

    /// <summary>
    /// Tell real Windows, Wine or Proton on Linux, and Wine on a Mac apart.
    /// </summary>
    private static CoopSystem DetectWindowsOrWine() {
        var ntdll = GetModuleHandle("ntdll.dll");
        if (ntdll == IntPtr.Zero || GetProcAddress(ntdll, "wine_get_version") == IntPtr.Zero) {
            return CoopSystem.Windows;
        }

        // Wine on Linux (including Proton) counts as Proton, and anywhere else as CrossOver
        if (GetProcAddress(ntdll, "wine_get_host_version") != IntPtr.Zero) {
            try {
                wine_get_host_version(out var sysnamePtr, out _);
                var sysname = sysnamePtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(sysnamePtr) : null;
                if (!string.IsNullOrEmpty(sysname)) {
                    return sysname.Equals("Linux", StringComparison.OrdinalIgnoreCase)
                        ? CoopSystem.Proton
                        : CoopSystem.CrossOver;
                }
            } catch (EntryPointNotFoundException) {
                // Fall back to checking Linux-only paths and variables below
            }
        }

        return File.Exists(@"Z:\proc\meminfo") ||
               !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH"))
            ? CoopSystem.Proton
            : CoopSystem.CrossOver;
    }

    private static long? GetFreeMemoryMb(CoopSystem kind) {
        try {
            return kind switch {
                CoopSystem.Windows or CoopSystem.Proton or CoopSystem.CrossOver => GetWindowsFreeMemoryMb(kind),
                CoopSystem.Linux => GetLinuxFreeMemoryMb(),
                CoopSystem.Mac => GetMacFreeMemoryMb(),
                _ => null
            };
        } catch (Exception e) when (
            e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException
        ) {
            Logger.Warn($"Could not check the free memory: {e.Message}");
            return null;
        }
    }

    private static long? GetWindowsFreeMemoryMb(CoopSystem kind) {
        var status = new MemoryStatus { Length = (uint) Marshal.SizeOf(typeof(MemoryStatus)) };
        if (!GlobalMemoryStatusEx(ref status)) {
            return null;
        }

        // Windows can also give out memory that it keeps on the drive, which has to be enough as well
        var available = kind == CoopSystem.Windows || status.TotalPageFile > 0
            ? System.Math.Min(status.AvailablePhysical, status.AvailablePageFile)
            : status.AvailablePhysical;
        return (long) (available / (ulong) Megabyte);
    }

    private static long? GetLinuxFreeMemoryMb() {
        if (!File.Exists("/proc/meminfo")) {
            return null;
        }

        long? availableKb = null;
        long freeKb = 0;
        long buffersKb = 0;
        long cachedKb = 0;
        long reclaimableKb = 0;
        var hasFallback = false;

        foreach (var line in File.ReadLines("/proc/meminfo")) {
            if (TryParseMemInfoKb(line, "MemAvailable:", out var value)) {
                availableKb = value;
                break;
            }

            if (TryParseMemInfoKb(line, "MemFree:", out value)) {
                freeKb = value;
                hasFallback = true;
            } else if (TryParseMemInfoKb(line, "Buffers:", out value)) {
                buffersKb = value;
            } else if (TryParseMemInfoKb(line, "Cached:", out value)) {
                cachedKb = value;
            } else if (TryParseMemInfoKb(line, "SReclaimable:", out value)) {
                reclaimableKb = value;
            }
        }

        if (availableKb != null) {
            return availableKb.Value / Kilobyte;
        }

        return hasFallback ? (freeKb + buffersKb + cachedKb + reclaimableKb) / Kilobyte : null;
    }

    private static bool TryParseMemInfoKb(string line, string prefix, out long value) {
        value = 0;
        if (!line.StartsWith(prefix, StringComparison.Ordinal)) {
            return false;
        }

        var parts = line.Substring(prefix.Length).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 &&
               long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
               value >= 0;
    }

    private static long? GetMacFreeMemoryMb() {
        var host = (uint) Volatile.Read(ref _macHost);
        if (host == 0) {
            host = mach_host_self();
            if (host != 0) {
                Interlocked.CompareExchange(ref _macHost, unchecked((int) host), 0);
            }
        }

        if (host == 0) {
            return null;
        }

        ulong pageSize = 0;
        var sizeLen = new UIntPtr((uint) sizeof(uint));
        if (sysctlbyname("vm.pagesize", out uint vmPageSize, ref sizeLen, IntPtr.Zero, UIntPtr.Zero) == 0 && vmPageSize > 0) {
            pageSize = vmPageSize;
        } else if (host_page_size(host, out var hostPageSize) == 0) {
            pageSize = (ulong) hostPageSize;
        }

        if (pageSize == 0) {
            return null;
        }

        var count = (uint) (Marshal.SizeOf(typeof(VmStatistics64)) / sizeof(uint));
        if (host_statistics64(host, HostVmInfo64, out var stats, ref count) != 0) {
            return null;
        }

        // On Mac, free_count already includes speculative_count, and inactive_count holds pages that can be reclaimed
        var freePages = (ulong) stats.FreeCount + stats.InactiveCount;
        var freeBytes = freePages > ulong.MaxValue / pageSize ? ulong.MaxValue : freePages * pageSize;
        return (long) (freeBytes / (ulong) Megabyte);
    }

    private static long? GetFreeSpaceMb(CoopSystem kind, string folder) {
        var fullPath = Path.GetFullPath(folder);

        if (kind == CoopSystem.Windows) {
            return new DriveInfo(Path.GetPathRoot(fullPath)).AvailableFreeSpace / Megabyte;
        }

        if (kind is CoopSystem.Proton or CoopSystem.CrossOver) {
            // In Wine/Proton, Path.GetPathRoot("Z:\run\media\...") is "Z:\", which checks Linux "/" instead of the real mount
            var target = GetExistingDirectory(fullPath);
            if (target != null && GetDiskFreeSpaceEx(target, out var freeBytes, out _, out _)) {
                return (long) (freeBytes / (ulong) Megabyte);
            }

            return new DriveInfo(Path.GetPathRoot(fullPath)).AvailableFreeSpace / Megabyte;
        }

        if (IntPtr.Size != 8) {
            return null;
        }

        var existing = GetExistingDirectory(fullPath);
        if (existing == null) {
            return null;
        }

        if (kind == CoopSystem.Linux) {
            if (LinuxStatVfs(ToUtf8(existing), out var stat) == 0) {
                var blockSize = stat.Frsize != 0 ? stat.Frsize : stat.Bsize;
                return BlocksToMb(stat.Bavail, blockSize);
            }

            return null;
        }

        if (kind == CoopSystem.Mac) {
            if (MacStatVfs(ToUtf8(existing), out var stat) == 0) {
                var blockSize = stat.Frsize != 0 ? stat.Frsize : stat.Bsize;
                return BlocksToMb(stat.Bavail, blockSize);
            }

            return null;
        }

        return null;
    }

    private static long? BlocksToMb(ulong availableBlocks, ulong blockSize) {
        if (blockSize == 0) {
            return null;
        }

        var bytes = availableBlocks > ulong.MaxValue / blockSize ? ulong.MaxValue : availableBlocks * blockSize;
        return (long) (bytes / (ulong) Megabyte);
    }

    private static string GetExistingDirectory(string path) {
        var current = path;
        while (!string.IsNullOrEmpty(current)) {
            if (Directory.Exists(current)) {
                return current;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent == current) {
                break;
            }

            current = parent;
        }

        return null;
    }

    private static byte[] ToUtf8(string text) {
        var count = Encoding.UTF8.GetByteCount(text);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(text, 0, text.Length, bytes, 0);
        return bytes;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxStatVfsData {
        public ulong Bsize;
        public ulong Frsize;
        public ulong Blocks;
        public ulong Bfree;
        public ulong Bavail;
        public ulong Files;
        public ulong Ffree;
        public ulong Favail;
        public ulong Fsid;
        public ulong Flag;
        public ulong Namemax;
        public int Spare0;
        public int Spare1;
        public int Spare2;
        public int Spare3;
        public int Spare4;
        public int Spare5;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MacStatVfsData {
        public ulong Bsize;
        public ulong Frsize;
        public uint Blocks;
        public uint Bfree;
        public uint Bavail;
        public uint Files;
        public uint Ffree;
        public uint Favail;
        public ulong Fsid;
        public ulong Flag;
        public ulong Namemax;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VmStatistics64 {
        public uint FreeCount;
        public uint ActiveCount;
        public uint InactiveCount;
        public uint WireCount;
        public ulong ZeroFillCount;
        public ulong Reactivations;
        public ulong Pageins;
        public ulong Pageouts;
        public ulong Faults;
        public ulong CowFaults;
        public ulong Lookups;
        public ulong Hits;
        public ulong Purges;
        public uint PurgeableCount;
        public uint SpeculativeCount;
        public ulong Decompressions;
        public ulong Compressions;
        public ulong Swapins;
        public ulong Swapouts;
        public uint CompressorPageCount;
        public uint ThrottledCount;
        public uint ExternalPageCount;
        public uint InternalPageCount;
        public ulong TotalUncompressedPagesInCompressor;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(
        string directoryName,
        out ulong freeBytesAvailable,
        out ulong totalBytes,
        out ulong totalFreeBytes
    );

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("ntdll.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void wine_get_host_version(out IntPtr sysname, out IntPtr release);

    [DllImport(LibC, EntryPoint = "statvfs", SetLastError = true)]
    private static extern int LinuxStatVfs(byte[] path, out LinuxStatVfsData stat);

    [DllImport(LibSystem, EntryPoint = "statvfs", SetLastError = true)]
    private static extern int MacStatVfs(byte[] path, out MacStatVfsData stat);

    [DllImport(LibSystem)]
    private static extern uint mach_host_self();

    [DllImport(LibSystem)]
    private static extern int host_page_size(uint host, out UIntPtr pageSize);

    [DllImport(LibSystem)]
    private static extern int host_statistics64(uint host, int flavor, out VmStatistics64 info, ref uint count);

    [DllImport(LibSystem, SetLastError = true)]
    private static extern int sysctlbyname(
        string name,
        out uint oldValue,
        ref UIntPtr oldLength,
        IntPtr newValue,
        UIntPtr newLength
    );
}
