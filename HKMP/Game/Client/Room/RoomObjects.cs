// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Hkmp.Animation;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = Hkmp.Logging.Logger;
using Object = UnityEngine.Object;

namespace Hkmp.Game.Client.Room;

/// <summary>
/// Makes the things in a room that react to a player react for everyone: stalactites, platforms that flip, vines, breakable
/// scenery, lifts and so on. The game of the player that sets something off tells the others, and they set off their own.
/// </summary>
internal class RoomObjects {
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>
    /// The FSM states in which lifts that a player stands on start to move.
    /// </summary>
    private static readonly string[] LiftStates = ["Move Up", "Move Down"];

    /// <summary>
    /// The state of the ghost of a dream warrior (Elder Hu, No Eyes, Markoth, Galien, Xero, Gorb and Marmu) in which the
    /// fight starts, after a player dream-nailed it. From there it turns on the warrior.
    /// </summary>
    private const string WarriorFightState = "Ready";

    /// <summary>
    /// The states of the ghost of a dream warrior in which it waits, and can be woken by another player.
    /// </summary>
    private static readonly string[] WarriorWaitStates = ["Idle", "End"];

    /// <summary>
    /// The last state of the cutscene after a player takes a spell, in which the game of that player tells the gates of
    /// the room to open after some of them, like Desolate Dive in Soul Master's room, and the event it sends for that.
    /// </summary>
    private const string RegainControlState = "Regain Control";
    private const string GatesOpenEvent = "BG OPEN";

    /// <summary>
    /// Sends an event to the other players in the room.
    /// </summary>
    private readonly Action<RoomEvent> _send;

    /// <summary>
    /// Get the object of another player in the room.
    /// </summary>
    private readonly Func<ushort, GameObject> _getPlayerObject;

    /// <summary>
    /// The objects in the current room by their key, and the other way around.
    /// </summary>
    private readonly Dictionary<int, Component> _objects = new();
    private readonly Dictionary<Component, int> _keys = new();

    /// <summary>
    /// Objects that were set off and cannot be set off again until the room is loaded again.
    /// </summary>
    private readonly HashSet<Component> _done = [];

    /// <summary>
    /// When an object was last hit.
    /// </summary>
    private readonly Dictionary<Component, float> _hitTimes = new();

    /// <summary>
    /// Whether an event of another player is being applied, which should not be sent again.
    /// </summary>
    private bool _isApplying;

    /// <summary>
    /// Whether bosses are shared entities (full synchronisation without own bosses). Only then is the dream warrior that
    /// one player wakes the same for everyone; otherwise everyone fights their own.
    /// </summary>
    private readonly Func<bool> _areBossesShared;

    public RoomObjects(Action<RoomEvent> send, Func<ushort, GameObject> getPlayerObject, Func<bool> areBossesShared) {
        _send = send;
        _getPlayerObject = getPlayerObject;
        _areBossesShared = areBossesShared;
    }

    /// <summary>
    /// Register the hooks that notice when something is set off.
    /// </summary>
    public void RegisterHooks() {
        On.Breakable.Break += OnBreak;
        On.BreakablePoleSimple.OnTriggerEnter2D += OnHitPole;
        On.StalactiteControl.OnTriggerEnter2D += OnHitStalactite;
        On.DropPlatform.OnCollisionEnter2D += OnTouchPlatform;
        On.ActivateChildrenOnContact.OnTriggerEnter2D += OnActivateChildren;
        On.VinePlatformCut.Cut += OnCutVine;
        On.JellyEgg.Burst += OnBurstEgg;
        On.InfectedBurstLarge.OnTriggerEnter2D += OnBurstInfection;
        On.BridgeLever.OnTriggerEnter2D += OnHitLever;
        On.HutongGames.PlayMaker.Actions.SendEventByName.OnEnter += OnSendEvent;
        WaterEffects.RegisterHooks();
    }

    /// <summary>
    /// Deregister the hooks.
    /// </summary>
    public void DeregisterHooks() {
        On.Breakable.Break -= OnBreak;
        On.BreakablePoleSimple.OnTriggerEnter2D -= OnHitPole;
        On.StalactiteControl.OnTriggerEnter2D -= OnHitStalactite;
        On.DropPlatform.OnCollisionEnter2D -= OnTouchPlatform;
        On.ActivateChildrenOnContact.OnTriggerEnter2D -= OnActivateChildren;
        On.VinePlatformCut.Cut -= OnCutVine;
        On.JellyEgg.Burst -= OnBurstEgg;
        On.InfectedBurstLarge.OnTriggerEnter2D -= OnBurstInfection;
        On.BridgeLever.OnTriggerEnter2D -= OnHitLever;
        On.HutongGames.PlayMaker.Actions.SendEventByName.OnEnter -= OnSendEvent;
        WaterEffects.DeregisterHooks();

        Clear();
    }

