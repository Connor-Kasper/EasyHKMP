// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using UnityEngine;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Notes the events that the game sends to enemies while the mod holds them back, because it does not know yet who
/// simulates the room. Some rooms start a boss with a single event when they are entered, such as Uumuu in Godhome,
/// which is woken by a "BATTLE START" of the room. The boss would otherwise never come out.
/// </summary>
internal static class MissedEvents {
    /// <summary>
    /// The entities that are held back, by their own object.
    /// </summary>
    private static readonly Dictionary<GameObject, Entity> Waiting = new();

    /// <summary>
    /// The event that wakes an enemy for a fight.
    /// </summary>
    public const string WakeEvent = "WAKE";

    /// <summary>
    /// The entities that another player simulates, by their own object. What controls a fight also runs in our game, so it
    /// wakes the enemies here as well, but then the object is turned off and does not notice.
    /// </summary>
    private static readonly Dictionary<GameObject, Entity> Sleeping = new();

    /// <summary>
    /// Whether the hooks are registered.
    /// </summary>
    private static bool _isHooked;

    /// <summary>
    /// Whether the events that are sent now come from the mod, which runs the first states of the FSMs of a copy, and
    /// not from the game. The copy of the corpse of Dung Defender sends "DUNG DEFENDER DEFEAT" to the whole room this
    /// way. Noted, it was given to the trail of dirt of the boss later, which then turned itself off for the whole fight.
    /// </summary>
    public static bool IsIgnoring;

    /// <summary>
    /// Start noting the events that the given entity misses.
    /// </summary>
    public static void Add(Entity entity) {
        var host = entity.Object.Host;
        if (!host) {
            return;
        }

        // The hooks stay until the entities are cleared, because adding and removing hooks takes long, and this is done
        // for every spawned projectile
        if (!_isHooked) {
            _isHooked = true;
            On.HutongGames.PlayMaker.Fsm.BroadcastEvent_FsmEvent_bool += OnBroadcast;
            On.PlayMakerFSM.BroadcastEvent_FsmEvent += OnStaticBroadcast;
            On.HutongGames.PlayMaker.Fsm.BroadcastEventToGameObject_GameObject_FsmEvent_FsmEventData_bool_bool +=
                OnBroadcastToObject;
            On.HutongGames.PlayMaker.Fsm.SendEventToFsmOnGameObject_GameObject_string_FsmEvent += OnSendToObject;
            On.HutongGames.PlayMaker.Fsm.ProcessEvent += OnProcessEvent;
        }

        Waiting[host] = entity;
    }

    /// <summary>
    /// Stop noting events for the given entity, because it is known who simulates it.
    /// </summary>
    public static void Remove(Entity entity) {
        var host = entity.Object.Host;
        if ((object) host != null && Waiting.TryGetValue(host, out var waiting) && waiting == entity) {
            Waiting.Remove(host);
        }
    }

    /// <summary>
    /// Note from now on whether the given entity is woken here, because another player simulates it.
    /// </summary>
    public static void AddSleeping(Entity entity) {
        if (entity.Object.Host) {
            Sleeping[entity.Object.Host] = entity;
        }
    }

    /// <summary>
    /// Forget all entities and remove the hooks, because the entities of the scene are cleared.
    /// </summary>
    public static void Clear() {
        Waiting.Clear();
        Sleeping.Clear();
        if (!_isHooked) {
            return;
        }

        _isHooked = false;
        On.HutongGames.PlayMaker.Fsm.BroadcastEvent_FsmEvent_bool -= OnBroadcast;
        On.PlayMakerFSM.BroadcastEvent_FsmEvent -= OnStaticBroadcast;
        On.HutongGames.PlayMaker.Fsm.BroadcastEventToGameObject_GameObject_FsmEvent_FsmEventData_bool_bool -=
            OnBroadcastToObject;
        On.HutongGames.PlayMaker.Fsm.SendEventToFsmOnGameObject_GameObject_string_FsmEvent -= OnSendToObject;
        On.HutongGames.PlayMaker.Fsm.ProcessEvent -= OnProcessEvent;
    }

    private static void OnBroadcast(
        On.HutongGames.PlayMaker.Fsm.orig_BroadcastEvent_FsmEvent_bool orig,
        HutongGames.PlayMaker.Fsm self,
        FsmEvent fsmEvent,
        bool excludeSelf
    ) {
        NoteForAll(fsmEvent, _ => true);
        orig(self, fsmEvent, excludeSelf);
    }

    /// <summary>
    /// The same as <see cref="OnBroadcast"/>, from code of the game.
    /// </summary>
    private static void OnStaticBroadcast(On.PlayMakerFSM.orig_BroadcastEvent_FsmEvent orig, FsmEvent fsmEvent) {
        NoteForAll(fsmEvent, _ => true);
        orig(fsmEvent);
    }

    /// <summary>
    /// An event to the FSMs of an object, and maybe of its children, which only reaches them if they are active.
    /// </summary>
    private static void OnBroadcastToObject(
        On.HutongGames.PlayMaker.Fsm.orig_BroadcastEventToGameObject_GameObject_FsmEvent_FsmEventData_bool_bool orig,
        HutongGames.PlayMaker.Fsm self,
        GameObject go,
        FsmEvent fsmEvent,
        FsmEventData eventData,
        bool sendToChildren,
        bool excludeSelf
    ) {
        if (Sleeping.Count > 0 && !IsIgnoring && go && fsmEvent?.Name == WakeEvent && Sleeping.TryGetValue(go, out var entity)) {
            entity.NoteWake();
        }

        if (Waiting.Count > 0 && go) {
            NoteForAll(fsmEvent, host => host == go || sendToChildren && host.transform.IsChildOf(go.transform));
        }

        orig(self, go, fsmEvent, eventData, sendToChildren, excludeSelf);
    }

    /// <summary>
    /// An event to one FSM of an object, which only reaches it if the object is active.
    /// </summary>
    private static void OnSendToObject(
        On.HutongGames.PlayMaker.Fsm.orig_SendEventToFsmOnGameObject_GameObject_string_FsmEvent orig,
        HutongGames.PlayMaker.Fsm self,
        GameObject go,
        string fsmName,
        FsmEvent fsmEvent
    ) {
        if (Waiting.Count > 0 && !IsIgnoring && go && Waiting.TryGetValue(go, out var entity)) {
            entity.NoteMissedEvent(fsmEvent, fsmName);
        }

        orig(self, go, fsmName, fsmEvent);
    }

    /// <summary>
    /// An event sent straight to an FSM, which ignores it if it has not started.
    /// </summary>
    private static void OnProcessEvent(
        On.HutongGames.PlayMaker.Fsm.orig_ProcessEvent orig,
        HutongGames.PlayMaker.Fsm self,
        FsmEvent fsmEvent,
        FsmEventData eventData
    ) {
        if (Waiting.Count > 0 && !IsIgnoring && !self.Active && self.GameObject && Waiting.TryGetValue(self.GameObject, out var entity)) {
            entity.NoteMissedEvent(fsmEvent, self.Name);
        }

        orig(self, fsmEvent, eventData);
    }

    /// <summary>
    /// Note the event for the waiting entities whose objects match.
    /// </summary>
    private static void NoteForAll(FsmEvent fsmEvent, System.Func<GameObject, bool> matches) {
        if (Waiting.Count == 0 || IsIgnoring || FsmEvent.IsNullOrEmpty(fsmEvent)) {
            return;
        }

        foreach (var pair in Waiting.ToList()) {
            if (pair.Key && matches(pair.Key)) {
                pair.Value.NoteMissedEvent(fsmEvent, null);
            }
        }
    }
}
