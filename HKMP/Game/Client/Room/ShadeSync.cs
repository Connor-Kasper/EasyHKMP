// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Fsm;
using Hkmp.Networking.Packet.Data;
using Hkmp.Ui;
using Hkmp.Util;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Shows the shades of all players to everyone in the room. One game lets the shade fight: that of its owner, or if the owner
/// is somewhere else, that of another player in the room. The others show what it does there. Everyone can help to defeat it,
/// but the Geo and soul always go to its owner.
/// </summary>
internal class ShadeSync {
    private const string FsmName = "Shade Control";
    private const string KilledState = "Killed";

    /// <summary>
    /// The name that the game gives to the shade of the local player.
    /// </summary>
    private const string OwnShadeName = "Hollow Shade(Clone)";

    /// <summary>
    /// The start of the names of all shades.
    /// </summary>
    private const string ShadeName = "Hollow Shade";

    /// <summary>
    /// The time in seconds between two positions, and between two checks of which shades should be in the room.
    /// </summary>
    private const float SendInterval = 1f / 30f;
    private const float CheckInterval = 0.25f;

    /// <summary>
    /// Health for shades that only show what happens somewhere else, so they are never defeated here.
    /// </summary>
    private const int EndlessHealth = 99999;

    /// <summary>
    /// The values in PlayerData that describe a shade, with the FSM variable that the shade stores them in.
    /// </summary>
    private static readonly (string Field, string Variable)[] Fields = [
        (nameof(PlayerData.shadeHealth), "HP"),
        (nameof(PlayerData.nailDamage), "nailDamage"),
        (nameof(PlayerData.shadeMP), "SP"),
        (nameof(PlayerData.shadeFireballLevel), "Fireball Level"),
        (nameof(PlayerData.shadeQuakeLevel), "Quake Level"),
        (nameof(PlayerData.shadeScreamLevel), "Scream Level"),
        (nameof(PlayerData.shadeSpecialType), "Special Type"),
        (nameof(PlayerData.royalCharmState), "Royal Charm State")
    ];

    /// <summary>
    /// Where the shade of a player is and how strong it is.
    /// </summary>
    private class ShadeInfo {
        public string Scene { get; set; } = "";
        public string MapZone { get; set; } = "";
        public Vector2 Position { get; set; }
        public int[] Strength { get; set; } = [];

        /// <summary>
        /// The health that is left if it was already hit, or 0.
        /// </summary>
        public int HealthLeft { get; set; }
    }

    /// <summary>
    /// A shade in the current room.
    /// </summary>
    private class Shade {
        public GameObject Object { get; set; }
        public PlayMakerFSM Fsm { get; set; }
        public HealthManager Health { get; set; }

        /// <summary>
        /// Whether this only shows what the shade does in the game of another player.
        /// </summary>
        public bool IsPuppet { get; set; }
    }

    private readonly Action<RoomEvent> _send;
    private readonly Func<ushort, GameObject> _getPlayerObject;
    private readonly Func<IEnumerable<ushort>> _getPlayersInRoom;
    private readonly Func<ushort, string> _getName;

    /// <summary>
    /// Adds a text above an object.
    /// </summary>
    private readonly Action<GameObject, string> _addLabel;

    private readonly Dictionary<ushort, ShadeInfo> _infos = new();
    private readonly Dictionary<ushort, Shade> _shades = new();

    /// <summary>
    /// The last info that was sent, as text to compare it.
    /// </summary>
    private string _lastInfo;

    /// <summary>
    /// Whether it is known which other players are in the current room.
    /// </summary>
    private bool _knowsPlayers;

    private float _nextSend;
    private float _nextCheck;

    /// <summary>
    /// The ID of the local player.
    /// </summary>
    public ushort LocalId { get; set; }

    public ShadeSync(
        Action<RoomEvent> send,
        Func<ushort, GameObject> getPlayerObject,
        Func<IEnumerable<ushort>> getPlayersInRoom,
        Func<ushort, string> getName,
        Action<GameObject, string> addLabel
    ) {
        _send = send;
        _getPlayerObject = getPlayerObject;
        _getPlayersInRoom = getPlayersInRoom;
        _getName = getName;
        _addLabel = addLabel;
    }

