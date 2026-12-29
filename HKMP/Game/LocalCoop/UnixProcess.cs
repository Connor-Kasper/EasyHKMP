// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// A program on Linux or Mac that ends together with this one, also when this one crashes. It gets none of our open files and
/// connections, and is always reaped so it leaves no zombie behind.
/// </summary>
internal sealed class UnixProcess : HiddenProcess {
    private const int DisposeTimeoutMs = 3000;
    private const int PollIntervalMs = 250;

    // Shared POSIX constants on Linux and Mac (x86_64 and arm64)
    private const int OpenReadOnly = 0;
    private const int OpenWriteOnly = 1;
    private const int SigKill = 9;
    private const int ErrNoProcess = 3;
    private const int ErrInterrupted = 4;
    private const int ErrBadFd = 9;
    private const int WaitIdPid = 1;
    private const int WaitExited = 4;

    // Linux-only constants (x86_64 and arm64)
    private const int LinuxPrSetPdeathSig = 1;
    private const int LinuxFcntlGetFd = 1;
    private const int LinuxFdCloExec = 1;
    private const int LinuxWaitNoWait = 0x01000000;
    private const int LinuxFileActionsSize = 128; // glibc posix_spawn_file_actions_t is 80 bytes on 64-bit
    private const int LinuxSpawnAttrSize = 512;   // glibc posix_spawnattr_t is 336 bytes on 64-bit

    // Mac-only constants (x86_64 and arm64)
    private const short MacPosixSpawnCloExecDefault = 0x4000;
    private const int MacWaitNoWait = 0x00000020;
    private const short MacEvFiltProc = -5;
    private const ushort MacEvAdd = 0x0001;
    private const ushort MacEvEnable = 0x0004;
    private const ushort MacEvOneShot = 0x0010;
    private const uint MacNoteExit = 0x80000000;

    // Both Linux (128 bytes) and Mac (104 bytes) siginfo_t fit inside this
    private const int SigInfoSize = 256;

    private static bool IsMac => Computer.Kind == CoopSystem.Mac;
    private static bool IsLinux => Computer.Kind == CoopSystem.Linux;

    private readonly object _stateLock = new();
    private bool _hasExited;
    private bool _isReaped;
    private int _isDisposed;

    /// <summary>
    /// The ID of the process.
    /// </summary>
    public override int Id { get; }

    /// <summary>
    /// Whether the program is still running.
    /// </summary>
    public override bool IsRunning {
        get {
            if (Volatile.Read(ref _isDisposed) != 0) {
                return false;
            }

            lock (_stateLock) {
                return !_hasExited;
            }
        }
    }

    /// <summary>
    /// Start a program.
    /// </summary>
    /// <param name="program">The path of the program.</param>
    /// <param name="arguments">The arguments for the program.</param>
    /// <param name="variables">Environment variables to add. Those with a null value are removed.</param>
    public UnixProcess(string program, IReadOnlyList<string> arguments, IDictionary<string, string> variables) {
        if (!IsLinux && !IsMac) {
            throw new PlatformNotSupportedException("local co-op does not work on this system");
        }

        if (string.IsNullOrEmpty(program)) {
            throw new ArgumentException("the path of the program is empty", nameof(program));
        }

        var fullProgram = Path.GetFullPath(program);
        var workingFolder = Path.GetDirectoryName(fullProgram);
        var argv = BuildArguments(fullProgram, arguments);
        var envp = BuildEnvironment(variables);

        var pid = 0;
        Exception startError = null;
        var isStarted = false;
        var startLock = new object();

        // Linux PR_SET_PDEATHSIG follows the thread that started the child, not the whole process. Starting it on a dedicated
        // thread that stays alive until the child is reaped avoids killing player 2 if a ThreadPool thread exits later.
        var reaper = new Thread(() => {
            try {
                pid = Spawn(fullProgram, argv, envp, workingFolder);
            } catch (Exception e) {
                lock (startLock) {
                    startError = e;
                    isStarted = true;
                    Monitor.Pulse(startLock);
                }

                return;
            }

            lock (startLock) {
                isStarted = true;
                Monitor.Pulse(startLock);
            }

            Reap(pid);
        }) {
            IsBackground = true,
            Name = "HKMP process reaper"
        };

        reaper.Start();

        lock (startLock) {
            while (!isStarted) {
                Monitor.Wait(startLock);
            }
        }

        if (startError != null) {
            ExceptionDispatchInfo.Capture(startError).Throw();
        }

        Id = pid;
    }

