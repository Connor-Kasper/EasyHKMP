// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// A program that ends together with this one, also when this one crashes, because Windows does that. It gets none of our open
/// files and connections.
/// </summary>
internal sealed class WindowsProcess : HiddenProcess {
    private const uint CreateSuspended = 0x4;
    private const uint CreateUnicodeEnvironment = 0x400;
    private const uint CreateNoWindow = 0x08000000;
    private const uint KillOnJobClose = 0x2000;
    private const int ExtendedLimits = 9;
    private const uint WaitTimeout = 0x102;

    private readonly IntPtr _job;
    private readonly IntPtr _process;
    private bool _isDisposed;

    /// <summary>
    /// The ID of the process.
    /// </summary>
    public override int Id { get; }

    /// <summary>
    /// Whether the program is still running.
    /// </summary>
    public override bool IsRunning => !_isDisposed && WaitForSingleObject(_process, 0) == WaitTimeout;

    /// <summary>
    /// Start a program.
    /// </summary>
    /// <param name="program">The path of the program.</param>
    /// <param name="arguments">The arguments for the program.</param>
    /// <param name="variables">Environment variables to add. Those with a null value are removed.</param>
    public WindowsProcess(string program, IReadOnlyList<string> arguments, IDictionary<string, string> variables) {
        _job = CreateJobObject(IntPtr.Zero, null);
        if (_job == IntPtr.Zero) {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var limits = new JobLimits { LimitFlags = KillOnJobClose };
        if (!SetInformationJobObject(_job, ExtendedLimits, ref limits, Marshal.SizeOf(typeof(JobLimits)))) {
            var error = Marshal.GetLastWin32Error();
            CloseHandle(_job);
            throw new Win32Exception(error);
        }

        var environment = Marshal.StringToHGlobalUni(GetEnvironment(variables));
        ProcessInfo info;
        try {
            var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)) };
            if (!CreateProcess(
                    program, BuildCommandLine(program, arguments), IntPtr.Zero, IntPtr.Zero, false,
                    CreateSuspended | CreateUnicodeEnvironment | CreateNoWindow, environment,
                    Path.GetDirectoryName(program), ref startup, out info
                )) {
                var error = Marshal.GetLastWin32Error();
                CloseHandle(_job);
                throw new Win32Exception(error);
            }
        } finally {
            Marshal.FreeHGlobal(environment);
        }

        _process = info.Process;
        Id = info.ProcessId;

        // It does not run yet, so it can't get away from us
        if (!AssignProcessToJobObject(_job, _process)) {
            var error = Marshal.GetLastWin32Error();
            TerminateProcess(_process, 1);
            CloseHandle(info.Thread);
            CloseHandle(_process);
            CloseHandle(_job);
            throw new Win32Exception(error);
        }

        ResumeThread(info.Thread);
        CloseHandle(info.Thread);
    }

    /// <summary>
    /// End the program. It gets no time to store anything, which it should not do anyway.
    /// </summary>
    public override void Dispose() {
        if (_isDisposed) {
            return;
        }

        _isDisposed = true;
        TerminateProcess(_process, 0);
        WaitForSingleObject(_process, 3000);
        CloseHandle(_process);
        CloseHandle(_job);
    }

    /// <summary>
    /// End the program that is running right now if the program with the given ID ended.
    /// </summary>
    public new static void EndWith(int processId) {
        var handle = OpenProcess(0x00100000, false, processId);
        if (handle != IntPtr.Zero) {
            WaitForSingleObject(handle, uint.MaxValue);
        }

        EndNow();
    }

    /// <summary>
    /// End the program that is running right now, without giving it time to store anything.
    /// </summary>
    public new static void EndNow() => TerminateProcess(GetCurrentProcess(), 0);

    private static StringBuilder BuildCommandLine(string program, IReadOnlyList<string> arguments) {
        var command = new StringBuilder();
        command.Append('"').Append(program).Append('"');

        if (arguments == null) {
            return command;
        }

        foreach (var argument in arguments) {
            command.Append(' ');
            AppendArgument(command, argument ?? "");
        }

        return command;
    }

    private static void AppendArgument(StringBuilder command, string argument) {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0) {
            command.Append(argument);
            return;
        }

        command.Append('"');
        var backslashes = 0;
        foreach (var ch in argument) {
            if (ch == '\\') {
                backslashes++;
            } else if (ch == '"') {
                command.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
            } else {
                if (backslashes > 0) {
                    command.Append('\\', backslashes);
                    backslashes = 0;
                }

                command.Append(ch);
            }
        }

        if (backslashes > 0) {
            command.Append('\\', backslashes * 2);
        }

        command.Append('"');
    }

    private static string GetEnvironment(IDictionary<string, string> variables) {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables()) {
            all[(string) entry.Key] = (string) entry.Value;
        }

        if (variables != null) {
            foreach (var variable in variables) {
                all[variable.Key] = variable.Value;
            }
        }

        return string.Concat(all.Where(v => v.Value != null).Select(v => $"{v.Key}={v.Value}\0")) + "\0";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits {
        public long ProcessTime;
        public long JobTime;
        public uint LimitFlags;
        public UIntPtr MinWorkingSet;
        public UIntPtr MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperations;
        public ulong WriteOperations;
        public ulong OtherOperations;
        public ulong ReadBytes;
        public ulong WriteBytes;
        public ulong OtherBytes;
        public UIntPtr ProcessMemory;
        public UIntPtr JobMemory;
        public UIntPtr PeakProcessMemory;
        public UIntPtr PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo {
        public int Size;
        public string Reserved;
        public string Desktop;
        public string Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Columns;
        public int Rows;
        public int Fill;
        public int Flags;
        public short ShowWindow;
        public short ReservedSize;
        public IntPtr ReservedData;
        public IntPtr Input;
        public IntPtr Output;
        public IntPtr Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr security, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref JobLimits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string program, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity, bool inheritHandles,
        uint flags, IntPtr environment, string folder, ref StartupInfo startup, out ProcessInfo info
    );

    [DllImport("kernel32.dll")]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