    /// <summary>
    /// Whether an object is a shade. Shades are shared even if every player has their own enemies.
    /// </summary>
    public static bool IsShade(GameObject gameObject) => gameObject.name.StartsWith(ShadeName);

    /// <summary>
    /// Start when connecting to a server.
    /// </summary>
    public void Start() {
        _infos.Clear();
        _lastInfo = null;
        _send.Invoke(new RoomEvent { Type = RoomEventType.ShadeRequest });
    }

    /// <summary>
    /// Remove everything when disconnecting. The shade of the local player stays.
    /// </summary>
    public void Stop() {
        foreach (var pair in _shades.Where(pair => pair.Key != LocalId && pair.Value.Object)) {
            Object.Destroy(pair.Value.Object);
        }

        _infos.Clear();
        OnLeaveRoom();
    }

    /// <summary>
    /// Forget the shades in the previous room.
    /// </summary>
    public void OnLeaveRoom() {
        _shades.Clear();
        _knowsPlayers = false;
    }

    /// <summary>
    /// It is now known which other players are in the room.
    /// </summary>
    public void OnEnterRoom() => _knowsPlayers = true;

    /// <summary>
    /// Another player entered the room.
    /// </summary>
    public void OnPlayerEnter(ushort id) {
        var playersInRoom = _getPlayersInRoom.Invoke().ToList();

        foreach (var pair in _shades.ToList()) {
            var owner = pair.Key;
            var shade = pair.Value;
            if (owner == LocalId || shade.IsPuppet || !shade.Object) {
                continue;
            }

            // The new player lets it fight from now on, see CheckShades
            if (id == owner || id < LocalId && !playersInRoom.Contains(owner)) {
                SendState(owner, shade, RoomEventType.ShadeHandover, "");

                if (_infos.TryGetValue(owner, out var info)) {
                    info.HealthLeft = shade.Health.hp;
                }

                Remove(owner);
            }
        }
    }

    /// <summary>
    /// Another player left the server.
    /// </summary>
    public void OnPlayerDisconnect(ushort id) {
        _infos.Remove(id);
        Remove(id);
    }

    private void Remove(ushort id) {
        if (_shades.TryGetValue(id, out var shade) && shade.Object) {
            Object.Destroy(shade.Object);
        }

        _shades.Remove(id);
    }

    public void Update() {
        var hero = HeroController.SilentInstance;
        if (!hero) {
            return;
        }

        if (Time.unscaledTime >= _nextCheck) {
            _nextCheck = Time.unscaledTime + CheckInterval;

            SendInfo();

            if (_knowsPlayers) {
                CheckShades();
            }
        }

        if (Time.unscaledTime >= _nextSend) {
            _nextSend = Time.unscaledTime + SendInterval;

            foreach (var pair in _shades) {
                if (!pair.Value.IsPuppet && pair.Value.Object) {
                    SendState(pair.Key, pair.Value, RoomEventType.ShadeMove, "");
                }
            }
        }
    }

    /// <summary>
    /// Tell the others where the shade of the local player is, if that changed.
    /// </summary>
    private void SendInfo() {
        var playerData = PlayerData.instance;
        var scene = playerData.GetBool(nameof(PlayerData.soulLimited))
            ? playerData.GetString(nameof(PlayerData.shadeScene))
            : "";
        if (string.IsNullOrEmpty(scene) || scene == "None") {
            scene = "";
        }

        var values = new List<float> {
            playerData.GetFloat(nameof(PlayerData.shadePositionX)),
            playerData.GetFloat(nameof(PlayerData.shadePositionY))
        };
        values.AddRange(Fields.Select(field => (float) playerData.GetInt(field.Field)));

        var roomEvent = new RoomEvent {
            Type = RoomEventType.ShadeInfo,
            Text = scene + "|" + playerData.GetString(nameof(PlayerData.shadeMapZone)),
            Values = values.ToArray()
        };

        var info = scene == "" ? "" : roomEvent.Text + string.Join("|", roomEvent.Values);
        if (info != _lastInfo) {
            _lastInfo = info;
            _send.Invoke(roomEvent);
        }
    }

