// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
// Part of the HKMP Steam P2P fork (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Runtime.CompilerServices;
using System.Threading;
using Hkmp.Logging;
using Steamworks;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Thin wrapper around the Steamworks.NET calls used for P2P. Only called through <see cref="SteamP2P"/> or the
/// Steam channel/transport classes, never directly from transport-agnostic code.
/// <para>
/// Uses the classic ISteamNetworking P2P API (SendP2PPacket/ReadP2PPacket), because the Steamworks.NET build that
/// ships with Hollow Knight 1.5.78 predates ISteamNetworkingMessages. The classic API also does NAT traversal and
/// falls back to Steam relay servers.
/// </para>
/// </summary>
internal static class SteamNative {
    /// <summary>
    /// The maximum size of a packet that can be sent with an unreliable send type.
    /// </summary>
    private const int MaxUnreliableSize = 1200;

    /// <summary>
    /// The number of send failures after which logging is throttled.
    /// </summary>
    private const int MaxLoggedSendFailures = 20;

    /// <summary>
    /// Number of send failures so far, for throttling log output.
    /// </summary>
    private static int _sendFailures;

    /// <summary>
    /// Check that the Steam API is initialized by the game and allow relaying P2P traffic.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Initialize(out ulong steamId, out string error) {
        steamId = 0;

        if (!SteamAPI.IsSteamRunning()) {
            error = "Steam client is not running";
            return false;
        }

        // Throws InvalidOperationException if the game did not initialize the Steam API
        var id = SteamUser.GetSteamID();
        if (!id.IsValid()) {
            error = "Steam user is not logged in";
            return false;
        }

        // Allow falling back to Steam relay servers when a direct connection is not possible
        SteamNetworking.AllowP2PPacketRelay(true);

        steamId = id.m_SteamID;
        error = null;
        return true;
    }

    /// <summary>
    /// Send a packet to the given user on the given channel. Packets that fit in a single datagram are sent
    /// unreliably (HKMP has its own reliability layer); larger packets (e.g. DTLS handshake flights) are sent
    /// reliably, because the unreliable send type is limited to <see cref="MaxUnreliableSize"/> bytes.
    /// </summary>
    public static void Send(ulong steamId, byte[] buffer, int offset, int length, int channel) {
        byte[] data;
        if (offset == 0 && length == buffer.Length) {
            data = buffer;
        } else {
            data = new byte[length];
            System.Array.Copy(buffer, offset, data, 0, length);
        }

        var sendType = length <= MaxUnreliableSize ? EP2PSend.k_EP2PSendUnreliable : EP2PSend.k_EP2PSendReliable;

        var success = SteamNetworking.SendP2PPacket(new CSteamID(steamId), data, (uint) length, sendType, channel);
        if (!success) {
            var failures = Interlocked.Increment(ref _sendFailures);
            if (failures <= MaxLoggedSendFailures) {
                Logger.Warn($"Steam SendP2PPacket to {steamId} ({length} bytes) failed");
            }
        }
    }

    /// <summary>
    /// Accept a P2P session with the given user.
    /// </summary>
    public static void AcceptSession(CSteamID steamId) {
        SteamNetworking.AcceptP2PSessionWithUser(steamId);
    }

    /// <summary>
    /// Get the state of the P2P session with the given user.
    /// </summary>
    /// <param name="steamId">The Steam ID of the user.</param>
    /// <param name="isActive">Whether we are connected with their computer.</param>
    /// <param name="isConnecting">Whether Steam is trying to connect.</param>
    /// <param name="error">The last <see cref="EP2PSessionError"/>.</param>
    /// <returns>False if there is no session.</returns>
    public static bool TryGetSession(ulong steamId, out bool isActive, out bool isConnecting, out int error) {
        var hasSession = SteamNetworking.GetP2PSessionState(new CSteamID(steamId), out var state);

        isActive = hasSession && state.m_bConnectionActive != 0;
        isConnecting = hasSession && state.m_bConnecting != 0;
        error = hasSession ? state.m_eP2PSessionError : (int) EP2PSessionError.k_EP2PSessionErrorNone;
        return hasSession;
    }

    /// <summary>
    /// Whether Steam has a connection to its servers. It does not in offline mode, for example.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool IsOnline() => SteamUser.BLoggedOn();

    /// <summary>
    /// Describe the state of the P2P session with the given user, for diagnostics.
    /// </summary>
    public static string DescribeSession(ulong steamId) {
        if (!SteamNetworking.GetP2PSessionState(new CSteamID(steamId), out var state)) {
            return "no session";
        }

        return $"active={state.m_bConnectionActive}, connecting={state.m_bConnecting}, " +
               $"relay={state.m_bUsingRelay}, error={(EP2PSessionError) state.m_eP2PSessionError}, " +
               $"queuedBytes={state.m_nBytesQueuedForSend}, queuedPackets={state.m_nPacketsQueuedForSend}";
    }

    /// <summary>
    /// Close the P2P session with the given user.
    /// </summary>
    public static void CloseSession(ulong steamId) {
        SteamNetworking.CloseP2PSessionWithUser(new CSteamID(steamId));
    }
}

