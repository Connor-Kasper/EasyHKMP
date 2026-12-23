// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System.Linq;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.Audio;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity.Component;

/// <inheritdoc />
/// This component manages the music that plays for boss fights.
/// The music cues and audio snapshots are sent by their names, and the snapshots also by the name of their audio mixer,
/// because several mixers have snapshots with the same name, such as "Normal" or "Off".
internal class MusicComponent : EntityComponent {
    /// <summary>
    /// The singleton instance of MusicComponent to ensure we only have one MusicComponent responsible for
    /// synchronising music in a scene.
    /// </summary>
    private static MusicComponent _instance;

    /// <summary>
    /// The name of the last played music cue, so we don't restart them unnecessarily.
    /// </summary>
    private string _lastMusicCue = "";
    /// <summary>
    /// The mixer and name of the last played audio snapshot, so we don't restart them unnecessarily.
    /// </summary>
    private string _lastSnapshot = "";

    /// <summary>
    /// Try to create a new instance of MusicComponent if it doesn't exist yet. This will prevent the creation of
    /// more instances by keeping track of a singleton instance.
    /// </summary>
    /// <param name="netClient">The NetClient instance for networking data.</param>
    /// <param name="entityId">The entity ID that this component is attached to.</param>
    /// <param name="gameObject">The host-client pair of game objects of the entity.</param>
    /// <param name="musicComponent">The created instance of MusicComponent if successful, otherwise null.</param>
    /// <returns>True if a new component could be created, false if a component already existed.</returns>
    public static bool CreateInstance(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject,
        out MusicComponent musicComponent
    ) {
        if (_instance == null) {
            _instance = new MusicComponent(netClient, entityId, gameObject);
            musicComponent = _instance;
            return true;
        }

        musicComponent = null;
        return false;
    }

    /// <summary>
    /// Register hooks for music-related operations. The music is found by name, so nothing is needed.
    /// </summary>
    public static void RegisterHooks() {
    }

    /// <summary>
    /// Deregister hooks for music-related operations.
    /// </summary>
    public static void DeregisterHooks() {
    }

    /// <summary>
    /// Clear the current singleton instance of the component.
    /// </summary>
    public static void ClearInstance() {
        _instance = null;
    }

    private MusicComponent(
        NetClient netClient,
        ushort entityId,
        HostClientPair<GameObject> gameObject
    ) : base(netClient, entityId, gameObject) {
        CustomHooks.ApplyMusicCueFromFsmAction += OnApplyMusicCue;
        CustomHooks.TransitionToAudioSnapshotFromFsmAction += OnTransitionToAudioSnapshot;
    }

    /// <summary>
    /// The name by which an audio snapshot is sent: the name of its mixer and its own name.
    /// </summary>
    private static string SnapshotName(AudioMixerSnapshot snapshot) {
        var mixer = snapshot.audioMixer;
        return (mixer == null ? "" : mixer.name) + "/" + snapshot.name;
    }

    /// <summary>
    /// Hook that is called when the AudioManager.ApplyMusicCue is called from an ApplyMusicCue FSM action.
    /// Used to network the starting of a music cue for the scene host.
    /// </summary>
    /// <param name="action">The ApplyMusicCue FSM action responsible for the call.</param>
    private void OnApplyMusicCue(ApplyMusicCue action) {
        Logger.Debug($"OnApplyMusicCue: {action.Fsm.GameObject.gameObject.name}, {action.Fsm.Name}");

        if (IsControlled) {
            return;
        }
        
        var musicCue = action.musicCue.Value as MusicCue;
        if (musicCue == null) {
            return;
        }

        _lastMusicCue = musicCue.name;
        Send();
    }
    
    /// <summary>
    /// Hook that is called when the AudioMixerSnapshot.TransitionTo is called from an TransitionToAudioSnapshot FSM
    /// action. Used to network the starting of a audio snapshot for the scene host.
    /// </summary>
    /// <param name="action">The TransitionToAudioSnapshot FSM action responsible for the call.</param>
    private void OnTransitionToAudioSnapshot(TransitionToAudioSnapshot action) {
        Logger.Debug($"OnTransitionToAudioSnapshot: {action.Fsm.GameObject.gameObject.name}, {action.Fsm.Name}");

        if (action.Fsm.Name.Equals("Door Control")) {
            Logger.Debug("  Was door control, allowing");
            return;
        }

        if (IsControlled) {
            return;
        }
        
        var snapshot = action.snapshot.Value as AudioMixerSnapshot;
        if (snapshot == null) {
            return;
        }

        _lastSnapshot = SnapshotName(snapshot);
        Send();
    }

    /// <summary>
    /// Send the last music cue and audio snapshot, so that the server also has both for players that enter later.
    /// </summary>
    private void Send() {
        Logger.Debug($"  Sending music: {_lastMusicCue}, {_lastSnapshot}");

        var networkData = new EntityNetworkData {
            Type = EntityComponentType.Music
        };
        networkData.Packet.Write(_lastMusicCue);
        networkData.Packet.Write(_lastSnapshot);

        SendData(networkData);
    }

    /// <inheritdoc />
    public override void InitializeHost() {
    }

    /// <inheritdoc />
    public override void Update(EntityNetworkData data, bool alreadyInSceneUpdate) {
        Logger.Debug("Update MusicComponent");
        
        if (!IsControlled) {
            Logger.Debug("  Not controlled, skipping");
            return;
        }

        var musicCueName = data.Packet.ReadString();
        var snapshotName = data.Packet.ReadString();
        
        Logger.Debug($"Applying entity network data for music component: {musicCueName}, {snapshotName}");

        if (musicCueName.Length > 0 && musicCueName != _lastMusicCue) {
            // The cue is loaded with the room, also when the FSM that plays it was never enabled here
            var musicCue = Resources.FindObjectsOfTypeAll<MusicCue>().FirstOrDefault(cue => cue.name == musicCueName);
            if (musicCue == null) {
                Logger.Debug($"  Could not find music cue: {musicCueName}");
            } else {
                global::GameManager.instance.AudioManager.ApplyMusicCue(musicCue, 0f, 0f, false);
                _lastMusicCue = musicCueName;
            }
        }

        if (snapshotName.Length > 0 && snapshotName != _lastSnapshot) {
            var snapshot = Resources.FindObjectsOfTypeAll<AudioMixerSnapshot>()
                .FirstOrDefault(s => SnapshotName(s) == snapshotName);
            if (snapshot == null) {
                Logger.Debug($"  Could not find audio snapshot: {snapshotName}");
            } else {
                snapshot.TransitionTo(0f);
                _lastSnapshot = snapshotName;
            }
        }
    }

    /// <inheritdoc />
    public override void Destroy() {
        CustomHooks.ApplyMusicCueFromFsmAction -= OnApplyMusicCue;
        CustomHooks.TransitionToAudioSnapshotFromFsmAction -= OnTransitionToAudioSnapshot;
    }
}
