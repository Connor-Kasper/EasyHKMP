// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Networking.Client;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Decides what to do until the first packet of the host arrives: wait, try once more, or give up and why.
/// <para>
/// Steam starts to connect when there is a packet to send. If it can't, it drops the packets that wait, and only a new one
/// makes it try again. The DTLS handshake sends one too rarely for that, so without this most of the time would be lost.
/// </para>
/// Nothing in here calls Steam, so it can be tested without it. Except for the reason, it is used by one thread only.
/// </summary>
internal sealed class SteamSessionWatcher {
    /// <summary>
    /// What to do now.
    /// </summary>
    public enum Step {
        /// <summary>
        /// Nothing, Steam is still connecting or the host answered.
        /// </summary>
        Wait,
        /// <summary>
        /// Send the last packet again, which makes Steam try again.
        /// </summary>
        SendAgain,
        /// <summary>
        /// Stop because of the <see cref="SteamSessionWatcher.Reason"/>.
        /// </summary>
        GiveUp
    }

    /// <summary>
    /// The error of Steam for "no error".
    /// </summary>
    public const int NoError = 0;

    /// <summary>
    /// The error of Steam for an account that may not use this game. It is the same number in all versions of Steamworks.
    /// </summary>
    public const int NoRightsToApp = 2;

    /// <summary>
    /// How often to let Steam try to connect.
    /// </summary>
    private const int MaxTries = 2;

    /// <summary>
    /// The time in milliseconds between a failure and the next try.
    /// </summary>
    private const int RetryDelay = 500;

    /// <summary>
    /// The time in milliseconds after starting a new try in which a failure still belongs to the one before. If it does not,
    /// the state of the session shows it later.
    /// </summary>
    private const int SettleTime = 1000;

    /// <summary>
    /// How many tries failed.
    /// </summary>
    private int _numFailed;

    /// <summary>
    /// When to start the next try, or null if none is planned.
    /// </summary>
    private long? _nextTryTime;

    /// <summary>
    /// When the current try started, or null for the first one.
    /// </summary>
    private long? _tryStartTime;

    /// <summary>
    /// Whether it is over.
    /// </summary>
    private bool _hasGivenUp;

    /// <summary>
    /// Whether Steam refused our account.
    /// </summary>
    private volatile bool _isRefused;

    /// <summary>
    /// Whether the computer of the host was reached, even if the game there did not answer.
    /// </summary>
    private volatile bool _isHostReached;

    /// <summary>
    /// Whether a packet of the host arrived. Then there is nothing left to do here.
    /// </summary>
    private volatile bool _isAnswered;

    /// <summary>
    /// Why the host can't be joined, if that ended now.
    /// </summary>
    public ConnectionFailedReason Reason =>
        _isRefused ? ConnectionFailedReason.SteamRefused :
        _isHostReached || _isAnswered ? ConnectionFailedReason.HostSilent :
        ConnectionFailedReason.SteamUnreachable;

    /// <summary>
    /// Tell this that a packet of the host arrived.
    /// </summary>
    public void OnPacketReceived() => _isAnswered = true;

    /// <summary>
    /// Tell this that Steam could not connect.
    /// </summary>
    /// <param name="time">The time in milliseconds since we started to connect.</param>
    /// <param name="error">The error of Steam.</param>
    public void OnSessionFailed(long time, int error) {
        if (_isAnswered || _hasGivenUp) {
            return;
        }

        if (error == NoRightsToApp) {
            // Another try would not change that
            _isRefused = true;
            _hasGivenUp = true;
            return;
        }

        // Steam can tell us twice about the same failure
        if (_nextTryTime != null || time - _tryStartTime < SettleTime) {
            return;
        }

        _numFailed++;
        if (_numFailed >= MaxTries) {
            _hasGivenUp = true;
        } else {
            _nextTryTime = time + RetryDelay;
        }
    }

    /// <summary>
    /// Tell this about the state of the session, in case Steam does not report a failure.
    /// </summary>
    /// <param name="time">The time in milliseconds since we started to connect.</param>
    /// <param name="isActive">Whether we are connected with the computer of the host.</param>
    /// <param name="isConnecting">Whether Steam is trying to connect.</param>
    /// <param name="error">The last error of Steam.</param>
    public void OnSessionState(long time, bool isActive, bool isConnecting, int error) {
        if (isActive) {
            _isHostReached = true;
        } else if (!isConnecting && error != NoError) {
            OnSessionFailed(time, error);
        }
    }

    /// <summary>
    /// Get what to do now.
    /// </summary>
    /// <param name="time">The time in milliseconds since we started to connect.</param>
    public Step GetNextStep(long time) {
        if (_isAnswered) {
            return Step.Wait;
        }

        if (_hasGivenUp) {
            return Step.GiveUp;
        }

        if (_nextTryTime == null || time < _nextTryTime) {
            return Step.Wait;
        }

        _nextTryTime = null;
        _tryStartTime = time;
        return Step.SendAgain;
    }
}