    /// <summary>
    /// Make sure that the shades that this game should let fight are in the room.
    /// </summary>
    private void CheckShades() {
        // The game puts the shade of the local player in the room by itself
        var playerData = PlayerData.instance;
        var scene = SceneUtil.GetCurrentSceneName();
        if ((!_shades.TryGetValue(LocalId, out var ownShade) || !ownShade.Object) &&
            playerData.GetBool(nameof(PlayerData.soulLimited)) &&
            playerData.GetString(nameof(PlayerData.shadeScene)) == scene) {
            var ownObject = GameObject.Find(OwnShadeName);
            if (ownObject) {
                _shades[LocalId] = Prepare(LocalId, ownObject);
            }
        }

        var playersInRoom = _getPlayersInRoom.Invoke().ToList();

        foreach (var pair in _infos.ToList()) {
            var id = pair.Key;
            var info = pair.Value;

            if (info.Scene != scene) {
                // It was defeated, or its owner died again somewhere else
                Remove(id);
                continue;
            }

            // The owner lets it fight, or if the owner is not here, the player that has been connected the longest
            if (playersInRoom.Contains(id) || playersInRoom.Any(other => other < LocalId)) {
                continue;
            }

            if (_shades.TryGetValue(id, out var shade) && shade.Object) {
                if (!shade.IsPuppet) {
                    continue;
                }

                // The player that let it fight left, so continue here
                var position = shade.Object.transform.position;
                Remove(id);
                Create(id, info, position, false);
            } else {
                Create(id, info, info.Position, false);
            }
        }
    }

    /// <summary>
    /// Put the shade of another player in the room.
    /// </summary>
    private Shade Create(ushort id, ShadeInfo info, Vector2 position, bool isPuppet) {
        var sceneManager = global::GameManager.instance.sm;
        var prefab = sceneManager ? sceneManager.hollowShadeObject : null;
        if (!prefab) {
            return null;
        }

        Logger.Info($"Adding shade of player {id}, shows only: {isPuppet}");

        var gameObject = Object.Instantiate(
            prefab,
            new Vector3(position.x, position.y, 0.006f),
            Quaternion.identity
        );
        gameObject.name = $"{ShadeName} ({_getName.Invoke(id)})";

        var fsm = gameObject.LocateMyFSM(FsmName);

        // It should be as strong as its owner, not as strong as the shade of the local player would be
        for (var i = 0; i < Fields.Length && i < info.Strength.Length; i++) {
            fsm.FsmVariables.GetFsmInt(Fields[i].Variable).Value = info.Strength[i];
        }

        fsm.FsmVariables.GetFsmString("Map Zone").Value = info.MapZone;
        RemoveActions(fsm, null, action => action is GetPlayerDataInt or GetPlayerDataString);

        // It does not belong to the local player, so it must not give them Geo or soul
        var createCorpse = fsm.GetFirstAction<CreateObject>(KilledState);
        var corpsePrefab = createCorpse.gameObject.Value;
        RemoveActions(fsm, KilledState, action => action == createCorpse || action is SetScale);
        fsm.InsertMethod(KilledState, 0, () => {
            // If the local player gets control of it at the same moment, do not add it again. The info can be a newer one
            // than the shade was made with
            if (_infos.TryGetValue(id, out var currentInfo)) {
                currentInfo.Scene = "";
            }

            _shades.Remove(id);

            CreateCorpse(id, corpsePrefab, gameObject.transform);

            if (!isPuppet) {
                _send.Invoke(new RoomEvent { Type = RoomEventType.ShadeKilled, Key = id });
            }
        });

        var shade = new Shade {
            Object = gameObject,
            Fsm = fsm,
            Health = gameObject.GetComponent<HealthManager>(),
            IsPuppet = isPuppet
        };

        if (isPuppet) {
            MakePuppet(shade);
            _addLabel.Invoke(gameObject, GetLabel(id));
        } else {
            // It always returns to where its owner died
            fsm.InsertMethod("Special Type", 0, () => {
                fsm.FsmVariables.GetFsmVector3("Start Pos").Value = info.Position;

                if (info.HealthLeft > 0) {
                    shade.Health.hp = info.HealthLeft;
                }
            });

            Prepare(id, gameObject, shade);
        }

        _shades[id] = shade;
        return shade;
    }

