// Modified 2026-12 in Easy HKMP (menu for joining and hosting over Steam). See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking;
using Hkmp.Networking.Client;
using Hkmp.Networking.Steam;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Ui;

/// <summary>
/// The multiplayer menu: a home page with the player's name, and pages for hosting a game, joining a Steam friend,
/// joining with a code and connecting directly with an IP address.
/// </summary>
internal class ConnectInterface {
    private const float Width = 420f;
    private const float LabelHeight = 24f;
    private const float Spacing = 10f;
    private const float CenterX = 1920f / 2f;
    private const float TopY = 1080f - 340f;

    /// <summary>
    /// The vertical position of the feedback text, below the longest page.
    /// </summary>
    private const float FeedbackY = TopY - 330f;

    /// <summary>
    /// The maximum number of hosting friends to show.
    /// </summary>
    private const int MaxFriends = 5;

    /// <summary>
    /// The time in seconds between refreshes of the friend list.
    /// </summary>
    private const float FriendRefreshTime = 2f;

    /// <summary>
    /// The time in seconds before joining is possible after a failed attempt. The server ignores players for a moment
    /// after rejecting them, so trying again sooner would only time out.
    /// </summary>
    private const float RetryTime = 3f;

    /// <summary>
    /// The time in seconds it takes for the feedback text to disappear.
    /// </summary>
    private const float FeedbackTextHideTime = 15f;

    /// <summary>
    /// The colour of error messages. Pure red is hard to read on the dark menu.
    /// </summary>
    private static readonly Color ErrorColor = new(1f, 0.55f, 0.5f);

    /// <summary>
    /// The port passed along for Steam connections, which do not use ports.
    /// </summary>
    private const int UnusedPort = 1;

    private const string SteamUnavailableText =
        "Steam is not available.\nStart the game through Steam, or use an IP address.";

    private readonly ModSettings _modSettings;

    private readonly ComponentGroup _homePage;
    private readonly ComponentGroup _hostPage;
    private readonly ComponentGroup _friendsPage;
    private readonly ComponentGroup _codePage;
    private readonly ComponentGroup _directPage;

    private IInputComponent _usernameInput;
    private IInputComponent _codeInput;
    private IInputComponent _addressInput;
    private IInputComponent _portInput;

    private ButtonComponent _saveModeButton;
    private ITextComponent _saveModeText;

    private ITextComponent _friendsText;
    private readonly ButtonComponent[] _friendButtons = new ButtonComponent[MaxFriends];

    private readonly ITextComponent _feedbackText;

    private Coroutine _feedbackHideCoroutine;

    /// <summary>
    /// Whether we are trying to connect, or just failed to, in which case joining and hosting is not possible.
    /// </summary>
    private bool _busy;

    /// <summary>
    /// Whether the current connection attempt uses Steam, for choosing the advice when it fails.
    /// </summary>
    private bool _connectingOverSteam;

    /// <summary>
    /// Event that is executed when the player joins a game, with the address, port and username.
    /// </summary>
    public event Action<string, int, string> ConnectButtonPressed;

    /// <summary>
    /// Event that is executed when the player hosts a game, with the username, port and host mode.
    /// </summary>
    public event Action<string, int, HostMode> StartHostButtonPressed;

    public ConnectInterface(ModSettings modSettings, ComponentGroup connectGroup) {
        _modSettings = modSettings;

        _homePage = new ComponentGroup(true, connectGroup);
        _hostPage = new ComponentGroup(false, connectGroup);
        _friendsPage = new ComponentGroup(false, connectGroup);
        _codePage = new ComponentGroup(false, connectGroup);
        _directPage = new ComponentGroup(false, connectGroup);

        CreateHomePage();
        CreateHostPage();
        CreateFriendsPage();
        CreateCodePage();
        CreateDirectPage();

        _feedbackText = CreateText(connectGroup, FeedbackY, "");
        _feedbackText.SetActive(false);

        MonoBehaviourUtil.Instance.StartCoroutine(RefreshFriendsRoutine());
    }

