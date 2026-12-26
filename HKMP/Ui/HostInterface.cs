// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Ui;

/// <summary>
/// The panel that the host sees in the pause menu, for inviting friends, giving permissions and removing players.
/// </summary>
internal class HostInterface {
    private const float Width = 520f;
    private const float InnerWidth = Width - PanelStyle.Padding * 2f;
    private const float AllowWidth = 120f;
    private const float KickWidth = 90f;
    private const float NameWidth = InnerWidth - AllowWidth - KickWidth - Spacing * 2f;
    private const float Spacing = PanelStyle.Spacing;
    private const float CenterX = 1920f - Width / 2f - 30f;
    private const float Left = CenterX - InnerWidth / 2f;
    private const float Right = CenterX + InnerWidth / 2f;
    private const float TopY = 1080f - 30f;

    private const float HeaderBottomY = TopY - PanelStyle.HeaderHeight;

    /// <summary>
    /// The width and vertical position of the buttons below the join code.
    /// </summary>
    private const float ButtonWidth = (InnerWidth - Spacing) / 2f;
    private const float ButtonY = HeaderBottomY - 112f;

    private const float RowHeight = 50f;

    private const string CopyText = "Copy join code";

    /// <summary>
    /// What stands in place of the join code until the button is pressed, so that streams and recordings do not show it.
    /// </summary>
    private const string HiddenCode = "Hidden until you copy it";
    private const string InviteText = "Invite Steam friends";

    private const int NameFontSize = 28;

    /// <summary>
    /// The maximum number of players to show.
    /// </summary>
    private const int MaxPlayers = 8;

    /// <summary>
    /// The time in seconds between refreshes of the player list.
    /// </summary>
    private const float RefreshTime = 1f;

    private readonly ComponentGroup _group;

    /// <summary>
    /// The join code and the buttons for inviting.
    /// </summary>
    private readonly ComponentGroup _codeGroup;

    private readonly ImageComponent _background;

    private readonly ITextComponent _codeText;

    private readonly ButtonComponent _copyButton;

    /// <summary>
    /// The button for inviting through Steam.
    /// </summary>
    private readonly ButtonComponent _inviteButton;

    /// <summary>
    /// The components that move up if there is no join code.
    /// </summary>
    private readonly ImageComponent _playersLine;
    private readonly ITextComponent _playersText;
    private readonly ITextComponent _explanationText;

    private readonly TextComponent[] _playerTexts = new TextComponent[MaxPlayers];

    private readonly ButtonComponent[] _allowButtons = new ButtonComponent[MaxPlayers];

    private readonly ButtonComponent[] _kickButtons = new ButtonComponent[MaxPlayers];

    /// <summary>
    /// The text for players that do not fit in the list.
    /// </summary>
    private readonly ITextComponent _moreText;

    private string _joinCode;

    private bool _hosting;

    private bool _paused;

    /// <summary>
    /// The ID of the player whose kick button was pressed once and that needs a second press, or null.
    /// </summary>
    private ushort? _confirmKickId;

    /// <summary>
    /// Function to get the ID and name of the connected players, except the host, and whether they can change rules.
    /// </summary>
    public Func<List<(ushort Id, string Name, bool IsAllowed)>> GetOtherPlayers { get; set; }

    /// <summary>
    /// Event that is called when the host wants to remove the player with the given ID.
    /// </summary>
    public event Action<ushort> KickEvent;

    /// <summary>
    /// Event that is called when the host allows or disallows the player with the given ID to change rules.
    /// </summary>
    public event Action<ushort, bool> PermissionEvent;