    /// <summary>
    /// Prepare a shade that fights in this game: the others should see everything that it does.
    /// </summary>
    private Shade Prepare(ushort id, GameObject gameObject, Shade shade = null) {
        shade ??= new Shade {
            Object = gameObject,
            Fsm = gameObject.LocateMyFSM(FsmName),
            Health = gameObject.GetComponent<HealthManager>()
        };

        foreach (var state in shade.Fsm.FsmStates) {
            var name = state.Name;
            shade.Fsm.InsertMethod(name, 0, () => SendState(id, shade, RoomEventType.ShadeState, name));
        }

        // The others may have hit it already before the local player came here
        if (id == LocalId && _infos.TryGetValue(id, out var info)) {
            _infos.Remove(id);
            ApplyHandover(shade, info);
        }

        _addLabel.Invoke(gameObject, GetLabel(id));
        return shade;
    }

    private string GetLabel(ushort id) => id == LocalId ? "Your shade" : _getName.Invoke(id) + "'s shade";

    /// <summary>
    /// Make a shade only show what another game sends.
    /// </summary>
    private static void MakePuppet(Shade shade) {
        var fsm = shade.Fsm;

        foreach (var state in fsm.FsmStates) {
            state.Transitions = [];
        }

        fsm.Fsm.GlobalTransitions = [];

        // Keep what can be seen and heard, but not what moves it or makes decisions
        RemoveActions(fsm, null, action => action
            is ChaseObject or ChaseObjectV2 or DistanceFly or FaceObject or ObjectJitter or DecelerateV2 or DecelerateXY
            or GetVelocity2d or iTweenMoveTo or SetHP or CheckCollisionSide or CheckCollisionSideEnter or SetParent
            or PlayerDataBoolTest or GetPosition or IntOperator ||
            action is SetVelocity2d velocity && velocity.gameObject.OwnerOption == OwnerDefaultOption.UseOwner
        );

        // It can be hit, which the game that lets it fight sees as well
        shade.Health.hp = EndlessHealth;

        foreach (var other in shade.Object.GetComponents<PlayMakerFSM>().Where(other => other.FsmName == "Dreamnail Kill")) {
            Object.Destroy(other);
        }

        var recoil = shade.Object.GetComponent<Recoil>();
        if (recoil) {
            Object.Destroy(recoil);
        }

        var body = shade.Object.GetComponent<Rigidbody2D>();
        body.velocity = Vector2.zero;
        body.isKinematic = true;

        shade.Object.AddComponent<PositionInterpolation>();

        // The first states look up the parts of the shade
        MonoBehaviourUtil.Instance.StartCoroutine(Initialize());
        return;

        IEnumerator Initialize() {
            yield return null;

            if (shade.Object && fsm.ActiveStateName is "Pause" or "") {
                fsm.SetState("Init");
            }
        }
    }

    /// <summary>
    /// Remove actions from one or all states of an FSM.
    /// </summary>
    private static void RemoveActions(PlayMakerFSM fsm, string stateName, Func<FsmStateAction, bool> filter) {
        foreach (var state in fsm.FsmStates) {
            if (stateName == null || state.Name == stateName) {
                state.Actions = state.Actions.Where(action => !filter.Invoke(action)).ToArray();
            }
        }
    }

    /// <summary>
    /// Send the position of a shade, and optionally the state that it is in.
    /// </summary>
    private void SendState(ushort id, Shade shade, RoomEventType type, string state) {
        var transform = shade.Object.transform;
        var position = transform.position;

        _send.Invoke(new RoomEvent {
            Type = type,
            Key = id,
            Text = state,
            Values = [position.x, position.y, transform.localScale.x, shade.Health.hp]
        });
    }

