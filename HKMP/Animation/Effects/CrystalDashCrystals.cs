// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Game.Client.Skin;
using Hkmp.Util;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Lets the crystals grow around another player while they charge the Crystal Dash, like the game does for our own player.
/// </summary>
internal class CrystalDashCrystals : MonoBehaviour {
    /// <summary>
    /// The time in seconds until the dash is charged, and between two crystals.
    /// </summary>
    private const float ChargeTime = 0.8f, Interval = 0.09f;

    /// <summary>
    /// How far the crystals get from the player in that time.
    /// </summary>
    private const float Distance = 3f;

    /// <summary>
    /// The time in seconds after which they disappear in any case.
    /// </summary>
    private const float MaxTime = 60f;

    /// <summary>
    /// The height of the player above the ground, and how much higher or lower the ground can be for a crystal.
    /// </summary>
    private const float GroundDistance = 1.42f, Tolerance = 0.4f;

    /// <summary>
    /// The layers of the ground and the walls.
    /// </summary>
    private const int TerrainMask = 1 << 8 | 1 << 25;

    private const string GrowClip = "SD Crys Grow", ReadyClip = "SD Crys Flash", ShrinkClip = "SD Crys Shrink";
    private const string DashClip = "SD Dash";

    private readonly List<tk2dSpriteAnimator> _crystals = [];
    private readonly bool[] _isStopped = new bool[2];

    private GameObject _player;
    private tk2dSpriteAnimator _playerAnimator;
    private tk2dSpriteAnimationClip _chargeClip;
    private GameObject _prefab;
    private bool _isWall;
    private float _time;
    private int _count;
    private bool _isReady;

    /// <summary>
    /// Start to let crystals grow around a player who has just started to charge the dash.
    /// </summary>
    /// <param name="playerObject">The GameObject representing the player.</param>
    /// <param name="isWall">Whether they are at a wall instead of on the ground.</param>
    public static void Create(GameObject playerObject, bool isWall) {
        var generator = HeroController.instance.transform.Find("Effects/SD Crystal Gen G1");
        var spawnFsm = generator ? generator.gameObject.LocateMyFSM("Spawn") : null;
        var prefab = spawnFsm ? spawnFsm.GetFirstAction<SpawnObjectFromGlobalPool>("Gen")?.gameObject.Value : null;
        var animator = playerObject.GetComponent<tk2dSpriteAnimator>();
        if (!prefab || animator.GetClipByName(GrowClip) == null) {
            return;
        }

        // They stay where they are if the player moves
        var crystals = new GameObject("Crystal Dash Crystals").AddComponent<CrystalDashCrystals>();
        crystals.transform.position = playerObject.transform.position;
        crystals._player = playerObject;
        crystals._playerAnimator = animator;
        crystals._chargeClip = animator.CurrentClip;
        crystals._prefab = prefab;
        crystals._isWall = isWall;
    }

    public void Update() {
        // Whatever the player does next ends it
        var clip = _player && _player.activeInHierarchy ? _playerAnimator.CurrentClip : null;
        if (clip != _chargeClip || _time > MaxTime) {
            End(clip is not { name: DashClip } && clip != null);
            return;
        }

        _time += Time.deltaTime;
        while (_time < ChargeTime && _time >= (_count + 1) * Interval) {
            _count++;
            AddCrystal(0);
            AddCrystal(1);
        }

        if (!_isReady && _time >= ChargeTime) {
            _isReady = true;
            foreach (var crystal in _crystals) {
                crystal.Play(ReadyClip);
            }
        }
    }

    /// <summary>
    /// Add the next crystal on a side, or stop there if there is no ground.
    /// </summary>
    private void AddCrystal(int side) {
        if (_isStopped[side]) {
            return;
        }

        var direction = side == 0 ? 1f : -1f;
        var distance = direction * Distance * _count * Interval / ChargeTime;
        var center = transform.position;
        Vector3 position;
        float angle;
        RaycastHit2D hit;
        if (_isWall) {
            // The player looks away from the wall
            var wallSide = _player.transform.lossyScale.x > 0f ? -1f : 1f;
            position = center + new Vector3(0.5f * wallSide, distance + (side == 0 ? -0.69f : -GroundDistance));
            angle = 90f * wallSide + 10f * direction;
            hit = Physics2D.Raycast(new Vector2(center.x, position.y), new Vector2(wallSide, 0f), 1f, TerrainMask);
        } else {
            position = center + new Vector3(distance, -GroundDistance);
            angle = -10f * direction;
            hit = Physics2D.Raycast(
                new Vector2(position.x, position.y + Tolerance), Vector2.down, 2f * Tolerance, TerrainMask
            );
        }

        if (!hit.collider) {
            _isStopped[side] = true;
            return;
        }

        var sprite = _prefab.GetComponent<tk2dSprite>();
        var crystal = new GameObject("SD Crystal of Other Player") { layer = _prefab.layer };
        crystal.transform.SetParent(transform, false);
        crystal.transform.position = position + new Vector3(0f, 0f, Random.Range(0.001f, 0.002f));
        crystal.transform.eulerAngles = new Vector3(0f, 0f, angle + Random.Range(-10f, 10f));
        crystal.transform.localScale = new Vector3(
            Random.Range(1f, 1.2f) * (Random.value < 0.5f ? -1f : 1f), 0.5f + 0.12f * (_count - 1) + Random.Range(-0.05f, 0.08f), 1f
        );

        var clip = _playerAnimator.GetClipByName(GrowClip);
        tk2dSprite.AddComponent(crystal, clip.frames[0].spriteCollection, clip.frames[0].spriteId).color = sprite.color;
        var animator = crystal.AddComponent<tk2dSpriteAnimator>();
        animator.Library = _playerAnimator.Library;
        animator.Play(GrowClip);
        crystal.AddComponent<DashCrystal>().SetPlayer(_player);
        _crystals.Add(animator);
    }

    /// <summary>
    /// Let all crystals disappear.
    /// </summary>
    /// <param name="isCanceled">Whether they shrink first, because there is no dash.</param>
    private void End(bool isCanceled) {
        enabled = false;
        var duration = 0f;
        if (isCanceled) {
            foreach (var crystal in _crystals) {
                crystal.Play(ShrinkClip);
                duration = crystal.CurrentClip.Duration;
            }
        }

        Destroy(gameObject, duration);
    }
}
