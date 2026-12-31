// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Modding;
using UnityEngine;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Makes the game draw everything into one half of the screen. That half is higher than wide, so it shows a bit more above and
/// below, and the camera stays closer to the hero than the game does it at the edges of a room.
/// </summary>
internal class SplitCamera {
    /// <summary>
    /// The numbers of the modes of the camera in which it follows the player, freely or inside an area.
    /// </summary>
    private const int FollowingMode = 1;
    private const int LockedMode = 2;

    /// <summary>
    /// Half of the size of the normal picture, as the game counts with it.
    /// </summary>
    private const float HalfWidth = 14.6f;
    private const float HalfHeight = 8.3f;

    /// <summary>
    /// How much more than normal can be seen from top to bottom.
    /// </summary>
    private const float MaxScale = 1.25f;

    /// <summary>
    /// How far the hero can be away from the middle.
    /// </summary>
    private const float MaxDistanceX = 2.5f;
    private const float MaxDistanceY = 4f;

    /// <summary>
    /// The shape of the picture that health, inventory and texts are made for.
    /// </summary>
    private const float HudAspect = 16f / 9f;

    private const float MoveTime = 0.18f;

    /// <summary>
    /// How much larger health, soul and Geo are than the inventory and texts, which have to fit completely.
    /// </summary>
    private const float HealthScale = 1.5f;

    private bool _isOn;

    /// <summary>
    /// The part of the picture that the game draws into, from 0 to 1, and how wide that is compared to its height.
    /// </summary>
    private Rect _area;
    private float _aspect;
    private float _scale = 1f;

    /// <summary>
    /// What health, soul and Geo are put into, to make them larger. The game moves and scales them itself.
    /// </summary>
    private Transform _healthParent;

    private Vector3 _gamePosition;
    private Vector2 _shift;
    private Vector2 _shiftSpeed;
    private bool _isMoved;
    private string _scene;

    public void Register() {
#if GAME_12620
        On.ForceCameraAspect.AutoScaleViewportShared += OnGetViewport;
        On.ForceCameraAspect.AutoScaleViewport += OnScaleViewport;
#endif
        On.CameraController.LateUpdate += OnLateUpdate;
    }

    public void Deregister() {
        Set(false, default, 0f);
#if GAME_12620
        On.ForceCameraAspect.AutoScaleViewportShared -= OnGetViewport;
        On.ForceCameraAspect.AutoScaleViewport -= OnScaleViewport;
#endif
        On.CameraController.LateUpdate -= OnLateUpdate;
    }

    /// <summary>
    /// Choose where the game draws.
    /// </summary>
    /// <param name="isOn">Whether it is only a part, or everything as always.</param>
    /// <param name="area">The part, from 0 to 1.</param>
    /// <param name="aspect">How wide that part is on the screen compared to its height.</param>
    public void Set(bool isOn, Rect area, float aspect) {
        if (_isOn == isOn && (!isOn || _area == area && Mathf.Abs(_aspect - aspect) < 0.001f)) {
            return;
        }

        _isOn = isOn;
        _area = area;
        _aspect = aspect;
        _shift = _shiftSpeed = Vector2.zero;
#if GAME_12620
        if (!isOn) {
            RemoveHealthParent();
        }
#endif

        Refresh();
    }

    /// <summary>
    /// Let the game set up its cameras again, which it does when it sees another size of the window.
    /// </summary>
    private static void Refresh() {
        var cameras = GameCameras.instance;
        if (cameras && cameras.forceCameraAspect) {
            ReflectionHelper.SetField(cameras.forceCameraAspect, "lastX", -1);
        }
    }

#if GAME_12620
    private float OnGetViewport(
        On.ForceCameraAspect.orig_AutoScaleViewportShared orig,
        float scaleAdjust,
        ref Rect oldArea,
        out Rect newArea,
        out float scale
    ) {
        var aspect = orig(scaleAdjust, ref oldArea, out newArea, out scale);
        if (!_isOn) {
            return aspect;
        }

        newArea = _area;
        scale = _scale;
        return _aspect;
    }