    /// <summary>
    /// Another player sent where their shade is.
    /// </summary>
    public void ApplyInfo(RoomEvent roomEvent) {
        var values = roomEvent.Values;
        if (values.Length < 2) {
            return;
        }

        var separator = roomEvent.Text.IndexOf('|');
        var info = new ShadeInfo {
            Scene = roomEvent.Text.Substring(0, Mathf.Max(0, separator)),
            MapZone = roomEvent.Text.Substring(separator + 1),
            Position = new Vector2(values[0], values[1]),
            Strength = values.Skip(2).Select(value => (int) value).ToArray()
        };

        // Owners send this again when someone joins, and then it is still the same shade
        if (_infos.TryGetValue(roomEvent.PlayerId, out var previous) && previous.Scene == info.Scene &&
            previous.Position == info.Position) {
            info.HealthLeft = previous.HealthLeft;
        }

        _infos[roomEvent.PlayerId] = info;
    }

    /// <summary>
    /// A new player wants to know where all shades are.
    /// </summary>
    public void ApplyRequest() => _lastInfo = null;

    /// <summary>
    /// Another player sent what a shade does in their game.
    /// </summary>
    public void ApplyState(RoomEvent roomEvent) {
        var id = (ushort) roomEvent.Key;
        var values = roomEvent.Values;
        if (values.Length < 4 || id == LocalId || !_infos.TryGetValue(id, out var info) ||
            info.Scene != SceneUtil.GetCurrentSceneName()) {
            return;
        }

        if (!_shades.TryGetValue(id, out var shade) || !shade.Object) {
            shade = Create(id, info, new Vector2(values[0], values[1]), true);
            if (shade == null) {
                return;
            }
        }

        if (!shade.IsPuppet) {
            return;
        }

        info.HealthLeft = (int) values[3];

        var transform = shade.Object.transform;
        shade.Object.GetComponent<PositionInterpolation>().SetNewPosition(
            new Vector3(values[0], values[1], transform.localPosition.z)
        );
        transform.localScale = new Vector3(values[2], transform.localScale.y, transform.localScale.z);

        if (roomEvent.Text != "") {
            shade.Fsm.SetState(roomEvent.Text);
        }
    }

    /// <summary>
    /// Another player let a shade fight until its owner came, or a player that has been connected longer.
    /// </summary>
    public void ApplyHandover(RoomEvent roomEvent) {
        if (roomEvent.Values.Length < 4) {
            return;
        }

        var info = new ShadeInfo {
            Position = new Vector2(roomEvent.Values[0], roomEvent.Values[1]),
            HealthLeft = (int) roomEvent.Values[3]
        };

        if (_shades.TryGetValue((ushort) roomEvent.Key, out var shade) && shade.Object && !shade.IsPuppet) {
            ApplyHandover(shade, info);
        } else if (roomEvent.Key != LocalId) {
            // Show it where it is now. If the local player should let it fight, CheckShades continues from there
            ApplyState(roomEvent);
        } else {
            // It is applied as soon as the game adds the shade
            _infos[LocalId] = info;
        }
    }

    private static void ApplyHandover(Shade shade, ShadeInfo info) {
        MonoBehaviourUtil.Instance.StartCoroutine(Apply());
        return;

        IEnumerator Apply() {
            // First let it find out where it belongs
            while (shade.Object && shade.Fsm.ActiveStateName is "" or "Pause" or "Friendly?" or "Init" or "Special Type") {
                yield return null;
            }

            if (shade.Object) {
                shade.Object.transform.position = new Vector3(
                    info.Position.x,
                    info.Position.y,
                    shade.Object.transform.position.z
                );
                shade.Health.hp = Mathf.Min(shade.Health.hp, info.HealthLeft);
            }
        }
    }