    #region Connection callbacks

    /// <summary>
    /// Callback method for when the client disconnects.
    /// </summary>
    public void OnClientDisconnect() {
        _busy = false;
    }

    /// <summary>
    /// Callback method for when the client successfully connects.
    /// </summary>
    public void OnSuccessfulConnect() {
        _busy = false;
        SetFeedbackText(Color.green, "Connected!");
    }

    /// <summary>
    /// Callback method for when the client fails to connect.
    /// </summary>
    /// <param name="result">The result of the failed connection.</param>
    public void OnFailedConnect(ConnectionFailedResult result) {
        SetFeedbackText(ErrorColor, result.Reason switch {
            ConnectionFailedReason.InvalidAddons =>
                "You and the host have different HKMP add-ons.\nInstall the same ones. The chat lists what differs.",
            ConnectionFailedReason.TimedOut when _connectingOverSteam =>
                "No answer from the host.\nCheck that they are still hosting and have the same mod version.",
            ConnectionFailedReason.TimedOut =>
                "No answer from that address.\nCheck the IP and port, and that the host's router allows it.",
            ConnectionFailedReason.Other when result is ConnectionFailedMessageResult messageResult =>
                messageResult.Message,
            _ => "Could not connect. Check your internet connection and the address."
        });

        MonoBehaviourUtil.Instance.StartCoroutine(AllowRetryRoutine());
    }

    /// <summary>
    /// Show a message about joining a friend.
    /// </summary>
    public void ShowError(string message) => SetFeedbackText(ErrorColor, message);

    private IEnumerator AllowRetryRoutine() {
        yield return new WaitForSecondsRealtime(RetryTime);

        _busy = false;
    }

    #endregion

    #region Pages

    /// <summary>
    /// Go back to the first page.
    /// </summary>
    public void ShowHomePage() => ShowPage(_homePage);

    /// <summary>
    /// Switch to a page when the player presses a button, which also hides messages about the previous page.
    /// </summary>
    private void OpenPage(ComponentGroup page) {
        _feedbackText.SetActive(false);

        ShowPage(page);
    }

    private void ShowPage(ComponentGroup page) {
        foreach (var otherPage in new[] { _homePage, _hostPage, _friendsPage, _codePage, _directPage }) {
            if (otherPage != page) {
                otherPage.SetActive(false);
            }
        }

        page.SetActive(true);

        if (page == _hostPage) {
            UpdateSaveMode();
        }

        if (page == _friendsPage) {
            RefreshFriends();
        }
    }

    private void CreateHomePage() {
        var y = TopY;

        CreateText(_homePage, y, "Your name");
        y -= LabelHeight + Spacing * 2f;

        var username = _modSettings.Username;
        if (string.IsNullOrEmpty(username)) {
            username = GetDefaultUsername();
        }

        _usernameInput = CreateInput(
            _homePage, y, username, "Name", ServerManager.UsernameMaxLength,
            addedChar => char.IsLetterOrDigit(addedChar) ? addedChar : '\0'
        );
        y -= InputComponent.DefaultHeight + Spacing * 2f;

        y = CreateButton(_homePage, y, "Host a game", () => OpenPage(_hostPage));
        y = CreateButton(_homePage, y, "Join a Steam friend", () => OpenPage(_friendsPage));
        y = CreateButton(_homePage, y, "Join with a code", () => OpenPage(_codePage));
        CreateButton(_homePage, y, "Use an IP address (advanced)", () => OpenPage(_directPage));
    }

