// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Game.Client.Skin;
using Hkmp.Game.Client.Skin.Design;
using Hkmp.Game.LocalCoop;
using Hkmp.Game.Settings;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui;
using Hkmp.Ui.Resources;
using Hkmp.Util;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client;

/// <summary>
/// Where the health of other players is shown.
/// </summary>
internal enum HealthDisplay {
    Off,
    AboveHeads,
    List,
    Both
}

/// <summary>
/// Shows the masks of the other players above their heads and in a list, and tells them how many we have.
/// </summary>
internal class FriendHealth {
    /// <summary>
    /// The time in seconds between updates of what is shown.
    /// </summary>
    private const float ShowInterval = 0.1f;

    private readonly NetClient _netClient;
    private readonly ServerSettings _serverSettings;
    private readonly ModSettings _modSettings;
    private readonly Dictionary<ushort, ClientPlayerData> _playerData;

    /// <summary>
    /// The last health that was received from each of the other players.
    /// </summary>
    private readonly Dictionary<ushort, PlayerHealth> _others = new();

    /// <summary>
    /// The masks above the heads of the players in our room.
    /// </summary>
    private readonly Dictionary<ushort, MaskRow> _rows = new();

    /// <summary>
    /// The last health that was sent, or null if the others don't know it.
    /// </summary>
    private PlayerHealth _own;

    /// <summary>
    /// The number of the last message. It goes on if the rule is turned off in between.
    /// </summary>
    private int _number;

    /// <summary>
    /// The time from which what is shown is updated again.
    /// </summary>
    private float _nextShowTime;

    public FriendHealth(
        NetClient netClient,
        ServerSettings serverSettings,
        ModSettings modSettings,
        Dictionary<ushort, ClientPlayerData> playerData
    ) {
        _netClient = netClient;
        _serverSettings = serverSettings;
        _modSettings = modSettings;
        _playerData = playerData;
    }

    /// <summary>
    /// Register the hooks.
    /// </summary>
    public void RegisterHooks() {
        Clear();
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= OnUpdate;
        Clear();
    }

    private void Clear() {
        Hide();
        _own = null;
        _number = 0;
    }

    /// <summary>
    /// Forget and hide the health of the others.
    /// </summary>
    private void Hide() {
        foreach (var row in _rows.Values) {
            row.Destroy();
        }

        _rows.Clear();
        _others.Clear();
        UiManager.HealthList?.SetRows([]);
        UiManager.HealthList?.SetPlayerTwo(null, null, 0, 0);
    }

    /// <summary>
    /// Callback method for when the health of another player is received.
    /// </summary>
    public void OnHealth(PlayerHealth health) {
        if (!_others.TryGetValue(health.Id, out var known) || known.Number < health.Number) {
            _others[health.Id] = health;
            _nextShowTime = 0f;
        }
    }

    /// <summary>
    /// Callback method for when another player disconnects.
    /// </summary>
    public void OnPlayerDisconnect(ushort id) {
        _others.Remove(id);
        RemoveRow(id);
    }

    private void RemoveRow(ushort id) {
        if (_rows.TryGetValue(id, out var row)) {
            row.Destroy();
            _rows.Remove(id);
        }
    }

    private void OnUpdate() {
        // With two players at one screen, both always need to see their health
        var coop = CoopHost.Current;
        if (!_serverSettings.ShowHealth && coop == null && !SecondCopy.IsOn) {
            if (_own != null) {
                Hide();
                _own = null;
            }

            return;
        }

        SendOwnHealth();

        if (Time.unscaledTime < _nextShowTime) {
            return;
        }

        _nextShowTime = Time.unscaledTime + ShowInterval;

        if (SecondCopy.IsOn) {
            return;
        }

        var display = _serverSettings.ShowHealth ? _modSettings.HealthDisplay : HealthDisplay.Off;
        UpdateRows(display is HealthDisplay.AboveHeads or HealthDisplay.Both);

        UiManager.HealthList.SetRows(display is not (HealthDisplay.List or HealthDisplay.Both)
            ? []
            : _playerData.Values
                .Where(player => _others.ContainsKey(player.Id) && !IsPlayerTwo(player))
                .OrderBy(player => player.Id)
                .Select(player => (player.Username, _others[player.Id], GetLook(player.Id), player.IsInLocalScene))
                .ToList()
        );

        var playerTwo = coop == null || coop.IsSplit
            ? null
            : _playerData.Values.FirstOrDefault(IsPlayerTwo);
        var isKnown = playerTwo != null && _others.ContainsKey(playerTwo.Id);
        UiManager.HealthList.SetPlayerTwo(
            isKnown ? _others[playerTwo.Id] : null, isKnown ? GetLook(playerTwo.Id) : null,
            coop?.Guest.Soul ?? 0, coop?.Guest.ReserveSoul ?? 0
        );
    }

