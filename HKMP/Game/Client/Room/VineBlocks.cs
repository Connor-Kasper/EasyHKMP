// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Modding;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Keeps the local player from getting stuck in the ground under a block that hangs on a vine, when another player cuts the
/// vine. A player can only cut it from beside the vine, so in the game alone nobody is ever under the block. Here it falls
/// through a player who is under it, and when it has landed, the player is put on top of it.
/// </summary>
internal class VineBlocks {
    private const int TerrainMask = 1 << 8;

    /// <summary>
    /// How deep the player has to be in a block to count as stuck. Standing on it or next to it is less than this.
    /// </summary>
    private const float StuckDepth = 0.1f;

    /// <summary>
    /// How deep the player can still be in a block that goes through them when it becomes solid again.
    /// </summary>
    private const float TouchDepth = 0.02f;

    /// <summary>
    /// The space left between the player and the block or a wall.
    /// </summary>
    private const float Gap = 0.05f;

    /// <summary>
    /// How far below a place next to the block there has to be ground.
    /// </summary>
    private const float MaxDrop = 3f;

    /// <summary>
    /// A block in the room.
    /// </summary>
    private class Block {
        public VinePlatform Platform { get; set; }
        public Rigidbody2D Body { get; set; }

        /// <summary>
        /// The colliders that players can stand on: one while it hangs and falls, and maybe another one when the room is
        /// loaded after it fell.
        /// </summary>
        public List<Collider2D> Colliders { get; set; }

        /// <summary>
        /// The colliders that are there right now.
        /// </summary>
        public IEnumerable<Collider2D> ActiveColliders =>
            Colliders.Where(collider => collider && collider.enabled && collider.gameObject.activeInHierarchy);
    }

    /// <summary>
    /// The blocks in the current room, or null if they were not searched for yet.
    /// </summary>
    private List<Block> _blocks;

    /// <summary>
    /// Forget the blocks, so they are searched for again.
    /// </summary>
    public void Clear() => _blocks = null;

    /// <summary>
    /// Make all blocks solid again when disconnecting, except for one that the player is in: they can still walk out of it.
    /// </summary>
    public void Stop() {
        var hero = HeroController.SilentInstance;
        var heroCollider = hero ? hero.GetComponent<Collider2D>() : null;

        foreach (var block in (_blocks ?? []).Where(_ => heroCollider)) {
            if (!IsInside(block, heroCollider, TouchDepth)) {
                SetPassable(block, heroCollider, false);
            }
        }

        Clear();
    }

    public void Update() {
        var hero = HeroController.SilentInstance;
        var gameManager = global::GameManager.instance;

        // Before the player has control, the objects of the new room are not all there yet. Blocks also fall while the pause
        // menu is open
        if (!hero || gameManager.IsInSceneTransition ||
            gameManager.gameState is not (GlobalEnums.GameState.PLAYING or GlobalEnums.GameState.PAUSED)) {
            return;
        }

        _blocks ??= Object.FindObjectsOfType<VinePlatform>(true).Select(platform => new Block {
            Platform = platform,
            Body = platform.GetComponent<Rigidbody2D>(),
            Colliders = platform.GetComponentsInChildren<Collider2D>(true)
                .Where(collider => !collider.isTrigger && (1 << collider.gameObject.layer & TerrainMask) != 0)
                .ToList()
        }).ToList();
        if (_blocks.Count == 0) {
            return;
        }

        var state = hero.cState;
        var heroCollider = hero.GetComponent<Collider2D>();
        if (!heroCollider.enabled || !hero.isHeroInPosition || state.dead || state.hazardDeath || state.hazardRespawning ||
            state.transitioning) {
            return;
        }

        foreach (var block in _blocks.Where(block => block.Platform)) {
            Update(block, hero, heroCollider);
        }
    }