    private void CreateHostPage() {
        var y = TopY;

        CreateText(_hostPage, y, "Who can join your game?");
        y -= LabelHeight + Spacing * 2f;

        y = CreateButton(_hostPage, y, "My Steam friends", () => HostOverSteam(HostMode.SteamFriends));
        y = CreateButton(_hostPage, y, "Only people I invite", () => HostOverSteam(HostMode.CodeOnly));

        _saveModeButton = CreateButtonComponent(_hostPage, y, "", () => {
            _modSettings.SaveMode = _modSettings.SaveMode switch {
                SaveMode.OwnFiles => SaveMode.OwnFilesSharedEnemies,
                SaveMode.OwnFilesSharedEnemies => SaveMode.SharedWorld,
                _ => SaveMode.OwnFiles
            };
            UpdateSaveMode();
        });
        y -= ButtonComponent.DefaultHeight + Spacing;

        _saveModeText = CreateText(_hostPage, y, "");
        y -= LabelHeight * 2f + Spacing * 4f;

        CreateButton(_hostPage, y, "< Back", () => OpenPage(_homePage));
    }

    /// <summary>
    /// Show what is shared and saved when hosting.
    /// </summary>
    private void UpdateSaveMode() {
        var (name, description) = _modSettings.SaveMode switch {
            SaveMode.OwnFilesSharedEnemies => (
                "Own files, same enemies",
                "Everyone keeps their own save and progress, but you\nfight the same enemies and bosses. Experimental."
            ),
            SaveMode.SharedWorld => (
                "Host's world",
                "Everyone plays in your world. Your file stores each friend's\ncharacter and position. Their own files are never touched."
            ),
            _ => (
                "Own files",
                "Everyone plays on their own save file.\nProgress and enemies are not shared."
            )
        };

        _saveModeButton.SetText($"Saves: {name}");
        _saveModeText.SetText(description);
    }

    private void CreateFriendsPage() {
        var y = TopY;

        _friendsText = CreateText(_friendsPage, y, "");
        y -= LabelHeight + Spacing * 2f;

        for (var i = 0; i < MaxFriends; i++) {
            _friendButtons[i] = CreateButtonComponent(_friendsPage, y, "", null);
            _friendButtons[i].SetActive(false);
            y -= ButtonComponent.DefaultHeight + Spacing;
        }

        CreateButton(_friendsPage, y, "< Back", () => OpenPage(_homePage));
    }

    private void CreateCodePage() {
        var y = TopY;

        CreateText(_codePage, y, "Enter the code from the host");
        y -= LabelHeight + Spacing * 2f;

        _codeInput = CreateInput(
            _codePage, y, "", "XXXX-XXXX-XXXX", 20,
            addedChar => char.IsLetterOrDigit(addedChar) || addedChar == '-' ? char.ToUpperInvariant(addedChar) : '\0'
        );
        y -= InputComponent.DefaultHeight + Spacing * 2f;

        y = CreateButton(_codePage, y, "Join", OnJoinCodePressed);
        CreateButton(_codePage, y, "< Back", () => OpenPage(_homePage));
    }

    private void CreateDirectPage() {
        var y = TopY;

        CreateText(_directPage, y, "IP address and port");
        y -= LabelHeight + Spacing * 2f;

        _addressInput = new IpInputComponent(
            _directPage,
            new Vector2(CenterX, y),
            _modSettings.ConnectAddress ?? "",
            "IP address"
        );
        y -= InputComponent.DefaultHeight + Spacing;

        var port = _modSettings.ConnectPort > 0 ? _modSettings.ConnectPort : _modSettings.HostPort;
        _portInput = new PortInputComponent(_directPage, new Vector2(CenterX, y), port.ToString(), "Port");
        y -= InputComponent.DefaultHeight + Spacing * 2f;

        y = CreateButton(_directPage, y, "Join this address", OnJoinAddressPressed);
        y = CreateButton(_directPage, y, "Host on this port", OnHostPortPressed);
        CreateButton(_directPage, y, "< Back", () => OpenPage(_homePage));
    }

    private static ITextComponent CreateText(ComponentGroup group, float y, string text) => new TextComponent(
        group,
        new Vector2(CenterX, y),
        new Vector2(Width * 1.6f, LabelHeight),
        new Vector2(0.5f, 1f),
        text,
        UiManager.SubTextFontSize,
        alignment: TextAnchor.UpperCenter
    );