    /// <summary>
    /// Another player defeated a shade while its owner was not there.
    /// </summary>
    public void ApplyKilled(RoomEvent roomEvent) {
        if (roomEvent.Key != LocalId) {
            if (_infos.TryGetValue((ushort) roomEvent.Key, out var info)) {
                info.Scene = "";
            }

            return;
        }

        var name = _getName.Invoke(roomEvent.PlayerId);
        MonoBehaviourUtil.Instance.StartCoroutine(Collect());
        return;

        IEnumerator Collect() {
            while (!HeroController.SilentInstance ||
                   global::GameManager.instance.gameState != GlobalEnums.GameState.PLAYING) {
                yield return null;
            }

            var playerData = PlayerData.instance;
            if (!playerData.GetBool(nameof(PlayerData.soulLimited))) {
                yield break;
            }

            // The same as the game does when the player defeats it
            var geo = playerData.GetInt(nameof(PlayerData.geoPool));
            playerData.SetInt(nameof(PlayerData.geoPool), 0);
            playerData.SetString(nameof(PlayerData.shadeScene), "None");
            global::GameManager.instance.EndSoulLimiter();
            PlayMakerFSM.BroadcastEvent("SOUL LIMITER DOWN");

            if (geo > 0) {
                HeroController.instance.AddGeo(geo);
            }

            UiManager.InternalChatBox.AddMessage(
                $"{name} defeated your shade. {(geo > 0 ? $"You got your {geo} Geo back." : "Your soul is whole again.")}"
            );
        }
    }

    /// <summary>
    /// Show the end of a shade of another player: the same effects, with the particles flying to its owner.
    /// </summary>
    private void CreateCorpse(ushort id, GameObject prefab, Transform shade) {
        var corpse = Object.Instantiate(prefab, shade.position, Quaternion.identity);
        corpse.name = $"{ShadeName} Death ({_getName.Invoke(id)})";

        var scale = corpse.transform.localScale;
        corpse.transform.localScale = new Vector3(shade.localScale.x, scale.y, scale.z);

        RemoveActions(corpse.LocateMyFSM(FsmName), null, action => action
            is SendMessage or CallMethodProper or GetPlayerDataInt or SetPlayerDataInt or SetPlayerDataString ||
            action is SendEventByName sendEvent && sendEvent.sendEvent.Value == "SOUL LIMITER DOWN"
        );

        var owner = _getPlayerObject.Invoke(id);
        var orbFsm = corpse.LocateMyFSM("Shade Orbs");
        var spawnOrbs = orbFsm.GetFirstAction<SpawnRandomObjectsOverTime>("Orbs");
        RemoveActions(orbFsm, "Orbs", action => action == spawnOrbs);

        if (owner) {
            orbFsm.InsertMethod("Orbs", 0, () => MonoBehaviourUtil.Instance.StartCoroutine(
                SpawnOrbs(spawnOrbs, corpse, owner)
            ));
        }
    }

    /// <summary>
    /// Let particles fly from a defeated shade to its owner.
    /// </summary>
    private static IEnumerator SpawnOrbs(SpawnRandomObjectsOverTime spawn, GameObject corpse, GameObject owner) {
        for (var time = 0f; time < 0.75f && corpse && owner; time += spawn.frequency.Value) {
            var amount = Random.Range(spawn.spawnMin.Value, spawn.spawnMax.Value + 1);
            for (var i = 0; i < amount; i++) {
                var variation = spawn.originVariation.Value;
                var offset = new Vector3(Random.Range(-variation, variation), Random.Range(-variation, variation));

                var orb = Object.Instantiate(
                    spawn.gameObject.Value,
                    corpse.transform.position + offset,
                    Quaternion.identity
                );
                var fsm = orb.LocateMyFSM("Shade Orb Control");

                // It looks up the local player to fly to
                var find = fsm.GetFirstAction<FindGameObject>("Init");
                var target = find.store;
                var index = Array.IndexOf(fsm.GetState("Init").Actions, find);
                fsm.RemoveAction("Init", index);
                fsm.InsertMethod("Init", index, () => target.Value = owner);

                // It gives soul to the local player when it arrives
                RemoveActions(fsm, "Get", action => action is SendMessage);
            }

            yield return new WaitForSeconds(spawn.frequency.Value);
        }
    }
}