    private static void Update(Block block, HeroController hero, Collider2D heroCollider) {
        var isFalling = block.Body && !block.Body.isKinematic;
        if (!isFalling && !ReflectionHelper.GetField<VinePlatform, bool>(block.Platform, "activated")) {
            return;
        }

        var colliders = block.ActiveColliders.ToList();
        if (colliders.Count == 0) {
            return;
        }

        var bounds = colliders[0].bounds;
        foreach (var collider in colliders) {
            bounds.Encapsulate(collider.bounds);
        }

        // Once it goes through the player, it stays like that until they are out of it
        var isPassable = colliders.Any(collider => Physics2D.GetIgnoreCollision(collider, heroCollider));
        var isInside = IsInside(block, heroCollider, isPassable ? TouchDepth : StuckDepth);

        if (isFalling) {
            // Who stands on it falls with it, as always
            var isBelow = heroCollider.bounds.center.y < bounds.min.y;
            SetPassable(block, heroCollider, isBelow || isPassable && isInside);
            return;
        }

        if (isInside && TryFindPlace(heroCollider.bounds, bounds, out var place)) {
            Logger.Info($"Moving the player out of a fallen block, from {heroCollider.bounds.center} to {place}");

            // The drawn position is a bit behind the real one while the player is being pushed
            var body = hero.GetComponent<Rigidbody2D>();
            var position = body.position + place - (Vector2) heroCollider.bounds.center;
            hero.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
            body.velocity = Vector2.zero;
            Physics2D.SyncTransforms();
            isInside = false;
        }

        // If there is no room anywhere, the player can walk out of it
        SetPassable(block, heroCollider, isInside);
    }

    /// <summary>
    /// Whether the player is in a block, and at least as deep as given.
    /// </summary>
    private static bool IsInside(Block block, Collider2D heroCollider, float depth) => block.ActiveColliders.Any(collider => {
        var distance = heroCollider.Distance(collider);
        return distance.isValid && distance.distance < -depth;
    });

    /// <summary>
    /// Let a block go through the player, or make it solid for them. The game forgets this when a collider is turned off.
    /// </summary>
    private static void SetPassable(Block block, Collider2D heroCollider, bool isPassable) {
        foreach (var collider in block.ActiveColliders) {
            if (Physics2D.GetIgnoreCollision(collider, heroCollider) != isPassable) {
                Physics2D.IgnoreCollision(collider, heroCollider, isPassable);
            }
        }
    }

    /// <summary>
    /// Find a place for the player on top of the block or, if something is in the way there, next to it.
    /// </summary>
    /// <param name="player">Where the player is.</param>
    /// <param name="block">Where the block is.</param>
    /// <param name="place">The place for the middle of the player.</param>
    private static bool TryFindPlace(Bounds player, Bounds block, out Vector2 place) {
        var half = player.extents;
        var top = block.max.y + half.y + Gap;
        var room = Mathf.Max(0f, block.extents.x - half.x);
        var side = player.center.x < block.center.x ? -1f : 1f;
        var sideDistance = block.extents.x + half.x + Gap;
        var sideY = Mathf.Max(player.center.y, block.min.y + half.y + Gap);

        var places = new List<Vector2> {
            new(Mathf.Clamp(player.center.x, block.center.x - room, block.center.x + room), top),
            new(block.center.x, top)
        };
        foreach (var x in new[] { block.center.x + side * sideDistance, block.center.x - side * sideDistance }) {
            // Not where the player would fall into something
            var ground = Physics2D.BoxCast(new Vector2(x, sideY), player.size * 0.9f, 0f, Vector2.down, MaxDrop, TerrainMask);
            if (ground.collider && ground.distance > 0f && ground.normal.y > 0.7f) {
                places.Add(new Vector2(x, ground.point.y + half.y + Gap));
            }
        }

        foreach (var option in places) {
            if (IsFree(option, player.size)) {
                place = option;
                return true;
            }
        }

        place = default;
        return false;
    }

    /// <summary>
    /// Whether the player fits in a place without touching a wall or something that hurts, such as acid or spikes.
    /// </summary>
    private static bool IsFree(Vector2 place, Vector2 size) => !Physics2D.OverlapBoxAll(place, size, 0f).Any(collider =>
        (1 << collider.gameObject.layer & TerrainMask) != 0 && !collider.isTrigger ||
        collider.GetComponentInParent<DamageHero>() is { isActiveAndEnabled: true, damageDealt: > 0 }
    );
}