    public HostInterface() {
        _group = new ComponentGroup(false);
        _codeGroup = new ComponentGroup(true, _group);

        // This goes first, so it is behind everything else
        _background = new ImageComponent(
            _group, new Vector2(CenterX, TopY), new Vector2(Width, 0f), PanelStyle.BackgroundColor
        );

        PanelStyle.CreateHeader(_group, new Vector2(CenterX, TopY), InnerWidth, "You are hosting");

        CreateText(_codeGroup, new Vector2(CenterX, HeaderBottomY - 26f), InnerWidth, "Join code", 22)
            .SetColor(PanelStyle.ExplanationColor);
        _codeText = CreateText(
            _codeGroup, new Vector2(CenterX, HeaderBottomY - 62f), InnerWidth, "", UiManager.HeaderFontSize
        );

        _copyButton = CreateButton(
            _codeGroup, new Vector2(Left + ButtonWidth / 2f, ButtonY), ButtonWidth, CopyText
        );
        _copyButton.SetOnPress(() => {
            GUIUtility.systemCopyBuffer = _joinCode;
            // Some systems do not let the game do this, but the code is shown too
            _copyButton.SetText(GUIUtility.systemCopyBuffer == _joinCode ? "Copied!" : "Could not copy");
            _codeText.SetText(_joinCode ?? "");
        });

        _inviteButton = CreateButton(
            _codeGroup, new Vector2(Right - ButtonWidth / 2f, ButtonY), ButtonWidth, InviteText
        );
        _inviteButton.SetOnPress(() => {
            if (!SteamLobby.OpenInviteDialog()) {
                SteamLobby.RetryHostLobby();
                _inviteButton.SetText("Not ready, try again");
                return;
            }

            _inviteButton.SetText(SteamP2P.IsOverlayEnabled() ? InviteText : "Turn on Steam overlay");
        });

        _playersLine = PanelStyle.CreateLine(_group, new Vector2(CenterX, 0f), InnerWidth);
        _playersText = CreateText(_group, new Vector2(CenterX, 0f), InnerWidth, "", NameFontSize);
        _explanationText = CreateText(_group, new Vector2(CenterX, 0f), InnerWidth, "", 22);
        _explanationText.SetColor(PanelStyle.ExplanationColor);

        for (var i = 0; i < MaxPlayers; i++) {
            _playerTexts[i] = CreateText(
                _group, new Vector2(Left + NameWidth / 2f, 0f), NameWidth, "", NameFontSize, TextAnchor.MiddleLeft
            );
            _allowButtons[i] = CreateButton(
                _group, new Vector2(Right - KickWidth - Spacing - AllowWidth / 2f, 0f), AllowWidth, "Allow"
            );
            _kickButtons[i] = CreateButton(_group, new Vector2(Right - KickWidth / 2f, 0f), KickWidth, "Kick");
        }

        _moreText = CreateText(_group, new Vector2(CenterX, 0f), InnerWidth, "", 22);
        _moreText.SetColor(PanelStyle.ExplanationColor);

        _ = new PanelFocus(_group, false, () => UIManager.instance.pauseMenuScreen.defaultHighlight);

        MonoBehaviourUtil.Instance.StartCoroutine(RefreshRoutine());
    }

    /// <summary>
    /// Callback method for when hosting starts.
    /// </summary>
    /// <param name="joinCode">The code for joining, or null if players connect with the IP address and port.</param>
    /// <param name="hasSteam">Whether friends can be invited through Steam.</param>
    public void OnHostingStarted(string joinCode, bool hasSteam) {
        _hosting = true;
        _joinCode = joinCode;
        _codeText.SetText(HiddenCode);
        _codeGroup.SetActive(joinCode != null);
        _inviteButton.SetActive(hasSteam);
        _copyButton.SetPosition(new Vector2(hasSteam ? Left + ButtonWidth / 2f : CenterX, ButtonY));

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
        _copyButton.SetText(CopyText);
        _codeText.SetText(HiddenCode);

        UpdateActive();
    }

    /// <summary>
    /// Whether the panel should be visible. It would cover part of the menus that open from the pause menu.
    /// </summary>
    private bool ShouldShow => _hosting && _paused && UIManager.instance.menuState == MainMenuState.PAUSE_MENU;

