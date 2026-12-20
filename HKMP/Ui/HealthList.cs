// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using Hkmp.Game.Client;
using Hkmp.Game.Client.Skin.Design;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui.Component;
using Hkmp.Ui.Resources;
using UnityEngine;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// A list of the other players with their masks at the left side of the screen, also of those in other rooms.
/// </summary>
internal class HealthList {
    /// <summary>
    /// How many players fit in the list.
    /// </summary>
    private const int MaxRows = 8;

    private const float Left = 34f;
    private const float Top = 770f;
    private const float Width = 560f;
    private const float Height = 76f;

    private readonly Row[] _rows = new Row[MaxRows];

    public HealthList(ComponentGroup group) {
        for (var i = 0; i < MaxRows; i++) {
            _rows[i] = new Row(group, new Vector2(Left + Width / 2f, Top - i * Height));
        }
    }

    /// <summary>
    /// Show the given players.
    /// </summary>
    /// <param name="players">The name, the health, the look of the masks and whether they are in our room, for each player.</param>
    public void SetRows(IReadOnlyList<(string Name, PlayerHealth Health, MaskLook Look, bool IsHere)> players) {
        // The game hides its own health for the inventory and cutscenes
        var isHudOut = players.Count > 0 && IsHudOut();

        for (var i = 0; i < MaxRows; i++) {
            if (i < players.Count && !isHudOut) {
                _rows[i].Show(players[i].Name, players[i].Health, players[i].Look, players[i].IsHere);
            } else {
                _rows[i].Hide();
            }
        }
    }

    private static PlayMakerFSM _hud;

    private static bool IsHudOut() {
        if (!_hud) {
            var cameras = GameCameras.instance;
            if (!cameras || !cameras.hudCanvas) {
                return true;
            }

            _hud = PlayMakerFSM.FindFsmOnGameObject(cameras.hudCanvas, "Slide Out");
            if (!_hud) {
                return false;
            }
        }

        return _hud.ActiveStateName.Contains("Out");
    }

    /// <summary>
    /// One player.
    /// </summary>
    private class Row : Component.Component {
        private const int MaxMasks = 18;
        private const float MaskSize = 52f;
        private const float MaskDistance = 32f;

        /// <summary>
        /// The empty space at the sides of the pictures.
        /// </summary>
        private const float MaskMargin = 9f;

        private readonly Text _name;
        private readonly List<Image> _masks = [];
        private PlayerHealth _health;
        private MaskLook _look;

        public Row(ComponentGroup group, Vector2 position) : base(group, position, new Vector2(Width, Height)) {
            _name = Add<Text>(new Vector2(0f, 37f), new Vector2(Width, 34f));
            _name.font = UiFonts.UIFontRegular;
            _name.fontSize = 27;
            _name.alignment = TextAnchor.MiddleLeft;
            _name.horizontalOverflow = HorizontalWrapMode.Overflow;
            _name.verticalOverflow = VerticalWrapMode.Overflow;

            var shadow = _name.gameObject.AddComponent<Outline>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);

            SetActive(false);
        }

        private T Add<T>(Vector2 position, Vector2 size) where T : Graphic {
            var child = new GameObject(typeof(T).Name);
            var transform = child.AddComponent<RectTransform>();
            transform.SetParent(GameObject.transform, false);
            transform.anchorMin = transform.anchorMax = transform.pivot = Vector2.zero;
            transform.anchoredPosition = position;
            transform.sizeDelta = size;

            var graphic = child.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        public void Show(string name, PlayerHealth health, MaskLook look, bool isHere) {
            // Somebody in another room is less bright
            var brightness = isHere ? 1f : 0.65f;
            _name.text = name;
            _name.color = new Color(1f, 1f, 1f, brightness);

            if (_health != health || _look != look) {
                _health = health;
                _look = look;

                var pictures = FriendHealth.GetMasks(health, look, MaxMasks);
                while (_masks.Count < pictures.Count) {
                    _masks.Add(Add<Image>(
                        new Vector2(_masks.Count * MaskDistance - MaskMargin, -MaskMargin), new Vector2(MaskSize, MaskSize)
                    ));
                }

                for (var i = 0; i < _masks.Count; i++) {
                    _masks[i].enabled = i < pictures.Count;
                    if (i < pictures.Count) {
                        _masks[i].sprite = pictures[i];
                    }
                }
            }

            foreach (var mask in _masks) {
                mask.color = new Color(1f, 1f, 1f, brightness);
            }

            SetActive(true);
        }

        public void Hide() => SetActive(false);
    }
}