    private static InputComponent CreateInput(
        ComponentGroup group,
        float y,
        string value,
        string placeholder,
        int characterLimit,
        Func<char, char> validate
    ) => new(
        group,
        new Vector2(CenterX, y),
        new Vector2(Width, InputComponent.DefaultHeight),
        value,
        placeholder,
        TextureManager.InputFieldBg,
        FontManager.UIFontRegular,
        UiManager.NormalFontSize,
        characterLimit,
        onValidateInput: (_, _, addedChar) => validate(addedChar)
    );

    /// <summary>
    /// Create a button and return the vertical position for the component below it.
    /// </summary>
    private static float CreateButton(ComponentGroup group, float y, string text, Action onPress) {
        CreateButtonComponent(group, y, text, onPress);

        return y - ButtonComponent.DefaultHeight - Spacing;
    }

    private static ButtonComponent CreateButtonComponent(ComponentGroup group, float y, string text, Action onPress) {
        var button = new ButtonComponent(
            group,
            new Vector2(CenterX, y),
            new Vector2(Width, ButtonComponent.DefaultHeight),
            text,
            TextureManager.ButtonBg,
            FontManager.UIFontRegular,
            UiManager.NormalFontSize
        );
        button.SetOnPress(onPress);

        return button;
    }

    #endregion

    #region Hosting

    private void HostOverSteam(HostMode hostMode) {
        if (!CanStart(out var username)) {
            return;
        }

        if (!SteamP2P.TryInitialize(out var error)) {
            Logger.Warn($"Cannot host over Steam: {error}");
            SetFeedbackText(ErrorColor, SteamUnavailableText);
            return;
        }

        // Only our own client uses this port, so any free one will do
        if (!TryGetFreePort(IPAddress.Loopback, 0, out var port)) {
            SetFeedbackText(ErrorColor, "Could not start hosting. Restart the game and try again.");
            return;
        }

        StartHostButtonPressed?.Invoke(username, port, hostMode);
    }

    private void OnHostPortPressed() {
        if (!TryGetPortInput(out var port) || !CanStart(out var username)) {
            return;
        }

        if (!TryGetFreePort(IPAddress.Any, port, out _)) {
            SetFeedbackText(ErrorColor, $"Port {port} is already in use by another program. Choose another one.");
            return;
        }

        _modSettings.HostPort = port;
        StartHostButtonPressed?.Invoke(username, port, HostMode.Direct);
    }