    /// <summary>
    /// Forget the objects of the previous room.
    /// </summary>
    public void Clear() {
        _objects.Clear();
        _keys.Clear();
        _done.Clear();
        _hitTimes.Clear();
    }

    /// <summary>
    /// Forget the objects that are not in the given room. When a room is loaded again while the player is in it (dying
    /// and coming back at a bench in the same room, for example), its new objects have the same keys as the old ones and
    /// were already found when it loaded, so a key is only forgotten if it still belongs to the old object.
    /// </summary>
    public void ForgetOtherRooms(Scene scene) {
        foreach (var component in _keys.Keys.Where(key => !key || key.gameObject.scene != scene).ToList()) {
            var key = _keys[component];
            if (_objects.TryGetValue(key, out var current) && ReferenceEquals(current, component)) {
                _objects.Remove(key);
            }

            _keys.Remove(component);
        }

        _done.Clear();
        _hitTimes.Clear();
    }

    /// <summary>
    /// Find the objects in a room right after it was loaded, when everything is still at the place where it starts.
    /// </summary>
    public void FindObjects(Scene scene) {
        Add<Breakable>(scene);
        Add<BreakablePoleSimple>(scene);
        Add<DropPlatform>(scene);
        Add<ActivateChildrenOnContact>(scene);
        Add<VinePlatformCut>(scene);
        Add<JellyEgg>(scene);
        Add<InfectedBurstLarge>(scene);
        Add<BridgeLever>(scene);
        Add<HealthCocoon>(scene);

        foreach (var stalactite in Add<StalactiteControl>(scene)) {
            var trigger = stalactite.GetComponentInChildren<TriggerEnterEvent>();
            if (trigger) {
                trigger.OnTriggerEntered += (collision, _) => OnStalactiteFall(stalactite, collision);
            }
        }

        // The other lifts are entities, which the scene host simulates
        var lifts = Add<PlayMakerFSM>(scene, fsm => fsm.FsmName == "Lift Control" && fsm.GetState("Bob") != null);
        foreach (var fsm in lifts) {
            foreach (var state in LiftStates) {
                fsm.InsertMethod(state, 0, () => Send(fsm, state));
            }
        }

        // The game of the player who dream-nails the ghost of a dream warrior turns on the warrior, but only the scene host
        // can do that for everyone. The others would see the ghost go away for that player and no fight
        foreach (var fsm in Add<PlayMakerFSM>(scene, IsWarriorGhost)) {
            if (fsm.GetState(WarriorFightState).Actions.FirstOrDefault() is not InvokeMethod) {
                fsm.InsertMethod(WarriorFightState, 0, () => {
                    if (_areBossesShared()) {
                        Send(fsm, WarriorFightState);
                    }
                });
            }
        }

        foreach (var fsm in Add<PlayMakerFSM>(scene, WaterEffects.IsWater)) {
            // When connecting again in the same room, this was already done
            var states = WaterEffects.GetStates(fsm).ToList();
            if (fsm.GetState(states[0])?.Actions.FirstOrDefault() is InvokeMethod) {
                continue;
            }

            WaterEffects.IgnoreRemoteNails(fsm);
            foreach (var state in states) {
                fsm.InsertMethod(state, 0, () => Send(fsm, state));
            }
        }

        // The cutscenes after a player takes a spell, at the end of which the gates of the room can open (see OnSendEvent)
        Add<PlayMakerFSM>(scene, IsSpellCutscene);
    }

    /// <summary>
    /// Whether the FSM is the one of the ghost of a dream warrior that starts the fight.
    /// </summary>
    private static bool IsWarriorGhost(PlayMakerFSM fsm) =>
        fsm.FsmName == "Conversation Control" && fsm.name.StartsWith("Ghost Warrior NPC") &&
        fsm.GetState(WarriorFightState) != null && fsm.GetState("Start Fight") != null;

