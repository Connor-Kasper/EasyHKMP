// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// The panel that the host sees in the pause menu, for inviting friends and removing players.
/// </summary>
internal class HostInterface {
    private const float Width = 340f;
    private const float KickWidth = 90f;
    private const float Spacing = 10f;
    private const float CenterX = 1920f - Width / 2f - 40f;
    private const float TopY = 1080f - 60f;

    /// <summary>
    /// The maximum number of players to show.
    /// </summary>
    private const int MaxPlayers = 8;

    /// <summary>
    /// The time in seconds between refreshes of the player list.
    /// </summary>
    private const float RefreshTime = 1f;

    private readonly ComponentGroup _group;

    private readonly ComponentGroup _steamGroup;

    private readonly ITextComponent _codeText;

    private readonly ITextComponent _playersText;

    private readonly ButtonComponent _copyButton;

    private readonly ITextComponent[] _playerTexts = new ITextComponent[MaxPlayers];

    private readonly ButtonComponent[] _kickButtons = new ButtonComponent[MaxPlayers];

    private string _joinCode;

    private bool _hosting;

    private bool _paused;

    /// <summary>
    /// The ID of the player whose kick button was pressed once and that needs a second press, or null.
    /// </summary>
    private ushort? _confirmKickId;

    /// <summary>
    /// Function to get the ID and name of the connected players, except the host.
    /// </summary>
    public Func<List<(ushort Id, string Name)>> GetOtherPlayers { get; set; }

    /// <summary>
    /// Event that is called when the host wants to remove the player with the given ID.
    /// </summary>
    public event Action<ushort> KickEvent;

    public HostInterface() {
        _group = new ComponentGroup(false);
        _steamGroup = new ComponentGroup(true, _group);

        var y = TopY;
        CreateText(_group, CenterX, y, Width, "You are hosting", TextAnchor.MiddleCenter);
        y -= 40f;

        _codeText = CreateText(_steamGroup, CenterX, y, Width, "", TextAnchor.MiddleCenter);
        y -= 40f;

        _copyButton = CreateButton(_steamGroup, CenterX, y, Width, "Copy join code");
        _copyButton.SetOnPress(() => {
            GUIUtility.systemCopyBuffer = _joinCode;
            _copyButton.SetText("Copied!");
        });
        y -= ButtonComponent.DefaultHeight + Spacing;

        var inviteButton = CreateButton(_steamGroup, CenterX, y, Width, "Invite Steam friends");
        inviteButton.SetOnPress(() => inviteButton.SetText(
            SteamLobby.OpenInviteDialog() ? "Invite Steam friends" : "Not ready, try again"
        ));
        y -= ButtonComponent.DefaultHeight + Spacing * 2f;

        _playersText = CreateText(_group, CenterX, y, Width, "", TextAnchor.MiddleCenter);
        y -= 40f;

        for (var i = 0; i < MaxPlayers; i++) {
            _playerTexts[i] = CreateText(
                _group, CenterX - KickWidth / 2f, y, Width - KickWidth - Spacing, "", TextAnchor.MiddleLeft
            );
            _kickButtons[i] = CreateButton(_group, CenterX + Width / 2f - KickWidth / 2f, y, KickWidth, "Kick");
            y -= ButtonComponent.DefaultHeight + Spacing;
        }

        MonoBehaviourUtil.Instance.StartCoroutine(RefreshRoutine());
    }

    /// <summary>
    /// Callback method for when hosting starts.
    /// </summary>
    /// <param name="joinCode">The code for joining, or null if the game is not hosted over Steam.</param>
    public void OnHostingStarted(string joinCode) {
        _hosting = true;
        _joinCode = joinCode;
        _codeText.SetText($"Code: {joinCode}");
        _steamGroup.SetActive(joinCode != null);

        UpdateActive();
    }

    /// <summary>
    /// Callback method for when hosting stops.
    /// </summary>
    public void OnHostingStopped() {
        _hosting = false;
        _joinCode = null;

        UpdateActive();
    }

    /// <summary>
    /// Set whether the game is paused.
    /// </summary>
    public void SetPaused(bool paused) {
        _paused = paused;
        _confirmKickId = null;
        _copyButton.SetText("Copy join code");

        UpdateActive();
    }

    private void UpdateActive() {
        _group.SetActive(_hosting && _paused);

        if (_group.IsActive()) {
            Refresh();
        }
    }

    private IEnumerator RefreshRoutine() {
        while (true) {
            yield return new WaitForSecondsRealtime(RefreshTime);

            if (_group.IsActive()) {
                Refresh();
            }
        }
        // ReSharper disable once IteratorNeverReturns
    }

    private void Refresh() {
        var players = GetOtherPlayers?.Invoke() ?? [];

        _playersText.SetText(players.Count == 0 ? "Nobody has joined yet" : $"Players with you: {players.Count}");

        for (var i = 0; i < MaxPlayers; i++) {
            var visible = i < players.Count;
            _playerTexts[i].SetActive(visible);
            _kickButtons[i].SetActive(visible);

            if (!visible) {
                continue;
            }

            var (id, name) = players[i];
            _playerTexts[i].SetText(name);
            _kickButtons[i].SetText(_confirmKickId == id ? "Sure?" : "Kick");
            _kickButtons[i].SetOnPress(() => {
                if (_confirmKickId == id) {
                    _confirmKickId = null;
                    KickEvent?.Invoke(id);
                } else {
                    _confirmKickId = id;
                }

                Refresh();
            });
        }
    }

    private static ITextComponent CreateText(
        ComponentGroup group,
        float x,
        float y,
        float width,
        string text,
        TextAnchor alignment
    ) => new TextComponent(
        group,
        new Vector2(x, y),
        new Vector2(width, 30f),
        text,
        UiManager.SubTextFontSize,
        alignment: alignment
    );

    private static ButtonComponent CreateButton(ComponentGroup group, float x, float y, float width, string text) => new(
        group,
        new Vector2(x, y),
        new Vector2(width, ButtonComponent.DefaultHeight),
        text,
        TextureManager.ButtonBg,
        FontManager.UIFontRegular,
        UiManager.NormalFontSize
    );
}
