// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Keeps track of which lobby of a friend we are joining, so every join ends in exactly one answer. Nothing in here calls
/// Steam, so it can be tested without it.
/// </summary>
internal sealed class LobbyJoin {
    /// <summary>
    /// What to do when Steam says that we entered a lobby, or could not.
    /// </summary>
    public enum Answer {
        /// <summary>
        /// This is the one that we are joining.
        /// </summary>
        Use,
        /// <summary>
        /// We stopped waiting for this one, so leave it again.
        /// </summary>
        Leave,
        /// <summary>
        /// We did not ask for this one, for example because another mod did.
        /// </summary>
        Ignore
    }

    /// <summary>
    /// The numbers of joins that we stopped waiting for.
    /// </summary>
    private readonly HashSet<int> _abandonedJoins = [];

    /// <summary>
    /// The lobby that we are joining, or 0 if none.
    /// </summary>
    private ulong _lobby;

    /// <summary>
    /// The number of times that we started to join a lobby.
    /// </summary>
    private int _number;

    /// <summary>
    /// Whether we are waiting for an answer.
    /// </summary>
    public bool IsJoining => _lobby != 0;

    /// <summary>
    /// Start to join a lobby. If we are joining another one, that one is abandoned.
    /// </summary>
    /// <param name="lobby">The ID of the lobby.</param>
    /// <param name="number">The number for <see cref="TryTimeOut"/>.</param>
    /// <returns>False if we are joining it already.</returns>
    public bool TryStart(ulong lobby, out int number) {
        number = _number;
        if (lobby == _lobby) {
            return false;
        }

        Cancel();

        _lobby = lobby;
        number = ++_number;
        return true;
    }

    /// <summary>
    /// Handle an answer of Steam.
    /// </summary>
    /// <param name="number">The number from <see cref="TryStart"/>.</param>
    /// <param name="lobby">The ID of the lobby.</param>
    /// <param name="isEntered">Whether we are in the lobby now.</param>
    public Answer OnAnswer(int number, ulong lobby, bool isEntered) {
        // If the player chose the same friend again, being in the lobby is enough, no matter for which of the two tries
        if (IsJoining && (number == _number || isEntered && lobby == _lobby)) {
            _abandonedJoins.Remove(number);
            _lobby = 0;
            return Answer.Use;
        }

        return _abandonedJoins.Remove(number) ? Answer.Leave : Answer.Ignore;
    }

    /// <summary>
    /// Stop waiting because it takes too long.
    /// </summary>
    /// <param name="number">The number from <see cref="TryStart"/>.</param>
    /// <returns>False if that one is over already.</returns>
    public bool TryTimeOut(int number) {
        if (!IsJoining || number != _number) {
            return false;
        }

        Cancel();
        return true;
    }

    /// <summary>
    /// Stop waiting.
    /// </summary>
    public void Cancel() {
        if (IsJoining) {
            _abandonedJoins.Add(_number);
        }

        _lobby = 0;
    }
}