    /// <summary>
    /// Whether the FSM plays the cutscene after the player takes a spell or another ability, such as Desolate Dive.
    /// </summary>
    private static bool IsSpellCutscene(PlayMakerFSM fsm) =>
        fsm.gameObject.name.StartsWith("Knight Get ") && fsm.FsmStates.Any(state => state.Name == RegainControlState);

    /// <summary>
    /// Get the key of an object in the room, which is the same for all players.
    /// </summary>
    public bool TryGetKey(Component component, out int key) => _keys.TryGetValue(component, out key);

    /// <summary>
    /// Get the object in the room with the given key.
    /// </summary>
    public bool TryGet(int key, out Component component) => _objects.TryGetValue(key, out component) && component;

    /// <summary>
    /// Get a key for an object that is the same for all players, from where it is in the room.
    /// </summary>
    public static int GetKey(Component component) {
        var transform = component.transform;
        var position = transform.position;
        var text = string.Format(
            CultureInfo.InvariantCulture,
            "{0}|{1}|{2:F1}|{3:F1}",
            component.gameObject.scene.name,
            component.GetType().Name,
            position.x,
            position.y
        );

        for (var current = transform; current; current = current.parent) {
            text += "|" + current.name;
        }

        return GetHash(text);
    }

    /// <summary>
    /// Get a hash of a text that is the same on every PC.
    /// </summary>
    public static int GetHash(string text) {
        var hash = 2166136261u;
        foreach (var character in text) {
            hash = unchecked((hash ^ character) * 16777619u);
        }

        return unchecked((int) hash);
    }

    /// <summary>
    /// Add all objects of a type in the room.
    /// </summary>
    /// <returns>The objects that were added.</returns>
    private List<T> Add<T>(Scene scene, Func<T, bool> filter = null) where T : Component {
        var added = new List<T>();

        foreach (var component in Object.FindObjectsOfType<T>(true)) {
            if (component.gameObject.scene != scene || _keys.ContainsKey(component) ||
                filter != null && !filter.Invoke(component)) {
                continue;
            }

            var key = GetKey(component);
            _objects[key] = component;
            _keys[component] = key;
            added.Add(component);
        }

        return added;
    }

    /// <summary>
    /// Tell the other players that something was set off here.
    /// </summary>
    private void Send(Component component, string text = "", params float[] values) {
        if (!_isApplying && _keys.TryGetValue(component, out var key)) {
            _send.Invoke(new RoomEvent { Type = RoomEventType.Object, Key = key, Text = text, Values = values });
        }
    }

    /// <summary>
    /// Set off the object that another player set off.
    /// </summary>
    public void Apply(RoomEvent roomEvent) {
        if (!TryGet(roomEvent.Key, out var component)) {
            return;
        }

        // Each player takes the spell in their own game, so its cutscene does not play here, which is why its object
        // can be inactive: only the gates of the room open, as they did in the game of the player who took it. Those of
        // the scene host's game are the ones that count for everyone.
        var opensGates = component is PlayMakerFSM && roomEvent.Text == GatesOpenEvent && _areBossesShared();
        if (!opensGates && !component.gameObject.activeInHierarchy) {
            return;
        }

        _isApplying = true;
        try {
            if (opensGates) {
                PlayMakerFSM.BroadcastEvent(GatesOpenEvent);
            } else if (component is PlayMakerFSM fsm && WaterEffects.IsWater(fsm)) {
                var player = _getPlayerObject.Invoke(roomEvent.PlayerId);
                if (player) {
                    WaterEffects.Play(fsm, roomEvent.Text, player);
                }
            } else {
                SetOff(component, roomEvent.Values, roomEvent.Text);
            }
        } catch (Exception e) {
            Logger.Error($"Could not set off {component.name}:\n{e}");
        } finally {
            _isApplying = false;
        }
    }

