// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Api.Client;
using UnityEngine;

namespace Hkmp.Game.Client;

/// <inheritdoc />
internal class ClientPlayerData : IClientPlayer {
    /// <inheritdoc />
    public ushort Id { get; }

    /// <inheritdoc />
    public string Username { get; }

    /// <inheritdoc />
    public bool IsInLocalScene { get; set; }

    /// <inheritdoc />
    public GameObject PlayerContainer { get; set; }

    /// <inheritdoc />
    public GameObject PlayerObject { get; set; }

    /// <inheritdoc />
    public Team Team { get; set; }

    /// <inheritdoc />
    public byte SkinId { get; set; }

    /// <summary>
    /// The <see cref="Hkmp.Game.SkinSharing.SkinHash"/> of the skin, or null.
    /// </summary>
    public string SkinHash { get; set; }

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
    public bool IsOldVisit(ushort visit) {
        // We only know the visits to scenes that we were in too, so a number that is far away can be a newer one
        return _sceneVisit.HasValue && unchecked((ushort) (_sceneVisit.Value - visit)) is > 0 and < MaxOldVisits;
    }

    private const ushort MaxOldVisits = 1000;

    public ClientPlayerData(
        ushort id,
        string username
    ) {
        Id = id;
        Username = username;
    }
}
