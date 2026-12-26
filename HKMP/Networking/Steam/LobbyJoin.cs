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
    /// The lobbies that we stopped waiting for.
    /// </summary>
    private readonly HashSet<ulong> _abandonedLobbies = [];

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
    /// <param name="lobby">The ID of the lobby.</param>
    public Answer OnAnswer(ulong lobby) {
        if (IsJoining && lobby == _lobby) {
            _lobby = 0;
            return Answer.Use;
        }

        return _abandonedLobbies.Remove(lobby) ? Answer.Leave : Answer.Ignore;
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
            _abandonedLobbies.Add(_lobby);
        }

        _lobby = 0;
    }
}
