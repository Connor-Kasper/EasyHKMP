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
    public ushort SceneVisit { get; set; }

    public ClientPlayerData(
        ushort id,
        string username
    ) {
        Id = id;
        Username = username;
    }
}