/// <summary>
/// Reads packets from a Steam P2P channel. Not thread-safe: one reader per channel, used from a single receive
/// thread.
/// </summary>
internal sealed class SteamMessageReader {
    /// <summary>
    /// The time in milliseconds between looking for packets while they are coming in.
    /// </summary>
    private const int ActiveWait = 2;

    /// <summary>
    /// The same time if there was no packet for a while, for example because nobody plays over Steam.
    /// </summary>
    private const int IdleWait = 20;

    /// <summary>
    /// After how many milliseconds without a packet that is the case.
    /// </summary>
    private const int IdleTime = 1000;

    /// <summary>
    /// The local channel to read packets from.
    /// </summary>
    private readonly int _channel;

    /// <summary>
    /// Scratch buffer for packets that are larger than the caller's buffer.
    /// </summary>
    private byte[] _scratch = new byte[2048];

    /// <summary>
    /// The tick count of when the last packet was there.
    /// </summary>
    private int _lastPacketTime = System.Environment.TickCount - IdleTime;

    /// <summary>
    /// How many milliseconds to wait before looking again.
    /// </summary>
    public int WaitMillis =>
        unchecked(System.Environment.TickCount - _lastPacketTime) < IdleTime ? ActiveWait : IdleWait;

    public SteamMessageReader(int channel) {
        _channel = channel;
    }

    /// <summary>
    /// Try to read a single packet.
    /// </summary>
    /// <param name="buffer">The buffer to copy the packet data into.</param>
    /// <param name="length">The number of bytes copied.</param>
    /// <param name="senderSteamId">The Steam ID of the sender.</param>
    /// <returns>True if a packet was read, false if no packet is available.</returns>
    public bool TryRead(byte[] buffer, out int length, out ulong senderSteamId) {
        length = 0;
        senderSteamId = 0;

        if (!SteamNetworking.IsP2PPacketAvailable(out var size, _channel)) {
            return false;
        }

        // Empty packets have to be taken out too, otherwise they stay in front of all others
        while (size == 0) {
            if (!SteamNetworking.ReadP2PPacket(_scratch, (uint) _scratch.Length, out _, out _, _channel) ||
                !SteamNetworking.IsP2PPacketAvailable(out size, _channel)) {
                return false;
            }
        }

        _lastPacketTime = System.Environment.TickCount;

        if (size <= buffer.Length) {
            if (!SteamNetworking.ReadP2PPacket(buffer, (uint) buffer.Length, out var read, out var sender, _channel)) {
                return false;
            }

            length = (int) read;
            senderSteamId = sender.m_SteamID;
            return true;
        }

        // The packet does not fit, read it fully and truncate (should not happen with DTLS limits)
        if (_scratch.Length < size) {
            _scratch = new byte[size];
        }

        if (!SteamNetworking.ReadP2PPacket(_scratch, size, out var readLarge, out var largeSender, _channel)) {
            return false;
        }

        Logger.Warn($"Steam packet of {readLarge} bytes exceeds buffer of {buffer.Length} bytes, truncating");
        length = buffer.Length;
        System.Array.Copy(_scratch, buffer, length);
        senderSteamId = largeSender.m_SteamID;
        return true;
    }
}
