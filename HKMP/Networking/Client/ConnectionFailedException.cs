// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.IO;

namespace Hkmp.Networking.Client;

/// <summary>
/// Exception for when connecting ended for a known reason. It is an IO exception, because DTLS passes those on as they are.
/// </summary>
/// <param name="reason">The reason.</param>
internal class ConnectionFailedException(ConnectionFailedReason reason) : IOException($"Could not connect: {reason}") {
    /// <summary>
    /// The reason that the connection failed.
    /// </summary>
    public ConnectionFailedReason Reason { get; } = reason;
}
