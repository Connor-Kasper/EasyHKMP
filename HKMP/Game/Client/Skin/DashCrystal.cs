// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Shows something else in the place of a crystal that grows while the crystal dash is charged. The animation of the crystal
/// continues behind it.
/// </summary>
internal class DashCrystal : MonoBehaviour {
    /// <summary>
    /// The start of the names of the pictures of the crystals. A number with four digits follows.
    /// </summary>
    private const string SpriteName = "superdash_crystal";

    private tk2dSprite _crystal;
    private MeshRenderer _crystalRenderer;
    private SpriteRenderer _renderer;

    /// <summary>
    /// The player to whom the crystal belongs, or null for our own one. The game uses their crystals again and again.
    /// </summary>
    private GameObject _player;

    private DashLook _look;

    /// <summary>
    /// The number of the sprite that is shown right now.
    /// </summary>
    private int _spriteId = -1;

    public void Awake() {
        _crystal = GetComponent<tk2dSprite>();
        _crystalRenderer = GetComponent<MeshRenderer>();
    }

    public void OnEnable() => SetPlayer(_player);

    /// <summary>
    /// Set the player to whom the crystal belongs, or null for our own one.
    /// </summary>
    public void SetPlayer(GameObject player) {
        _player = player;
        if (!player && HeroController.instance) {
            player = HeroController.instance.gameObject;
        }

        _look = DashLook.Get(player);
        _spriteId = -1;
        _crystalRenderer.enabled = _look == null;
        if (_renderer) {
            _renderer.enabled = false;
        }
    }

    public void LateUpdate() {
        if (_look == null) {
            return;
        }

        // The size of the crystal changes once after it appeared
        if (_look.KeepsShape && _renderer) {
            var scale = transform.localScale;
            if (scale.x != 0f) {
                _renderer.transform.localScale = new Vector3(Mathf.Abs(scale.y / scale.x), 1f, 1f);
            }
        }

        if (_crystal.spriteId == _spriteId) {
            return;
        }

        _spriteId = _crystal.spriteId;
        var spriteName = _crystal.CurrentSprite.name;
        var sprite = spriteName.Length >= SpriteName.Length + 4 && spriteName.StartsWith(SpriteName)
            ? _look.GetGrowth(spriteName[SpriteName.Length + 3] - '0')
            : null;
        if (!sprite) {
            _crystalRenderer.enabled = true;
            _look = null;
            return;
        }

        if (!_renderer) {
            var child = new GameObject("Look") { layer = gameObject.layer };
            child.transform.SetParent(transform, false);
            _renderer = child.AddComponent<SpriteRenderer>();
            _renderer.sortingLayerID = _crystalRenderer.sortingLayerID;
            _renderer.sortingOrder = _crystalRenderer.sortingOrder;
        }

        _renderer.transform.localScale = Vector3.one;
        _renderer.sprite = sprite;
        _renderer.enabled = true;
    }
}