    /// <summary>
    /// Set off an object, unless that already happened here.
    /// </summary>
    private void SetOff(Component component, float[] values, string text) {
        switch (component) {
            case Breakable breakable:
                if (!Get<bool>(breakable, "isBroken") && values.Length == 3) {
                    breakable.Break(values[0], values[1], values[2]);
                }

                break;
            case BreakablePoleSimple pole:
                if (!Get<bool>(pole, "activated") && values.Length == 1) {
                    HitWithNail(pole, values[0]);
                }

                break;
            case StalactiteControl stalactite:
                if (values.Length == 1) {
                    if (!WasHitJustNow(stalactite)) {
                        HitWithNail(stalactite, values[0]);
                    }
                } else if (!_done.Contains(stalactite)) {
                    _done.Add(stalactite);

                    var trigger = stalactite.GetComponentInChildren<TriggerEnterEvent>();
                    stalactite.StartCoroutine((IEnumerator) Call(stalactite, "Fall", stalactite.fallDelay));

                    // It can only fall once
                    if (trigger) {
                        trigger.gameObject.SetActive(false);
                    }
                }

                break;
            case DropPlatform platform:
                if (Get<Coroutine>(platform, "flipRoutine") == null) {
                    Set(platform, "flipRoutine", platform.StartCoroutine((IEnumerator) Call(platform, "Flip")));
                }

                break;
            case ActivateChildrenOnContact activate:
                if (!_done.Contains(activate)) {
                    Call(activate, "OnTriggerEnter2D", [null]);
                }

                break;
            case VinePlatformCut vine:
                if (!Get<bool>(vine, "activated")) {
                    vine.Cut();
                }

                break;
            case JellyEgg egg:
                if (Get<CircleCollider2D>(egg, "circleCollider").enabled) {
                    Call(egg, "Burst");
                }

                break;
            case InfectedBurstLarge infection:
                if (infection.circleCollider.enabled) {
                    HitWithNail(infection, 0f);
                }

                break;
            case BridgeLever lever:
                if (!Get<bool>(lever, "activated")) {
                    Set(lever, "activated", true);
                    lever.StartCoroutine((IEnumerator) Call(lever, "OpenBridge"));
                }

                break;
            case PlayMakerFSM fsm:
                if (fsm.ActiveStateName != text && LiftStates.Contains(text)) {
                    fsm.SetState(text);
                } else if (text == WarriorFightState && _areBossesShared() && IsWarriorGhost(fsm) &&
                           WarriorWaitStates.Contains(fsm.ActiveStateName)) {
                    // Another player woke the dream warrior: the scene host turns it on, the ghost goes away for everyone
                    fsm.SetState(text);
                }

                break;
        }
    }

    /// <summary>
    /// Cut the vine of a platform, because another player did.
    /// </summary>
    /// <returns>Whether the platform falls.</returns>
    public static bool CutVine(VinePlatform platform) {
        var vine = platform.GetComponentInChildren<VinePlatformCut>();
        if (!vine || !vine.gameObject.activeInHierarchy) {
            return false;
        }

        if (!Get<bool>(vine, "activated")) {
            vine.Cut();
        }

        return true;
    }

    private void OnBreak(On.Breakable.orig_Break orig, Breakable self, float min, float max, float multiplier) {
        var wasBroken = Get<bool>(self, "isBroken");

        orig(self, min, max, multiplier);

        if (!wasBroken) {
            Send(self, "", min, max, multiplier);
        }
    }

    private void OnHitPole(
        On.BreakablePoleSimple.orig_OnTriggerEnter2D orig,
        BreakablePoleSimple self,
        Collider2D collision
    ) {
        var wasActivated = Get<bool>(self, "activated");

        orig(self, collision);

        if (!wasActivated && Get<bool>(self, "activated")) {
            Send(self, "", GetDirection(collision));
        }
    }

    private void OnStalactiteFall(StalactiteControl stalactite, Collider2D collision) {
        // The same conditions as the game uses: it only falls if there is no ground between it and the player
        if (collision.CompareTag("Player") &&
            !Physics2D.Linecast(stalactite.transform.position, collision.transform.position, 1 << 8).collider &&
            _done.Add(stalactite)) {
            Send(stalactite);
        }
    }

    private void OnHitStalactite(
        On.StalactiteControl.orig_OnTriggerEnter2D orig,
        StalactiteControl self,
        Collider2D collision
    ) {
        orig(self, collision);

        if (!collision.CompareTag("Nail Attack")) {
            return;
        }

        _done.Add(self);

        if (!WasHitJustNow(self) && !collision.GetComponentInParent<RemoteNail>()) {
            Send(self, "", GetDirection(collision));
        }
    }

    private void OnTouchPlatform(
        On.DropPlatform.orig_OnCollisionEnter2D orig,
        DropPlatform self,
        Collision2D collision
    ) {
        var wasStill = Get<Coroutine>(self, "flipRoutine") == null;

        orig(self, collision);

        if (wasStill && Get<Coroutine>(self, "flipRoutine") != null) {
            Send(self);
        }
    }

