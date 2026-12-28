// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using UnityEngine;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// Moves the camera so that both players of local co-op are in the picture. The camera of the game keeps working as always, this
/// only adds a distance to where it is, and shows more of the room if the players are far apart.
/// </summary>
internal class SharedCamera {
    /// <summary>
    /// The numbers of the modes of the camera in which it follows the player, freely or inside an area.
    /// </summary>
    private const int FollowingMode = 1;
    private const int LockedMode = 2;

    /// <summary>
    /// Half of the size of the picture, as the game counts with it.
    /// </summary>
    private const float HalfWidth = 14.6f;
    private const float HalfHeight = 8.3f;

    /// <summary>
    /// The space between a player and the edge of the picture.
    /// </summary>
    private const float SideMargin = 3.5f;
    private const float TopMargin = 3f;
    private const float BottomMargin = 3.2f;

    /// <summary>
    /// How far out of the room a player can be to still count.
    /// </summary>
    private const float RoomMargin = 3f;

    /// <summary>
    /// The smallest size of everything in the picture, compared to normal.
    /// </summary>
    private const float MinZoom = 0.62f;

    private const float MoveTime = 0.28f;
    private const float ZoomTime = 0.45f;

    /// <summary>
    /// How long player 2 can be outside of the picture before they are brought back, in seconds.
    /// </summary>
    private const float OutsideTime = 1.2f;

    private readonly CoopHost _coop;

    /// <summary>
    /// Where the game has put the camera, inside its parent, which shakes.
    /// </summary>
    private Vector3 _gamePosition;
    private bool _isMoved;

    private Vector2 _shift;
    private Vector2 _shiftSpeed;
    private float _zoom = 1f;
    private float _zoomSpeed;
    private float _outsideTime;
    private string _scene;

    /// <summary>
    /// The light of player 2, which is a copy of the one of player 1.
    /// </summary>
    private SpriteRenderer _light;

    /// <summary>
    /// The dark edge around player 1, how big it normally is, and how far it is moved to have both players inside of it.
    /// </summary>
    private Transform _darkness;
    private Vector3 _darknessPosition;
    private Vector3 _darknessScale;

    /// <summary>
    /// What we have changed that to. The game changes it as well, depending on how dark the room is.
    /// </summary>
    private Vector3 _newDarknessPosition;
    private Vector3 _newDarknessScale;

    private Vector2 _darknessShift;
    private Vector2 _darknessSpeed;

    public SharedCamera(CoopHost coop) {
        _coop = coop;
    }

    public void Register() => On.CameraController.LateUpdate += OnLateUpdate;

    public void Deregister() {
        On.CameraController.LateUpdate -= OnLateUpdate;

        var cameras = GameCameras.instance;
        if (cameras && cameras.tk2dCam && _zoom != 1f) {
            cameras.tk2dCam.ZoomFactor = 1f;
        }

        if (_darkness) {
            _darkness.localPosition = _darknessPosition;
            _darkness.localScale = _darknessScale;
        }

        if (_light) {
            Object.Destroy(_light.gameObject);
        }
    }

    private void OnLateUpdate(On.CameraController.orig_LateUpdate orig, CameraController self) {
        _coop.ShowPlayerTwo();

        var transform = self.transform;
        if (_isMoved) {
            // The game smooths its movement, starting from where the camera is
            transform.localPosition = new Vector3(_gamePosition.x, _gamePosition.y, transform.localPosition.z);
            _isMoved = false;
        }

        orig(self);

        _gamePosition = transform.localPosition;

        var gm = global::GameManager.UnsafeInstance;
        var isNewRoom = gm && gm.sceneName != _scene;
        if (isNewRoom) {
            _scene = gm.sceneName;
            _outsideTime = 0f;
        }

        var goal = GetGoal(self, out var zoom);
        var shift = goal - (Vector2) _gamePosition;

        if (isNewRoom) {
            _shift = shift;
            _shiftSpeed = Vector2.zero;
            _zoom = zoom;
            _zoomSpeed = 0f;
        } else if (Time.deltaTime > 0f) {
            _shift = Vector2.SmoothDamp(_shift, shift, ref _shiftSpeed, MoveTime);
            _zoom = Mathf.SmoothDamp(_zoom, zoom, ref _zoomSpeed, ZoomTime);
            if (Mathf.Abs(_zoom - 1f) < 0.002f && zoom >= 1f) {
                _zoom = 1f;
            }
        }

        var cameras = GameCameras.instance;
        if (cameras && cameras.tk2dCam && cameras.tk2dCam.ZoomFactor != _zoom) {
            cameras.tk2dCam.ZoomFactor = _zoom;
        }

        UpdateLight();

        if (_shift.sqrMagnitude > 0.0001f) {
            transform.localPosition = _gamePosition + (Vector3) _shift;
            _isMoved = true;
        }
    }