    /// <summary>
    /// Tell the others how many masks we have, if that changed.
    /// </summary>
    private void SendOwnHealth() {
        var data = PlayerData.instance;
        if (data == null) {
            return;
        }

        // The rest takes longer, and the number of masks in total hardly ever changes
        if (_own != null && Time.unscaledTime < _nextShowTime &&
            _own.Health == ToByte(data.health) && _own.Lifeblood == ToByte(data.healthBlue)) {
            return;
        }

        if (!HeroController.SilentInstance) {
            return;
        }

        var health = new PlayerHealth {
            Health = ToByte(data.health),
            MaxHealth = ToByte(data.CurrentMaxHealth),
            Lifeblood = ToByte(data.healthBlue)
        };
        if (_own != null && _own.HasSameHealth(health)) {
            return;
        }

        health.Number = ++_number;
        _own = health;
        _netClient.UpdateManager.AddPlayerHealth(health);
    }

    private static byte ToByte(int value) => (byte) System.Math.Max(0, System.Math.Min(byte.MaxValue, value));

    /// <summary>
    /// Show the masks above the heads of the players in our room.
    /// </summary>
    private void UpdateRows(bool isShown) {
        foreach (var id in _rows.Keys.ToList()) {
            if (!isShown || !_rows[id].IsAlive || !IsVisible(id)) {
                RemoveRow(id);
            }
        }

        if (!isShown) {
            return;
        }

        foreach (var pair in _others) {
            if (!IsVisible(pair.Key)) {
                continue;
            }

            var container = _playerData[pair.Key].PlayerContainer;
            if (!_rows.TryGetValue(pair.Key, out var row) || !row.IsOn(container)) {
                RemoveRow(pair.Key);
                _rows[pair.Key] = row = new MaskRow(container);
            }

            row.Show(pair.Value, GetLook(pair.Key));
        }
    }

    /// <summary>
    /// Get the look of the masks of a player. A character changes them a little.
    /// </summary>
    private MaskLook GetLook(ushort id) =>
        _playerData.TryGetValue(id, out var player) ? BuiltInSkins.GetMaskLook(player.SkinHash) : null;

    private bool IsVisible(ushort id) =>
        _playerData.TryGetValue(id, out var player) && player.IsInLocalScene && player.PlayerContainer && !IsPlayerTwo(player);

    /// <summary>
    /// Whether a player is the second one at this computer, whose health is in the corner like that of player 1.
    /// </summary>
    private static bool IsPlayerTwo(ClientPlayerData player) =>
        CoopHost.Current != null && player.Username == SecondCopy.Username;

    /// <summary>
    /// The pictures for the given health: full masks, empty masks and lifeblood, like the game shows them.
    /// </summary>
    /// <param name="health">The health.</param>
    /// <param name="look">The look of the full masks, or null for the normal ones.</param>
    /// <param name="max">The most pictures. Empty masks are left out first.</param>
    public static List<Sprite> GetMasks(PlayerHealth health, MaskLook look, int max) {
        var full = System.Math.Min((int) health.Health, max);
        var lifeblood = System.Math.Min((int) health.Lifeblood, max - full);
        var empty = System.Math.Min(System.Math.Max(0, health.MaxHealth - health.Health), max - full - lifeblood);

        return Enumerable.Repeat(GameMasks.GetFull(look), full)
            .Concat(Enumerable.Repeat(GameMasks.Empty, empty))
            .Concat(Enumerable.Repeat(GameMasks.Lifeblood, lifeblood))
            .ToList();
    }

    /// <summary>
    /// The masks above the head of one player.
    /// </summary>
    private class MaskRow {
        private const int MaxMasks = 20;
        private const int MasksPerLine = 10;
        private const float Distance = 0.31f;
        private const float Scale = 0.33f;

        private readonly GameObject _container;
        private readonly GameObject _object;
        private readonly List<SpriteRenderer> _masks = [];
        private PlayerHealth _health;
        private MaskLook _look;

        public MaskRow(GameObject container) {
            _container = container;
            _object = new GameObject("Health");
            _object.transform.position = container.transform.position + new Vector3(0f, 1.78f, -0.001f);
            _object.transform.SetParent(container.transform);
            _object.AddComponent<KeepWorldScalePositive>();
        }

        public bool IsAlive => _object;

        public bool IsOn(GameObject container) => IsAlive && _container == container;

        public void Show(PlayerHealth health, MaskLook look) {
            if (_health == health && _look == look) {
                return;
            }

            _health = health;
            _look = look;

            var pictures = GetMasks(health, look, MaxMasks);
            while (_masks.Count < pictures.Count) {
                var mask = new GameObject("Mask");
                mask.transform.SetParent(_object.transform, false);
                mask.transform.localScale = new Vector3(Scale, Scale, 1f);
                _masks.Add(mask.AddComponent<SpriteRenderer>());
            }

            // Lines of the same length, so that 11 masks are 6 and 5 instead of 10 and 1
            var lines = System.Math.Max(1, (pictures.Count + MasksPerLine - 1) / MasksPerLine);
            var perLine = (pictures.Count + lines - 1) / lines;
            for (var i = 0; i < _masks.Count; i++) {
                _masks[i].gameObject.SetActive(i < pictures.Count);
                if (i >= pictures.Count) {
                    continue;
                }

                var line = i / perLine;
                var inLine = System.Math.Min(perLine, pictures.Count - line * perLine);
                _masks[i].sprite = pictures[i];
                _masks[i].transform.localPosition = new Vector3(
                    (i % perLine - (inLine - 1) / 2f) * Distance, line * Distance * 1.25f, 0f
                );
            }
        }

        public void Destroy() {
            if (_object) {
                Object.Destroy(_object);
            }
        }
    }
}