    /// <summary>
    /// End the program. It gets no time to store anything, which it should not do anyway.
    /// </summary>
    public override void Dispose() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) {
            return;
        }

        lock (_stateLock) {
            // Reap() marks _hasExited before calling waitpid(), so while !_hasExited the PID cannot be reused yet
            if (!_hasExited) {
                Kill(Id, SigKill);
            }

            var watch = Stopwatch.StartNew();
            while (!_isReaped) {
                var remaining = DisposeTimeoutMs - watch.ElapsedMilliseconds;
                if (remaining <= 0) {
                    break;
                }

                Monitor.Wait(_stateLock, (int) remaining);
            }
        }
    }

    /// <summary>
    /// End the program that is running right now if the program with the given ID ended.
    /// </summary>
    public new static void EndWith(int processId) {
        if (processId <= 1) {
            EndNow();
            return;
        }

        if (IsLinux) {
            WaitForParentLinux(processId);
        } else if (IsMac) {
            WaitForParentMac(processId);
        }

        EndNow();
    }

    /// <summary>
    /// End the program that is running right now, without giving it time to store anything.
    /// </summary>
    public new static void EndNow() {
        if (IsMac) {
            MacNative.ExitImmediate(0);
            MacNative.Kill(MacNative.GetPid(), SigKill);
        } else if (IsLinux) {
            LinuxNative.ExitImmediate(0);
            LinuxNative.Kill(LinuxNative.GetPid(), SigKill);
        } else {
            Environment.FailFast("local co-op does not work on this system");
        }
    }

    private void Reap(int pid) {
        // Wait without reaping first so the PID stays reserved until _hasExited is recorded under _stateLock
        var sigInfo = Marshal.AllocHGlobal(SigInfoSize);
        int waitIdResult;
        try {
            ZeroMemory(sigInfo, SigInfoSize);
            do {
                waitIdResult = IsMac
                    ? MacNative.WaitId(WaitIdPid, (uint) pid, sigInfo, WaitExited | MacWaitNoWait)
                    : LinuxNative.WaitId(WaitIdPid, (uint) pid, sigInfo, WaitExited | LinuxWaitNoWait);
            } while (waitIdResult == -1 && Marshal.GetLastWin32Error() == ErrInterrupted);
        } finally {
            Marshal.FreeHGlobal(sigInfo);
        }

        // Only mark exited early if waitid actually saw the child exit; if waitid failed, keep _hasExited false until waitpid
        // returns so IsRunning stays accurate and Dispose() still sends SIGKILL
        if (waitIdResult == 0) {
            lock (_stateLock) {
                _hasExited = true;
            }
        }

        int waitPidResult;
        do {
            waitPidResult = IsMac
                ? MacNative.WaitPid(pid, out _, 0)
                : LinuxNative.WaitPid(pid, out _, 0);
        } while (waitPidResult == -1 && Marshal.GetLastWin32Error() == ErrInterrupted);

        lock (_stateLock) {
            _hasExited = true;
            _isReaped = true;
            Monitor.PulseAll(_stateLock);
        }
    }

    private static int Spawn(string program, IList<string> argv, IList<string> envp, string workingFolder) {
        var allocations = new List<IntPtr>();
        try {
            var programPtr = AllocUtf8(program, allocations);
            var devNullPtr = AllocUtf8("/dev/null", allocations);
            var folderPtr = string.IsNullOrEmpty(workingFolder) ? IntPtr.Zero : AllocUtf8(workingFolder, allocations);
            var argvPtr = AllocStringArray(argv, allocations);
            var envpPtr = AllocStringArray(envp, allocations);

            return IsMac
                ? SpawnMac(programPtr, devNullPtr, folderPtr, argvPtr, envpPtr)
                : SpawnLinux(programPtr, devNullPtr, folderPtr, argvPtr, envpPtr);
        } finally {
            for (var i = allocations.Count - 1; i >= 0; i--) {
                Marshal.FreeHGlobal(allocations[i]);
            }
        }
    }

    private static int SpawnLinux(IntPtr program, IntPtr devNull, IntPtr folder, IntPtr argv, IntPtr envp) {
        var actions = Marshal.AllocHGlobal(LinuxFileActionsSize);
        var attr = Marshal.AllocHGlobal(LinuxSpawnAttrSize);
        var actionsReady = false;
        var attrReady = false;

        try {
            ZeroMemory(actions, LinuxFileActionsSize);
            ZeroMemory(attr, LinuxSpawnAttrSize);

            CheckPosixError(LinuxNative.SpawnFileActionsInit(actions), "posix_spawn_file_actions_init");
            actionsReady = true;

            CheckPosixError(LinuxNative.SpawnAttrInit(attr), "posix_spawnattr_init");
            attrReady = true;

            CheckPosixError(LinuxNative.SpawnFileActionsAddOpen(actions, 0, devNull, OpenReadOnly, 0), "addopen(stdin)");
            CheckPosixError(LinuxNative.SpawnFileActionsAddOpen(actions, 1, devNull, OpenWriteOnly, 0), "addopen(stdout)");
            CheckPosixError(LinuxNative.SpawnFileActionsAddOpen(actions, 2, devNull, OpenWriteOnly, 0), "addopen(stderr)");

            if (folder != IntPtr.Zero) {
                try {
                    CheckPosixError(LinuxNative.SpawnFileActionsAddChdirNp(actions, folder), "addchdir_np");
                } catch (EntryPointNotFoundException) {
                    // Older glibc (< 2.29, e.g. Steam Linux Runtime Soldier) lacks addchdir_np; Unity finds its data from argv[0]
                }
            }

            CloseOpenDescriptorsLinux(actions);

            var error = LinuxNative.PosixSpawn(out var pid, program, actions, attr, argv, envp);
            CheckPosixError(error, "posix_spawn");
            return pid;
        } finally {
            if (attrReady) {
                LinuxNative.SpawnAttrDestroy(attr);
            }

            if (actionsReady) {
                LinuxNative.SpawnFileActionsDestroy(actions);
            }

            Marshal.FreeHGlobal(attr);
            Marshal.FreeHGlobal(actions);
        }
    }

    private static void CloseOpenDescriptorsLinux(IntPtr actions) {
        try {
            CheckPosixError(LinuxNative.SpawnFileActionsAddCloseFromNp(actions, 3), "addclosefrom_np");
            return;
        } catch (EntryPointNotFoundException) {
            // glibc < 2.34 (including Steam Linux Runtime Soldier and Sniper) lacks addclosefrom_np
        }

        if (!Directory.Exists("/proc/self/fd")) {
            return;
        }

        string[] entries;
        try {
            entries = Directory.GetFileSystemEntries("/proc/self/fd");
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return;
        }

        foreach (var entry in entries) {
            if (!int.TryParse(Path.GetFileName(entry), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fd) || fd < 3) {
                continue;
            }

            // Skip descriptors that were already closed (such as the one reading /proc/self/fd) or already close on exec
            var flags = LinuxNative.Fcntl(fd, LinuxFcntlGetFd);
            if (flags < 0 || (flags & LinuxFdCloExec) != 0) {
                continue;
            }

            // Ignore EBADF if a descriptor is above the soft RLIMIT_NOFILE or raced with another thread
            var error = LinuxNative.SpawnFileActionsAddClose(actions, fd);
            if (error != 0 && error != ErrBadFd) {
                CheckPosixError(error, "addclose");
            }
        }
    }

    private static int SpawnMac(IntPtr program, IntPtr devNull, IntPtr folder, IntPtr argv, IntPtr envp) {
        var actions = IntPtr.Zero;
        var attr = IntPtr.Zero;
        var actionsReady = false;
        var attrReady = false;

        try {
            CheckPosixError(MacNative.SpawnFileActionsInit(ref actions), "posix_spawn_file_actions_init");
            actionsReady = true;

            CheckPosixError(MacNative.SpawnAttrInit(ref attr), "posix_spawnattr_init");
            attrReady = true;

            // Close every inherited file descriptor automatically except stdin/stdout/stderr opened below
            CheckPosixError(MacNative.SpawnAttrSetFlags(ref attr, MacPosixSpawnCloExecDefault), "posix_spawnattr_setflags");

            CheckPosixError(MacNative.SpawnFileActionsAddOpen(ref actions, 0, devNull, OpenReadOnly, 0), "addopen(stdin)");
            CheckPosixError(MacNative.SpawnFileActionsAddOpen(ref actions, 1, devNull, OpenWriteOnly, 0), "addopen(stdout)");
            CheckPosixError(MacNative.SpawnFileActionsAddOpen(ref actions, 2, devNull, OpenWriteOnly, 0), "addopen(stderr)");

            if (folder != IntPtr.Zero) {
                try {
                    CheckPosixError(MacNative.SpawnFileActionsAddChdirNp(ref actions, folder), "addchdir_np");
                } catch (EntryPointNotFoundException) {
                    // Older macOS (< 10.15) lacks addchdir_np
                }
            }

            var error = MacNative.PosixSpawn(out var pid, program, ref actions, ref attr, argv, envp);
            CheckPosixError(error, "posix_spawn");
            return pid;
        } finally {
            if (attrReady) {
                MacNative.SpawnAttrDestroy(ref attr);
            }

            if (actionsReady) {
                MacNative.SpawnFileActionsDestroy(ref actions);
            }
        }
    }

    private static void WaitForParentLinux(int processId) {
        // Ask the kernel to SIGKILL this process as soon as the parent's spawning thread ends, then check getppid() right away
        // in case the parent ended before prctl() ran. Because SecondCopy calls EndWith on a secondary thread, the getppid()
        // check below also guarantees exit within PollIntervalMs even if PR_SET_PDEATHSIG does not fire.
        LinuxNative.Prctl(LinuxPrSetPdeathSig, (UIntPtr) (uint) SigKill, UIntPtr.Zero, UIntPtr.Zero, UIntPtr.Zero);

        while (true) {
            if (LinuxNative.GetParentPid() != processId) {
                return;
            }

            if (LinuxNative.Kill(processId, 0) != 0 && Marshal.GetLastWin32Error() == ErrNoProcess) {
                return;
            }

            Thread.Sleep(PollIntervalMs);
        }
    }

    private static void WaitForParentMac(int processId) {
        var kq = MacNative.Kqueue();
        if (kq >= 0) {
            try {
                var change = new MacKevent {
                    Ident = (UIntPtr) (uint) processId,
                    Filter = MacEvFiltProc,
                    Flags = (ushort) (MacEvAdd | MacEvEnable | MacEvOneShot),
                    FilterFlags = MacNoteExit,
                    Data = IntPtr.Zero,
                    UserData = IntPtr.Zero
                };

                int registerResult;
                do {
                    registerResult = MacNative.KeventRegister(kq, ref change, 1, IntPtr.Zero, 0, IntPtr.Zero);
                } while (registerResult == -1 && Marshal.GetLastWin32Error() == ErrInterrupted);

                if (registerResult == -1 && Marshal.GetLastWin32Error() == ErrNoProcess) {
                    return;
                }

                if (registerResult == 0) {
                    // Close the race where the parent exited before registration (even if its PID was reused)
                    if (MacNative.GetParentPid() != processId) {
                        return;
                    }

                    int waitResult;
                    do {
                        waitResult = MacNative.KeventWait(kq, IntPtr.Zero, 0, out _, 1, IntPtr.Zero);
                    } while (waitResult == -1 && Marshal.GetLastWin32Error() == ErrInterrupted);

                    if (waitResult > 0) {
                        return;
                    }
                }
            } finally {
                MacNative.Close(kq);
            }
        }

        // Fallback if kqueue failed unexpectedly
        while (MacNative.GetParentPid() == processId) {
            if (MacNative.Kill(processId, 0) != 0 && Marshal.GetLastWin32Error() == ErrNoProcess) {
                return;
            }

            Thread.Sleep(PollIntervalMs);
        }
    }

    private static void Kill(int pid, int signal) {
        if (IsMac) {
            MacNative.Kill(pid, signal);
        } else if (IsLinux) {
            LinuxNative.Kill(pid, signal);
        }
    }

    private static List<string> BuildArguments(string program, IReadOnlyList<string> arguments) {
        var result = new List<string>(1 + (arguments?.Count ?? 0)) { program };
        if (arguments != null) {
            foreach (var argument in arguments) {
                result.Add(argument ?? "");
            }
        }

        return result;
    }

    private static List<string> BuildEnvironment(IDictionary<string, string> variables) {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables()) {
            var key = (string) entry.Key;
            var value = (string) entry.Value;
            if (!string.IsNullOrEmpty(key) && value != null) {
                all[key] = value;
            }
        }

        if (variables != null) {
            foreach (var variable in variables) {
                if (string.IsNullOrEmpty(variable.Key)) {
                    continue;
                }

                if (variable.Value == null) {
                    all.Remove(variable.Key);
                } else {
                    all[variable.Key] = variable.Value;
                }
            }
        }

        var result = new List<string>(all.Count);
        foreach (var pair in all) {
            if (pair.Key.IndexOf('=') >= 0 || pair.Key.IndexOf('\0') >= 0 || pair.Value.IndexOf('\0') >= 0) {
                continue;
            }

            result.Add($"{pair.Key}={pair.Value}");
        }

        return result;
    }

    private static IntPtr AllocUtf8(string value, List<IntPtr> allocations) {
        var bytes = Encoding.UTF8.GetBytes(value);
        var pointer = Marshal.AllocHGlobal(bytes.Length + 1);
        allocations.Add(pointer);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        Marshal.WriteByte(pointer, bytes.Length, 0);
        return pointer;
    }

    private static IntPtr AllocStringArray(IList<string> values, List<IntPtr> allocations) {
        var array = Marshal.AllocHGlobal((values.Count + 1) * IntPtr.Size);
        allocations.Add(array);
        for (var i = 0; i < values.Count; i++) {
            var item = AllocUtf8(values[i], allocations);
            Marshal.WriteIntPtr(array, i * IntPtr.Size, item);
        }

        Marshal.WriteIntPtr(array, values.Count * IntPtr.Size, IntPtr.Zero);
        return array;
    }

    private static void ZeroMemory(IntPtr pointer, int length) {
        for (var i = 0; i < length; i++) {
            Marshal.WriteByte(pointer, i, 0);
        }
    }

    private static void CheckPosixError(int error, string operation) {
        if (error != 0) {
            throw new Win32Exception(error, $"{operation} failed with errno {error}");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MacKevent {
        public UIntPtr Ident;
        public short Filter;
        public ushort Flags;
        public uint FilterFlags;
        public IntPtr Data;
        public IntPtr UserData;
    }

    private static class LinuxNative {
        private const string LibC = "libc.so.6";

        [DllImport(LibC, EntryPoint = "posix_spawn")]
        public static extern int PosixSpawn(
            out int pid, IntPtr path, IntPtr fileActions, IntPtr attrp, IntPtr argv, IntPtr envp
        );

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_init")]
        public static extern int SpawnFileActionsInit(IntPtr fileActions);

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_destroy")]
        public static extern int SpawnFileActionsDestroy(IntPtr fileActions);

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_addopen")]
        public static extern int SpawnFileActionsAddOpen(
            IntPtr fileActions, int fd, IntPtr path, int flags, uint mode
        );

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_addclose")]
        public static extern int SpawnFileActionsAddClose(IntPtr fileActions, int fd);

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_addclosefrom_np")]
        public static extern int SpawnFileActionsAddCloseFromNp(IntPtr fileActions, int lowFd);

        [DllImport(LibC, EntryPoint = "posix_spawn_file_actions_addchdir_np")]
        public static extern int SpawnFileActionsAddChdirNp(IntPtr fileActions, IntPtr path);

        [DllImport(LibC, EntryPoint = "posix_spawnattr_init")]
        public static extern int SpawnAttrInit(IntPtr attr);

        [DllImport(LibC, EntryPoint = "posix_spawnattr_destroy")]
        public static extern int SpawnAttrDestroy(IntPtr attr);

        [DllImport(LibC, EntryPoint = "fcntl", SetLastError = true)]
        public static extern int Fcntl(int fd, int cmd);

        [DllImport(LibC, EntryPoint = "prctl", SetLastError = true)]
        public static extern int Prctl(int option, UIntPtr arg2, UIntPtr arg3, UIntPtr arg4, UIntPtr arg5);

        [DllImport(LibC, EntryPoint = "waitid", SetLastError = true)]
        public static extern int WaitId(int idType, uint id, IntPtr sigInfo, int options);

        [DllImport(LibC, EntryPoint = "waitpid", SetLastError = true)]
        public static extern int WaitPid(int pid, out int status, int options);

        [DllImport(LibC, EntryPoint = "kill", SetLastError = true)]
        public static extern int Kill(int pid, int signal);

        [DllImport(LibC, EntryPoint = "getpid")]
        public static extern int GetPid();

        [DllImport(LibC, EntryPoint = "getppid")]
        public static extern int GetParentPid();

        [DllImport(LibC, EntryPoint = "_exit")]
        public static extern void ExitImmediate(int status);
    }

    private static class MacNative {
        private const string LibSystem = "/usr/lib/libSystem.B.dylib";

        [DllImport(LibSystem, EntryPoint = "posix_spawn")]
        public static extern int PosixSpawn(
            out int pid, IntPtr path, ref IntPtr fileActions, ref IntPtr attrp, IntPtr argv, IntPtr envp
        );

        [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_init")]
        public static extern int SpawnFileActionsInit(ref IntPtr fileActions);

        [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_destroy")]
        public static extern int SpawnFileActionsDestroy(ref IntPtr fileActions);

        [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_addopen")]
        public static extern int SpawnFileActionsAddOpen(
            ref IntPtr fileActions, int fd, IntPtr path, int flags, uint mode
        );

        [DllImport(LibSystem, EntryPoint = "posix_spawn_file_actions_addchdir_np")]
        public static extern int SpawnFileActionsAddChdirNp(ref IntPtr fileActions, IntPtr path);

        [DllImport(LibSystem, EntryPoint = "posix_spawnattr_init")]
        public static extern int SpawnAttrInit(ref IntPtr attr);

        [DllImport(LibSystem, EntryPoint = "posix_spawnattr_destroy")]
        public static extern int SpawnAttrDestroy(ref IntPtr attr);

        [DllImport(LibSystem, EntryPoint = "posix_spawnattr_setflags")]
        public static extern int SpawnAttrSetFlags(ref IntPtr attr, short flags);

        [DllImport(LibSystem, EntryPoint = "waitid", SetLastError = true)]
        public static extern int WaitId(int idType, uint id, IntPtr sigInfo, int options);

        [DllImport(LibSystem, EntryPoint = "waitpid", SetLastError = true)]
        public static extern int WaitPid(int pid, out int status, int options);

        [DllImport(LibSystem, EntryPoint = "kill", SetLastError = true)]
        public static extern int Kill(int pid, int signal);

        [DllImport(LibSystem, EntryPoint = "getpid")]
        public static extern int GetPid();

        [DllImport(LibSystem, EntryPoint = "getppid")]
        public static extern int GetParentPid();

        [DllImport(LibSystem, EntryPoint = "_exit")]
        public static extern void ExitImmediate(int status);

        [DllImport(LibSystem, EntryPoint = "kqueue", SetLastError = true)]
        public static extern int Kqueue();

        [DllImport(LibSystem, EntryPoint = "kevent", SetLastError = true)]
        public static extern int KeventRegister(
            int kq, ref MacKevent changeList, int nChanges, IntPtr eventList, int nEvents, IntPtr timeout
        );

        [DllImport(LibSystem, EntryPoint = "kevent", SetLastError = true)]
        public static extern int KeventWait(
            int kq, IntPtr changeList, int nChanges, out MacKevent eventList, int nEvents, IntPtr timeout
        );

        [DllImport(LibSystem, EntryPoint = "close", SetLastError = true)]
        public static extern int Close(int fd);
    }
}