    /// <summary>
    /// Get where the middle of the picture should be, and how big everything should be in it.
    /// </summary>
    private Vector2 GetGoal(CameraController camera, out float zoom) {
        zoom = 1f;

        var position = (Vector2) _gamePosition;
        var mode = (int) camera.mode;
        var hero = HeroController.SilentInstance;
        if (mode is not (FollowingMode or LockedMode) || !hero || hero.cState.dead) {
            return position;
        }

        var other = _coop.GetPlayerTwo();
        if (!other || _coop.Guest.IsDead) {
            _outsideTime = 0f;
            return position;
        }

        var first = (Vector2) hero.transform.position;
        var second = (Vector2) other.transform.position;
        if (second.x < -RoomMargin || second.y < -RoomMargin || second.x > camera.sceneWidth + RoomMargin ||
            second.y > camera.sceneHeight + RoomMargin) {
            // They are about to be brought back
            return position;
        }

        var min = Vector2.Min(first, second) - new Vector2(SideMargin, BottomMargin);
        var max = Vector2.Max(first, second) + new Vector2(SideMargin, TopMargin);

        // Show more, but nothing outside of the room
        var neededZoom = Mathf.Min(1f, 2f * HalfWidth / (max.x - min.x), 2f * HalfHeight / (max.y - min.y));
        var roomZoom = Mathf.Max(2f * HalfWidth / camera.sceneWidth, 2f * HalfHeight / camera.sceneHeight);
        var minZoom = Mathf.Clamp(roomZoom, MinZoom, 1f);
        zoom = Mathf.Max(neededZoom, minZoom);

        // Without the space at the edges, both may still be in the picture
        var isOutside = Mathf.Abs(first.x - second.x) > 2f * HalfWidth / minZoom - 1.5f ||
                        Mathf.Abs(first.y - second.y) > 2f * HalfHeight / minZoom - 1.5f;
        _outsideTime = isOutside ? _outsideTime + Time.deltaTime : 0f;
        if (_outsideTime > OutsideTime) {
            _outsideTime = 0f;
            _coop.Call();
        }

        var half = new Vector2(HalfWidth, HalfHeight) / zoom;
        var goal = position + (second - first) / 2f;

        if (mode == LockedMode) {
            goal.x = ClampIfPossible(goal.x, camera.xLockMin, camera.xLockMax);
            goal.y = ClampIfPossible(goal.y, camera.yLockMin, camera.yLockMax);
        }

        // Both players matter more than the area, and the end of the room matters most
        goal.x = ClampOrMiddle(goal.x, max.x - half.x, min.x + half.x);
        goal.y = ClampOrMiddle(goal.y, max.y - half.y, min.y + half.y);
        goal.x = ClampOrMiddle(goal.x, half.x, camera.sceneWidth - half.x);
        goal.y = ClampOrMiddle(goal.y, half.y, camera.sceneHeight - half.y);
        return goal;
    }

    /// <summary>
    /// The game only lights up what is around its own hero. Do that for both.
    /// </summary>
    private void UpdateLight() {
        var hero = HeroController.SilentInstance;
        if (!hero || !hero.heroLight || !hero.vignette) {
            return;
        }

        var other = _coop.GetPlayerTwo();
        if (other) {
            var own = hero.heroLight;
            if (!_light) {
                _light = Object.Instantiate(own.gameObject).GetComponent<SpriteRenderer>();
                foreach (var fsm in _light.GetComponents<PlayMakerFSM>()) {
                    Object.Destroy(fsm);
                }
            }

            if (_light.transform.parent != other.transform) {
                _light.transform.SetParent(other.transform, false);
                _light.transform.localPosition = own.transform.localPosition;
            }

            _light.transform.localScale = own.transform.localScale;
            _light.color = own.color;
            _light.enabled = own.enabled;
        }

        var isNew = _darkness != hero.vignette.transform;
        _darkness = hero.vignette.transform;
        if (isNew || _darkness.localPosition != _newDarknessPosition) {
            _darknessPosition = _darkness.localPosition;
        }

        if (isNew || _darkness.localScale != _newDarknessScale) {
            _darknessScale = _darkness.localScale;
        }

        var goal = other ? (Vector2) (other.transform.position - hero.transform.position) / 2f : Vector2.zero;
        _darknessShift = Vector2.SmoothDamp(_darknessShift, goal, ref _darknessSpeed, MoveTime);

        // The hero looks left by being mirrored
        var heroScale = hero.transform.localScale;
        _darkness.localPosition = _darknessPosition +
                                  new Vector3(_darknessShift.x / heroScale.x, _darknessShift.y / heroScale.y);
        _darkness.localScale = _darknessScale / _zoom;
        _newDarknessPosition = _darkness.localPosition;
        _newDarknessScale = _darkness.localScale;
    }

    private static float ClampIfPossible(float value, float min, float max) => min <= max ? Mathf.Clamp(value, min, max) : value;

    private static float ClampOrMiddle(float value, float min, float max) =>
        min <= max ? Mathf.Clamp(value, min, max) : (min + max) / 2f;
}
