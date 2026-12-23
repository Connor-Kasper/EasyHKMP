// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Reflection;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component manages the platforms that (dis)appear in dream sequences. In the game a platform appears when the
/// player comes into its inner area and disappears when the player leaves its outer area. Here every game decides
/// that by itself for all players in the room: a platform is shown while any player is near it. Nothing is sent, so
/// a player who joins later sees the same as the others right away.
internal class DreamPlatformComponent : EntityComponent {
    /// <summary>
    /// Gives the player objects of the other players in the room. Set by the entity manager.
    /// </summary>
    public static Func<IEnumerable<GameObject>> GetOtherPlayers;

    /// <summary>
    /// The player objects of the other players in the room, found once per frame for all platforms.
    /// </summary>
    private static readonly List<GameObject> OtherPlayers = [];

    /// <summary>
    /// The frame in which <see cref="OtherPlayers"/> was filled.
    /// </summary>
    private static int _otherPlayersFrame = -1;

    /// <summary>
    /// The field of the platform that tells whether it is shown.
    /// </summary>
    private static readonly FieldInfo VisibleField = typeof(DreamPlatform).GetField(
        "visible",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
    );

    /// <summary>
    /// The field of the platform with its animator. Looked up by name, like the method below, because the module of
    /// Unity's Animator is not referenced.
    /// </summary>
    private static readonly FieldInfo AnimatorField = typeof(DreamPlatform).GetField(
        "animator",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
    );

    /// <summary>
    /// The method of the animator that plays a state from a given point in it, from 0 (start) to 1 (end).
    /// </summary>
    private static readonly MethodInfo PlayAnimationMethod = AnimatorField?.FieldType.GetMethod(
        "Play",
        [typeof(string), typeof(int), typeof(float)]
    );

    /// <summary>
    /// Host-client pair of the DreamPlatform components.
    /// </summary>
    private readonly HostClientPair<DreamPlatform> _platform;

    /// <summary>
    /// Whether this platform is shown by the game itself when it is enabled, so not by players near it.
    /// </summary>
    private readonly bool _showsOnEnable;

    /// <summary>
    /// The platform that was active in the last frame, or null if neither was.
    /// </summary>
    private DreamPlatform _activePlatform;

    public DreamPlatformComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject
    ) : base(netClient, entityId, gameObject) {
        _platform = new HostClientPair<DreamPlatform> {
            Client = gameObject.Client.GetComponent<DreamPlatform>(),
            Host = gameObject.Host.GetComponent<DreamPlatform>()
        };

        _showsOnEnable = _platform.Client.showOnEnable;
        if (!_showsOnEnable) {
            On.DreamPlatform.Start += DreamPlatformOnStart;
            MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
        }
    }

    /// <summary>
    /// Hook for the Start method of DreamPlatform. Used to prevent the original method from registering event
    /// handlers to the trigger enter/exit, because this component shows and hides the platform.
    /// </summary>
    private void DreamPlatformOnStart(On.DreamPlatform.orig_Start orig, DreamPlatform self) {
        if (self == _platform.Client || self == _platform.Host) {
            return;
        }

        orig(self);
    }

    /// <summary>
    /// Shows the platform that is active here while a player is in its inner area, and hides it once no player is in
    /// its outer area, like the game does for its own player.
    /// </summary>
    private void OnUpdate() {
        var platform = IsControlled ? _platform.Client : _platform.Host;
        if (!platform || !platform.gameObject.activeInHierarchy) {
            _activePlatform = null;
            return;
        }

        FindOtherPlayers();

        if (platform != _activePlatform) {
            // An enabled platform starts hidden again, whatever it showed before. When the scene host changes, the other
            // copy of the platform is used: if the copy before was shown and a player is still near it, the platform is
            // shown at once without its animation, or a player standing on it falls through while it appears again
            var keepShown = _activePlatform && VisibleField?.GetValue(_activePlatform) is true &&
                            IsAnyPlayerIn(platform.outerCollider);
            _activePlatform = platform;
            VisibleField?.SetValue(platform, keepShown);
            if (keepShown && AnimatorField?.GetValue(platform) is UnityEngine.Object animator && animator) {
                PlayAnimationMethod?.Invoke(animator, ["Show", 0, 1f]);
            }
        }

        if (IsAnyPlayerIn(platform.innerCollider)) {
            platform.Show();
        } else if (!IsAnyPlayerIn(platform.outerCollider)) {
            platform.Hide();
        }
    }

    /// <summary>
    /// Fill <see cref="OtherPlayers"/> once in each frame, so the platforms do not each look the players up.
    /// </summary>
    private static void FindOtherPlayers() {
        if (_otherPlayersFrame == Time.frameCount) {
            return;
        }

        _otherPlayersFrame = Time.frameCount;
        OtherPlayers.Clear();
        if (GetOtherPlayers != null) {
            OtherPlayers.AddRange(GetOtherPlayers.Invoke());
        }
    }

    /// <summary>
    /// Whether the local player or another player in the room is in the given area.
    /// </summary>
    private static bool IsAnyPlayerIn(TriggerEnterEvent area) {
        var areaCollider = area ? area.GetComponent<Collider2D>() : null;
        if (!areaCollider || !areaCollider.enabled || !areaCollider.gameObject.activeInHierarchy) {
            return false;
        }

        var hero = HeroController.SilentInstance;
        if (hero && IsIn(areaCollider, hero.GetComponent<Collider2D>())) {
            return true;
        }

        foreach (var player in OtherPlayers) {
            if (player && player.activeInHierarchy && IsIn(areaCollider, player.GetComponent<Collider2D>())) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the body of a player touches the area. The body of another player can be switched off for a moment,
    /// for example in a dash, and then its middle counts.
    /// </summary>
    private static bool IsIn(Collider2D area, Collider2D body) {
        if (!body) {
            return false;
        }

        if (body.enabled && body.gameObject.activeInHierarchy) {
            var distance = area.Distance(body);
            if (distance.isValid) {
                return distance.isOverlapped;
            }
        }

        return area.OverlapPoint(body.transform.position);
    }

    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        // Each game shows the platforms by itself, so data from others is not needed
    }

    /// <inheritdoc />
    public override void Destroy() {
        if (!_showsOnEnable) {
            On.DreamPlatform.Start -= DreamPlatformOnStart;
            MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        }
    }
}