    private void UpdateActive() {
        _group.SetActive(ShouldShow);

        if (_group.IsActive()) {
            Refresh();
        }
    }

    private IEnumerator RefreshRoutine() {
        var nextRefreshTime = 0f;
        while (true) {
            yield return null;

            if (_group.IsActive() != ShouldShow) {
                UpdateActive();
            } else if (_group.IsActive() && Time.unscaledTime >= nextRefreshTime) {
                nextRefreshTime = Time.unscaledTime + RefreshTime;
                Refresh();
            }
        }
        // ReSharper disable once IteratorNeverReturns
    }

    private void Refresh() {
        var players = GetOtherPlayers?.Invoke() ?? [];

        // Everything below the join code moves up if there is none
        var y = _joinCode == null ? HeaderBottomY : HeaderBottomY - 148f;
        _playersLine.SetPosition(new Vector2(CenterX, y));
        _playersLine.SetActive(_joinCode != null);

        _playersText.SetText(players.Count == 0 ? "Nobody has joined yet" : "Players with you");
        _playersText.SetPosition(new Vector2(CenterX, y - 34f));

        _explanationText.SetText(players.Count == 0
            ? "You can let them change rules here later."
            : _confirmKickId != null && _joinCode != null
                ? "They can't come back until you host again."
                : "Allow lets a player change rules and use commands."
        );
        _explanationText.SetPosition(new Vector2(CenterX, y - 68f));
        y -= 114f;

        for (var i = 0; i < MaxPlayers; i++) {
            var visible = i < players.Count;
            _playerTexts[i].SetActive(visible);
            _allowButtons[i].SetActive(visible);
            _kickButtons[i].SetActive(visible);

            if (!visible) {
                continue;
            }

            SetY(_playerTexts[i], y);
            SetY(_allowButtons[i], y);
            SetY(_kickButtons[i], y);
            y -= RowHeight;

            var (id, name, isAllowed) = players[i];
            _playerTexts[i].SetTextOnOneLine(name);
            _allowButtons[i].SetText(isAllowed ? "Allowed" : "Allow");
            _allowButtons[i].SetTextColor(isAllowed ? PanelStyle.PositiveColor : Color.white);
            _allowButtons[i].SetOnPress(() => {
                PermissionEvent?.Invoke(id, !isAllowed);
                Refresh();
            });
            _kickButtons[i].SetText(_confirmKickId == id ? "Sure?" : "Kick");
            _kickButtons[i].SetTextColor(_confirmKickId == id ? PanelStyle.NegativeColor : Color.white);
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

        var hiddenCount = players.Count - MaxPlayers;
        _moreText.SetActive(hiddenCount > 0);
        if (hiddenCount > 0) {
            _moreText.SetText($"And {hiddenCount} more");
            _moreText.SetPosition(new Vector2(CenterX, y));
            y -= RowHeight;
        }

        // The area behind it ends below the last row
        PanelStyle.SetBackground(
            _background, new Vector2(CenterX, TopY), Width, TopY - y - (players.Count == 0 ? 20f : 12f)
        );
        return;

        static void SetY(IComponent component, float y) =>
            component.SetPosition(new Vector2(component.GetPosition().x, y));
    }

    private static TextComponent CreateText(
        ComponentGroup group,
        Vector2 position,
        float width,
        string text,
        int fontSize,
        TextAnchor alignment = TextAnchor.MiddleCenter
    ) => new(
        group,
        position,
        new Vector2(width, 36f),
        text,
        fontSize,
        alignment: alignment
    );

    private static ButtonComponent CreateButton(ComponentGroup group, Vector2 position, float width, string text) => new(
        group,
        position,
        new Vector2(width, ButtonComponent.DefaultHeight),
        text,
        TextureManager.ButtonBg,
        UiFonts.UIFontRegular,
        UiManager.NormalFontSize
    );
}
