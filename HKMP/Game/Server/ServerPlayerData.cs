// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Diagnostics;
using Hkmp.Api.Server;
using Hkmp.Game.Server.Auth;
using Hkmp.Math;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Game.Server;

/// <inheritdoc />
internal class ServerPlayerData : IServerPlayer {
    /// <inheritdoc />
    public ushort Id { get; }

    /// <inheritdoc />
    public string IpAddressString { get; }

    /// <inheritdoc />
    public string AuthKey { get; }

    /// <inheritdoc />
    public bool IsAuthorized => _authorizedList.Contains(AuthKey);

    /// <inheritdoc />
    public string Username { get; }

    /// <inheritdoc />
    public string CurrentScene { get; set; }

    /// <inheritdoc />
    public Vector2 Position {
        get => _position;
        set {
            if (value != _position) {
                _positionStopwatch.Restart();
            }

            _position = value;
        }
    }

    private Vector2 _position = Vector2.Zero;

    /// <summary>
    /// Measures how long the player has been at their current position.
    /// </summary>
    private readonly Stopwatch _positionStopwatch = Stopwatch.StartNew();

    /// <summary>
    /// Whether the player has been standing still, so they are likely not in the air or on something dangerous.
    /// </summary>
    public bool IsStandingStill => _positionStopwatch.ElapsedMilliseconds >= 300;

    /// <inheritdoc />
    public bool Scale { get; set; }

    /// <inheritdoc />
    public bool HasMapIcon { get; set; }

    /// <inheritdoc />
    public Vector2 MapPosition { get; set; } = Vector2.Zero;

    /// <inheritdoc />
    public ushort AnimationId { get; set; }

    /// <inheritdoc />
    public Team Team { get; set; } = Team.None;

    /// <inheritdoc />
    public byte SkinId { get; set; }

    /// <summary>
    /// The <see cref="Hkmp.Game.SkinSharing.SkinHash"/> of the skin, or null.
    /// </summary>
    public string SkinHash { get; set; }

    /// <summary>
    /// Whether this player was told which skins the others use.
    /// </summary>
    public bool KnowsSkins { get; set; }
    
    /// <summary>
    /// The number of the last visit of this player to a scene that we know of. Each player counts their own visits.
    /// </summary>
    public ushort SceneVisit {
        get => _sceneVisit ?? 0;
        set => _sceneVisit = value;
    }

    private ushort? _sceneVisit;

    /// <summary>
    /// Whether the player has entered another scene after the visit with the given number. What is lost on the way is sent
    /// again and can arrive after newer data. The numbers start from 0 again at some point.
    /// </summary>
    /// <param name="visit">The number of the visit.</param>
    public bool IsOldVisit(ushort visit) => _sceneVisit.HasValue && unchecked((short) (visit - _sceneVisit.Value)) < 0;

    /// <summary>
    /// Whether this player is the host of their current scene.
    /// </summary>
    public bool IsSceneHost { get; set; }

    /// <summary>
    /// The version of Hollow Knight that this player uses.
    /// </summary>
    public string GameVersion { get; set; }

    /// <summary>
    /// Where this player is in a pantheon.
    /// </summary>
    public PantheonProgress PantheonProgress { get; set; } = new();

    /// <summary>
    /// How many masks this player has, or null if that is not known.
    /// </summary>
    public PlayerHealth Health { get; set; }

    /// <summary>
    /// When this player last showed an emote.
    /// </summary>
    public System.DateTime LastEmoteTime { get; set; }

    /// <summary>
    /// Reference of the authorized list for checking whether this player is authorized.
    /// </summary>
    private readonly AuthKeyList _authorizedList;

    /// <summary>
    /// Constructs new server player data given ID, name, auth key and reference of authorized list.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="ipAddress">The IP address of the client as a string.</param>
    /// <param name="username">The username of the player.</param>
    /// <param name="authKey">The authentication key of the player.</param>
    /// <param name="authorizedList">A reference to the authorized list of the server.</param>
    public ServerPlayerData(
        ushort id,
        string ipAddress,
        string username,
        string authKey,
        AuthKeyList authorizedList
    ) {
        Id = id;
        IpAddressString = ipAddress;
        Username = username;
        AuthKey = authKey;

        CurrentScene = "";

        _authorizedList = authorizedList;
    }
}