    private static bool TryGetFreePort(IPAddress address, int requestedPort, out int port) {
        port = 0;

        try {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(address, requestedPort));
            port = ((IPEndPoint) socket.LocalEndPoint).Port;
            return true;
        } catch (SocketException e) {
            Logger.Warn($"Cannot use port {requestedPort}: {e.SocketErrorCode}");
            return false;
        }
    }

    #endregion

    #region Joining

    private void OnJoinCodePressed() {
        if (!JoinCode.TryDecode(_codeInput.GetInput(), out var steamId, out var pin)) {
            SetFeedbackText(ErrorColor, "That code is not right. Check for typos, or copy and paste it.");
            return;
        }

        JoinSteamHost(steamId, pin);
    }

    /// <summary>
    /// Join the given host over Steam.
    /// </summary>
    /// <param name="steamId">The SteamID64 of the host.</param>
    /// <param name="pin">The PIN of the session, or 0 if not known.</param>
    public void JoinSteamHost(ulong steamId, uint pin) {
        if (!SteamP2P.TryInitialize(out var error)) {
            Logger.Warn($"Cannot join over Steam: {error}");
            SetFeedbackText(ErrorColor, SteamUnavailableText);
            return;
        }

        if (steamId == SteamP2P.LocalSteamId) {
            SetFeedbackText(ErrorColor, "That is your own code. Send it to a friend so they can join you.");
            return;
        }

        Join(PeerId.CreateSteamAddress(steamId, pin), UnusedPort, true);
    }

    private void OnJoinAddressPressed() {
        var address = _addressInput.GetInput()?.Trim();
        if (string.IsNullOrEmpty(address)) {
            SetFeedbackText(ErrorColor, "Enter the IP address of the host.");
            return;
        }

        if (!TryGetPortInput(out var port)) {
            return;
        }

        _modSettings.ConnectAddress = address;
        _modSettings.ConnectPort = port;

        Join(address, port, false);
    }

    private void Join(string address, int port, bool overSteam) {
        if (!CanStart(out var username)) {
            return;
        }

        _busy = true;
        _connectingOverSteam = overSteam;
        SetFeedbackText(Color.white, "Connecting... this can take up to 30 seconds.", false);

        ConnectButtonPressed?.Invoke(address, port, username);
    }

    private IEnumerator RefreshFriendsRoutine() {
        while (true) {
            yield return new WaitForSecondsRealtime(FriendRefreshTime);

            if (_friendsPage.IsActive()) {
                RefreshFriends();
            }
        }
        // ReSharper disable once IteratorNeverReturns
    }

    /// <summary>
    /// Show a button for each friend that we can join.
    /// </summary>
    private void RefreshFriends() {
        var friends = SteamP2P.GetJoinableFriends();

        _friendsText.SetText(friends.Count > 0
            ? "Choose a friend to join"
            : "No friends are hosting right now. This list updates by itself."
        );

        for (var i = 0; i < MaxFriends; i++) {
            var button = _friendButtons[i];
            if (i >= friends.Count) {
                button.SetActive(false);
                continue;
            }

            var (lobbyId, name) = friends[i];
            button.SetText(name.Length > 28 ? name.Substring(0, 28) : name);
            button.SetOnPress(() => {
                if (!CanStart(out _)) {
                    return;
                }

                SetFeedbackText(Color.white, "Finding your friend's game...");
                SteamLobby.JoinLobby(lobbyId);
            });
            button.SetActive(true);
        }
    }

    #endregion

    #region Input and feedback

    /// <summary>
    /// Check whether the player can join or host right now, and save their name.
    /// </summary>
    private bool CanStart(out string username) {
        username = _usernameInput.GetInput()?.Trim() ?? "";

        if (_busy) {
            SetFeedbackText(Color.white, "One moment, then try again.");
            return false;
        }

        if (username.Length == 0) {
            SetFeedbackText(ErrorColor, "Go back and enter your name first.");
            return false;
        }

        _modSettings.Username = username;
        return true;
    }

    private bool TryGetPortInput(out int port) {
        if (int.TryParse(_portInput.GetInput(), out port) && port is > 0 and <= 65535) {
            return true;
        }

        SetFeedbackText(ErrorColor, "Enter a port between 1 and 65535.");
        return false;
    }

    /// <summary>
    /// Get a username from the Steam name of the player, without the characters that are not allowed.
    /// </summary>
    private static string GetDefaultUsername() {
        var name = new string((SteamP2P.GetLocalName() ?? "").Where(char.IsLetterOrDigit).ToArray());
        if (name.Length == 0) {
            return "Knight";
        }

        return name.Length > ServerManager.UsernameMaxLength
            ? name.Substring(0, ServerManager.UsernameMaxLength)
            : name;
    }

    private void SetFeedbackText(Color color, string text, bool hide = true) {
        _feedbackText.SetColor(color);
        _feedbackText.SetText(text);
        _feedbackText.SetActive(true);

        if (_feedbackHideCoroutine != null) {
            MonoBehaviourUtil.Instance.StopCoroutine(_feedbackHideCoroutine);
            _feedbackHideCoroutine = null;
        }

        if (hide) {
            _feedbackHideCoroutine = MonoBehaviourUtil.Instance.StartCoroutine(WaitHideFeedbackText());
        }
    }

    private IEnumerator WaitHideFeedbackText() {
        yield return new WaitForSecondsRealtime(FeedbackTextHideTime);

        _feedbackText.SetActive(false);
    }

    #endregion
}