    private void OnActivateChildren(
        On.ActivateChildrenOnContact.orig_OnTriggerEnter2D orig,
        ActivateChildrenOnContact self,
        Collider2D collision
    ) {
        orig(self, collision);

        if (_done.Add(self)) {
            Send(self);
        }
    }

    private void OnCutVine(On.VinePlatformCut.orig_Cut orig, VinePlatformCut self) {
        orig(self);
        Send(self);
    }

    private void OnBurstEgg(On.JellyEgg.orig_Burst orig, JellyEgg self) {
        orig(self);
        Send(self);
    }

    private void OnBurstInfection(
        On.InfectedBurstLarge.orig_OnTriggerEnter2D orig,
        InfectedBurstLarge self,
        Collider2D collision
    ) {
        var wasWhole = self.circleCollider.enabled;

        orig(self, collision);

        if (wasWhole && !self.circleCollider.enabled) {
            Send(self);
        }
    }

    /// <summary>
    /// When the cutscene after the local player took a spell tells the gates of the room to open, like the one of Desolate
    /// Dive in Soul Master's room (Ruins1_24) does, tell the other players. The gates there are those of the scene host's
    /// game, which the others only follow, so if the player who took it is not the scene host, the gates would otherwise
    /// stay closed for everyone, that player too, until the scene host took the spell as well.
    /// </summary>
    private void OnSendEvent(
        On.HutongGames.PlayMaker.Actions.SendEventByName.orig_OnEnter orig,
        HutongGames.PlayMaker.Actions.SendEventByName self
    ) {
        orig(self);

        if (self.sendEvent?.Value == GatesOpenEvent && _areBossesShared() &&
            self.eventTarget?.target == HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll &&
            self.State?.Name == RegainControlState &&
            self.Fsm?.FsmComponent is { } fsm) {
            Send(fsm, GatesOpenEvent);
        }
    }

    private void OnHitLever(On.BridgeLever.orig_OnTriggerEnter2D orig, BridgeLever self, Collider2D collision) {
        var wasActivated = Get<bool>(self, "activated");

        orig(self, collision);

        if (!wasActivated && Get<bool>(self, "activated")) {
            Send(self);
        }
    }

    /// <summary>
    /// Whether an object was already hit a moment ago, because the nail of the other player also hits it here. Remembers the
    /// hit if not.
    /// </summary>
    private bool WasHitJustNow(Component component) {
        if (_hitTimes.TryGetValue(component, out var time) && Time.time - time < 0.4f) {
            return true;
        }

        _hitTimes[component] = Time.time;
        return false;
    }

    /// <summary>
    /// Get the direction of an attack in degrees.
    /// </summary>
    private static float GetDirection(Component attack) {
        var fsm = attack.gameObject.LocateMyFSM("damages_enemy");
        return fsm ? fsm.FsmVariables.GetFsmFloat("direction").Value : 0f;
    }

    /// <summary>
    /// Let an object react to a hit with the nail from the given direction.
    /// </summary>
    private static void HitWithNail(Component component, float direction) {
        var slash = GetSlash();
        var fsm = slash ? slash.gameObject.LocateMyFSM("damages_enemy") : null;
        if (!fsm) {
            return;
        }

        var directionVariable = fsm.FsmVariables.GetFsmFloat("direction");
        var oldDirection = directionVariable.Value;
        directionVariable.Value = direction;

        try {
            Call(component, "OnTriggerEnter2D", slash);
        } finally {
            directionVariable.Value = oldDirection;
        }
    }

    /// <summary>
    /// Get the collider of the nail of the local player, which the game uses to see what kind of hit something is.
    /// </summary>
    internal static Collider2D GetSlash() {
        var hero = HeroController.instance;
        var slash = hero ? hero.transform.Find("Attacks/Slash") : null;
        return slash ? slash.GetComponent<Collider2D>() : null;
    }

    /// <summary>
    /// Call a private method of a component of the game.
    /// </summary>
    internal static object Call(Component component, string name, params object[] arguments) =>
        component.GetType().GetMethod(name, Flags)!.Invoke(component, arguments);

    /// <summary>
    /// Get a private field of a component of the game.
    /// </summary>
    internal static T Get<T>(Component component, string name) =>
        (T) component.GetType().GetField(name, Flags)!.GetValue(component);

    /// <summary>
    /// Set a private field of a component of the game.
    /// </summary>
    internal static void Set(Component component, string name, object value) =>
        component.GetType().GetField(name, Flags)!.SetValue(component, value);
}