    private float OnScaleViewport(On.ForceCameraAspect.orig_AutoScaleViewport orig, ForceCameraAspect self) {
        var aspect = orig(self);
        if (!_isOn) {
            return aspect;
        }

        // All of health, inventory and texts, as wide as this half and at its top
        var hud = ReflectionHelper.GetField<ForceCameraAspect, Camera>(self, "hudCam");
        var height = Mathf.Min(1f, _aspect / HudAspect) * _area.height;
        hud.rect = new Rect(_area.x, _area.yMax - height, _area.width, height);
        hud.orthographicSize = ReflectionHelper.GetField<ForceCameraAspect, float>(self, "initialHudCamSize");

        var anchor = ReflectionHelper.GetField<ForceCameraAspect, Transform>(self, "anchorTopLeft");
        if (anchor) {
            anchor.localPosition = Vector3.zero;
        }

        var cameras = GameCameras.instance;
        if (cameras && cameras.hudCanvas) {
            var health = cameras.hudCanvas.transform;
            if (!_healthParent) {
                _healthParent = new GameObject("Split Screen Health").transform;
                _healthParent.SetParent(health.parent, false);
                health.SetParent(_healthParent, false);
            }

            // Its corner at the upper left stays where it is
            var center = hud.transform.position;
            var corner = _healthParent.parent.InverseTransformPoint(
                new Vector3(center.x - hud.orthographicSize * HudAspect, center.y + hud.orthographicSize, center.z)
            );
            _healthParent.localPosition = new Vector3(corner.x * (1f - HealthScale), corner.y * (1f - HealthScale), 0f);
            _healthParent.localScale = new Vector3(HealthScale, HealthScale, 1f);
        }

        return aspect;
    }

    private void RemoveHealthParent() {
        if (!_healthParent) {
            return;
        }

        while (_healthParent.childCount > 0) {
            _healthParent.GetChild(0).SetParent(_healthParent.parent, false);
        }

        Object.Destroy(_healthParent.gameObject);
        _healthParent = null;
    }
#endif

    private void OnLateUpdate(On.CameraController.orig_LateUpdate orig, CameraController self) {
        var transform = self.transform;
        if (_isMoved) {
            // The game smooths its movement, starting from where the camera is
            transform.localPosition = new Vector3(_gamePosition.x, _gamePosition.y, transform.localPosition.z);
            _isMoved = false;
        }

        orig(self);

        if (!_isOn) {
            return;
        }

        _gamePosition = transform.localPosition;

        var gm = global::GameManager.UnsafeInstance;
        var isNewRoom = gm && gm.sceneName != _scene;
        if (isNewRoom) {
            _scene = gm.sceneName;
        }

        var mode = (int) self.mode;
        var hero = HeroController.SilentInstance;
        if (mode is FollowingMode or LockedMode && hero && self.sceneWidth > 1f) {
            UpdateScale(self);

            var shift = GetGoal(self, hero.transform.position) - (Vector2) _gamePosition;
            if (isNewRoom || Time.deltaTime <= 0f) {
                _shift = shift;
                _shiftSpeed = Vector2.zero;
            } else {
                _shift = Vector2.SmoothDamp(_shift, shift, ref _shiftSpeed, MoveTime);
            }
        } else if (!hero) {
            _shift = Vector2.zero;
        }

        if (_shift.sqrMagnitude > 0.0001f) {
            transform.localPosition = _gamePosition + (Vector3) _shift;
            _isMoved = true;
        }
    }

    /// <summary>
    /// Show more from top to bottom, but nothing outside of the room.
    /// </summary>
    private void UpdateScale(CameraController camera) {
        var scale = Mathf.Clamp(
            Mathf.Min(camera.sceneHeight / (2f * HalfHeight), camera.sceneWidth / (2f * HalfHeight * _aspect)), 1f, MaxScale
        );
        if (Mathf.Abs(scale - _scale) > 0.001f) {
            _scale = scale;
            Refresh();
        }
    }

    private Vector2 GetGoal(CameraController camera, Vector2 hero) {
        var half = new Vector2(HalfHeight * _scale * _aspect, HalfHeight * _scale);
        var goal = (Vector2) _gamePosition;
        goal.x = Mathf.Clamp(goal.x, hero.x - MaxDistanceX, hero.x + MaxDistanceX);
        goal.y = Mathf.Clamp(goal.y, hero.y - MaxDistanceY, hero.y + MaxDistanceY);

        if ((int) camera.mode == LockedMode) {
            // Everything that the game shows in this area, but not more
            goal.x = Limit(goal.x, camera.xLockMin - HalfWidth + half.x, camera.xLockMax + HalfWidth - half.x);
            goal.y = Limit(goal.y, camera.yLockMin - HalfHeight + half.y, camera.yLockMax + HalfHeight - half.y);
        }

        goal.x = Limit(goal.x, half.x, camera.sceneWidth - half.x);
        goal.y = Limit(goal.y, half.y, camera.sceneHeight - half.y);
        return goal;
    }

    private static float Limit(float value, float min, float max) =>
        min <= max ? Mathf.Clamp(value, min, max) : (min + max) / 2f;
}
