// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// A program that ends together with this one, also when this one crashes. It gets none of our open files and connections.
/// </summary>
internal abstract class HiddenProcess : IDisposable {
    /// <summary>
    /// The ID of the process.
    /// </summary>
    public abstract int Id { get; }

    /// <summary>
    /// Whether the program is still running.
    /// </summary>
    public abstract bool IsRunning { get; }

    /// <summary>
    /// End the program. It gets no time to store anything, which it should not do anyway.
    /// </summary>
    public abstract void Dispose();

    /// <summary>
    /// Start a program.
    /// </summary>
    /// <param name="program">The path of the program.</param>
    /// <param name="arguments">The arguments for the program.</param>
    /// <param name="variables">Environment variables to add. Those with a null value are removed.</param>
    public static HiddenProcess Start(
        string program,
        IReadOnlyList<string> arguments,
        IDictionary<string, string> variables
    ) => Computer.Kind switch {
        CoopSystem.Windows or CoopSystem.Proton or CoopSystem.CrossOver => new WindowsProcess(program, arguments, variables),
        CoopSystem.Linux or CoopSystem.Mac => new UnixProcess(program, arguments, variables),
        _ => throw new PlatformNotSupportedException("local co-op does not work on this system")
    };

    /// <summary>
    /// End the program that is running right now if the program with the given ID ended.
    /// </summary>
    public static void EndWith(int processId) {
        switch (Computer.Kind) {
            case CoopSystem.Windows:
            case CoopSystem.Proton:
            case CoopSystem.CrossOver:
                WindowsProcess.EndWith(processId);
                break;
            case CoopSystem.Linux:
            case CoopSystem.Mac:
                UnixProcess.EndWith(processId);
                break;
            default:
                EndNow();
                break;
        }
    }

    /// <summary>
    /// End the program that is running right now, without giving it time to store anything.
    /// </summary>
    public static void EndNow() {
        switch (Computer.Kind) {
            case CoopSystem.Windows:
            case CoopSystem.Proton:
            case CoopSystem.CrossOver:
                WindowsProcess.EndNow();
                break;
            case CoopSystem.Linux:
            case CoopSystem.Mac:
                UnixProcess.EndNow();
                break;
            default:
                Environment.FailFast("local co-op does not work on this system");
                break;
        }
    }
}
