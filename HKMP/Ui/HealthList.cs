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

    /// <summary>
    /// Where the health of player 2 is in local co-op.
    /// </summary>
    private const float PlayerTwoRight = 1886f;
    private const float PlayerTwoTop = 985f;

    private readonly Row[] _rows = new Row[MaxRows];

    /// <summary>
    /// The health and soul of player 2 in local co-op, in the other upper corner of the screen.
    /// </summary>
    private readonly Row _playerTwo;

    public HealthList(ComponentGroup group) {
        for (var i = 0; i < MaxRows; i++) {
            _rows[i] = new Row(group, new Vector2(Left + Width / 2f, Top - i * Height));
        }

        _playerTwo = new Row(group, new Vector2(PlayerTwoRight - Width / 2f, PlayerTwoTop), true);
    }

    /// <summary>
    /// Show the given players.
    /// </summary>
    /// <param name="players">The name, the health, the look of the masks and whether they are in our room, for each player.</param>
    public void SetRows(IReadOnlyList<(string Name, PlayerHealth Health, MaskLook Look, bool IsHere)> players) {
        // The game hides its own health for the inventory and cutscenes, and covers it with its fades
        var opacity = players.Count > 0 ? HudVisibility.GetOpacity() : 0f;

        for (var i = 0; i < MaxRows; i++) {
            if (i < players.Count && opacity > 0.01f) {
                _rows[i].Show(players[i].Name, players[i].Health, players[i].Look, players[i].IsHere, opacity);
            } else {
                _rows[i].Hide();
            }
        }
    }

    /// <summary>
    /// One player.
    /// </summary>
    /// <summary>
    /// Show the health and soul of player 2 in local co-op.
    /// </summary>
    public void SetPlayerTwo(PlayerHealth health, MaskLook look, int soul, int reserveSoul) {
        var opacity = health != null ? HudVisibility.GetOpacity() : 0f;
        if (opacity > 0.01f) {
            _playerTwo.Show("Player 2", health, look, true, opacity);
            _playerTwo.ShowSoul(soul, reserveSoul, opacity);
        } else {
            _playerTwo.Hide();
        }
    }

    private class Row : Component.Component {
        private const int MaxMasks = 18;
        private const float MaskSize = 52f;
        private const float MaskDistance = 32f;

        /// <summary>
        /// The soul that a spell costs, and the size of the bar for it.
        /// </summary>
        private const float SoulPart = 33f;
        private const float SoulWidth = 58f;
        private const float SoulHeight = 9f;
        private const float SoulSpacing = 5f;

        /// <summary>
        /// The empty space at the sides of the pictures.
        /// </summary>
        private const float MaskMargin = 9f;

        private readonly Text _name;
        private readonly List<Image> _masks = [];
        /// <summary>
        /// The empty and full parts of the soul, where one part is enough for a spell or to heal once.
        /// </summary>
        private readonly List<(Image Empty, Image Full)> _soul = [];

        /// <summary>
        /// Whether everything is at the right side of the row instead of the left one.
        /// </summary>
        private readonly bool _isRight;

        private PlayerHealth _health;
        private MaskLook _look;

        public Row(ComponentGroup group, Vector2 position, bool isRight = false) : base(
            group, position, new Vector2(Width, Height)
        ) {
            _isRight = isRight;

            _name = Add<Text>(new Vector2(0f, 37f), new Vector2(Width, 34f));
            _name.font = UiFonts.UIFontRegular;
            _name.fontSize = 27;
            _name.alignment = isRight ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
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

        public void Show(string name, PlayerHealth health, MaskLook look, bool isHere, float opacity) {
            // Somebody in another room is less bright
            var brightness = (isHere ? 1f : 0.65f) * opacity;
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
                        if (_isRight) {
                            // The full ones start in the corner, like those of player 1
                            _masks[i].rectTransform.anchoredPosition = new Vector2(
                                Width + MaskMargin - MaskSize - i * MaskDistance, -MaskMargin
                            );
                        }
                    }
                }
            }

            foreach (var mask in _masks) {
                mask.color = new Color(1f, 1f, 1f, brightness);
            }

            SetActive(true);
        }

        /// <summary>
        /// Show the soul below the masks.
        /// </summary>
        public void ShowSoul(int soul, int reserveSoul, float opacity) {
            var total = soul + reserveSoul;
            var numParts = Mathf.Max(3, Mathf.CeilToInt(total / SoulPart));
            while (_soul.Count < numParts) {
                _soul.Add((AddSoul(_soul.Count), AddSoul(_soul.Count)));
            }

            for (var i = 0; i < _soul.Count; i++) {
                var (empty, full) = _soul[i];
                empty.enabled = full.enabled = i < numParts;

                var part = Mathf.Clamp01((total - i * SoulPart) / SoulPart);
                full.rectTransform.sizeDelta = new Vector2(SoulWidth * part, SoulHeight);
                empty.color = new Color(0f, 0f, 0f, 0.55f * opacity);
                full.color = new Color(1f, 1f, 1f, (part >= 1f ? 1f : 0.6f) * opacity);
            }
        }

        private Image AddSoul(int number) {
            var image = Add<Image>(
                new Vector2(Width - number * (SoulWidth + SoulSpacing), -MaskMargin - SoulHeight - 4f),
                new Vector2(SoulWidth, SoulHeight)
            );
            image.rectTransform.pivot = new Vector2(1f, 0f);
            return image;
        }

        public void Hide() => SetActive(false);
    }
}
