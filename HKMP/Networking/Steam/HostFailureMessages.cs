// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Ui;

namespace Hkmp.Networking.Steam;

/// <summary>
/// Decides what the host is told if friends can't join through Steam, and keeps it until the host can see it. Nothing in here
/// calls Steam, so it can be tested without it.
/// </summary>
internal sealed class HostFailureMessages {
    /// <summary>
    /// What the host was told already. Once per game is enough for each message, unless the host asks again.
    /// </summary>
    private readonly HashSet<string> _shown = [];

    /// <summary>
    /// Whether the join code only works over Steam, because it does not have an IP address in it.
    /// </summary>
    private bool _codeNeedsSteam;

    /// <summary>
    /// Whether Steam refused our account. The other messages would say that something still works.
    /// </summary>
    private bool _isRefused;

    /// <summary>
    /// Whether something failed that the host was not told yet.
    /// </summary>
    public bool IsWaiting { get; private set; }

    /// <summary>
    /// Start from the beginning, for a new game.
    /// </summary>
    /// <param name="codeNeedsSteam">Whether the join code only works over Steam.</param>
    public void Reset(bool codeNeedsSteam) {
        _shown.Clear();
        _codeNeedsSteam = codeNeedsSteam;
        Withdraw();
    }

    /// <summary>
    /// Remember that something failed, until the host can be told.
    /// </summary>
    /// <param name="isRefused">Whether Steam refused our account.</param>
    public void OnFailed(bool isRefused) {
        _isRefused |= isRefused;
        IsWaiting = true;
    }

    /// <summary>
    /// Forget what failed, because it works now or because all tries start again.
    /// </summary>
    public void Withdraw() {
        _isRefused = false;
        IsWaiting = false;
    }

    /// <summary>
    /// Allow every message once more. A host who asks for another try gets an answer, also if it is the same as before.
    /// </summary>
    public void OnAskedAgain() => _shown.Clear();

    /// <summary>
    /// Get the message for the host, or null if there is nothing new to say. Only for when the host can see it, because it
    /// counts as shown after that.
    /// </summary>
    /// <param name="isSteamOnline">Whether Steam is running and has a connection to its servers.</param>
    public string TakeNext(bool isSteamOnline) {
        if (!IsWaiting) {
            return null;
        }

        IsWaiting = false;

        // Nothing that sounds better after that one
        if (_shown.Contains(ConnectTexts.SteamRefused)) {
            return null;
        }

        var message = ConnectTexts.GetHostFailed(_isRefused, isSteamOnline, _codeNeedsSteam);
        return _shown.Add(message) ? message : null;
    }
}
