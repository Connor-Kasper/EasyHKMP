// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Hkmp.Game.Settings;
using Hkmp.Game.SkinSharing;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Tells the server which skin the player chose, gives it the files if someone needs them, and gets the skins of others.
/// Without a server, the player just wears the skin that they chose.
/// </summary>
internal class SkinClient {
    /// <summary>
    /// The time in milliseconds between messages to the server while a skin is being received.
    /// </summary>
    private const int RequestInterval = 250;

    /// <summary>
    /// The same time for when nothing arrived for <see cref="StuckTime"/>.
    /// </summary>
    private const int StuckInterval = 2000;

    /// <summary>
    /// The time in milliseconds without a new piece after which another skin goes first.
    /// </summary>
    private const int StuckTime = 5000;

    /// <summary>
    /// The time in milliseconds after which the files of the own skin are no longer kept in memory.
    /// </summary>
    private const int KeepTime = 30000;

    /// <summary>
    /// How often a skin is received if it turns out to be damaged.
    /// </summary>
    private const int MaxAttempts = 2;

    /// <summary>
    /// The net client instance.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The skin manager instance.
    /// </summary>
    private readonly SkinManager _skinManager;

    /// <summary>
    /// The mod settings, which store the chosen skin.
    /// </summary>
    private readonly ModSettings _modSettings;

    /// <summary>
    /// Function to get whether the server allows skins.
    /// </summary>
    private readonly Func<bool> _areSkinsAllowed;

    /// <summary>
    /// Function to get the hashes of the skins of the other players.
    /// </summary>
    private readonly Func<IEnumerable<string>> _getUsedHashes;

    /// <summary>
    /// The skins that are being received. Only the first one is asked for.
    /// </summary>
    private readonly List<SkinDownload> _downloads = [];

    /// <summary>
    /// How often each skin was received with damage, by the hash.
    /// </summary>
    private readonly Dictionary<string, int> _attempts = new();

    /// <summary>
    /// The pieces of the own skin that the server asked for. This is also the lock for itself and for
    /// <see cref="_ownPackage"/>, because pieces are sent on another thread.
    /// </summary>
    private readonly SkinUpload _upload = new();

    /// <summary>
    /// Limits how much is sent.
    /// </summary>
    private readonly SkinBudget _budget = new();

    /// <summary>
    /// Measures the time for requests.
    /// </summary>
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    /// <summary>
    /// The files of the own skin, or null if nobody needs them.
    /// </summary>
    private SkinPackage _ownPackage;

    /// <summary>
    /// The hash of the skin that was read for <see cref="_ownPackage"/>, or null.
    /// </summary>
    private string _readHash;

    /// <summary>
    /// The ID of the own skin that the server knows.
    /// </summary>
    private byte _knownId;

    /// <summary>
    /// The hash of the own skin that the server knows.
    /// </summary>
    private string _knownHash;

    /// <summary>
    /// When to use a newly chosen skin, or null if there is none.
    /// </summary>
    private long? _useTime;

    /// <summary>
    /// When the server was last asked for pieces.
    /// </summary>
    private long _lastRequestTime;

    /// <summary>
    /// When the last piece arrived.
    /// </summary>
    private long _lastChunkTime;

    /// <summary>
    /// When the server last asked for pieces.
    /// </summary>
    private long _lastUploadTime;

    /// <summary>
    /// The skin that the player chose, or null for the default skin.
    /// </summary>
    public InstalledSkin ChosenSkin => _skinManager.Skins.FirstOrDefault(skin => skin.Name == _modSettings.Skin);

    /// <summary>
    /// Whether the player is in a multiplayer game with skins.
    /// </summary>
    private bool IsActive => _netClient.IsConnected && _areSkinsAllowed.Invoke();

    public SkinClient(
        NetClient netClient,
        SkinManager skinManager,
        ModSettings modSettings,
        Func<bool> areSkinsAllowed,
        Func<IEnumerable<string>> getUsedHashes
    ) {
        _netClient = netClient;
        _skinManager = skinManager;
        _modSettings = modSettings;
        _areSkinsAllowed = areSkinsAllowed;
        _getUsedHashes = getUsedHashes;
    }

    /// <summary>
    /// Initialize the skin client by registering its callback methods.
    /// </summary>
    public void Initialize() {
        _skinManager.MissingEvent += OnMissing;
        _skinManager.HashedEvent += SendHash;
        _skinManager.ReloadedEvent += UseChosenSkin;
        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;

        UseChosenSkin();
    }

    /// <summary>
    /// Choose a skin, which is used in every game from now on.
    /// </summary>
    /// <param name="skin">The skin, or null for the default skin.</param>
    /// <param name="delay">The time in milliseconds after which the others see it, unless another one is chosen.</param>
    public void Choose(InstalledSkin skin, int delay = 0) {
        _modSettings.Skin = skin?.Name;
        if (skin != null && delay == 0 && IsActive) {
            _skinManager.Preload(skin.Files);
        }

        _useTime = _stopwatch.ElapsedMilliseconds + delay;
    }

    /// <summary>
    /// Let the player wear the skin that they chose. In a multiplayer game, the server is told about it if it has another
    /// one, and then decides about it.
    /// </summary>
    public void UseChosenSkin() {
        var skin = ChosenSkin;
        var id = skin?.Id ?? 0;

        if (!IsActive) {
            _skinManager.UpdateLocalPlayerSkin(_netClient.IsConnected ? (byte) 0 : id);
            return;
        }

        // If the hash is not known yet, it is sent later
        if (id != _knownId || skin?.Hash != null && skin.Hash != _knownHash) {
            _netClient.UpdateManager.AddPlayerSettingUpdate(skinId: id, skinHash: skin?.Hash);
        }
    }

    /// <summary>
    /// Forget everything about the current game. Called when the player left it or skins are no longer allowed.
    /// </summary>
    public void Clear() {
        _downloads.Clear();
        _attempts.Clear();
        _knownId = 0;
        _knownHash = null;
        ForgetOwnPackage();
    }

    /// <summary>
    /// Callback method for when the server changed the skin of the player. That is not always the one that they chose, for
    /// example because of a command or an addon.
    /// </summary>
    public void OnOwnSkinUpdate(byte skinId, string skinHash) {
        _knownId = skinId;
        _knownHash = skinHash;
        SendHash();
    }

    /// <summary>
    /// Tell the server the hash of the skin that the player wears, if it has another one.
    /// </summary>
    private void SendHash() {
        var hash = _skinManager.LocalSkin?.Hash;
        if (IsActive && _knownId != 0 && hash != _knownHash) {
            _netClient.UpdateManager.AddPlayerSettingUpdate(skinId: _knownId, skinHash: hash);
        }
    }

    /// <summary>
    /// Callback method for when a skin is needed that is not on this computer.
    /// </summary>
    private void OnMissing(string hash) {
        if (!IsActive || _downloads.Any(download => download.Hash == hash) ||
            _attempts.TryGetValue(hash, out var attempts) && attempts >= MaxAttempts) {
            return;
        }

        Logger.Info($"Asking the server for a skin: {hash}");
        _downloads.Add(new SkinDownload(hash));
    }

    /// <summary>
    /// Callback method for when another player left or changed their skin.
    /// </summary>
    public void OnOthersChanged() {
        var usedHashes = _getUsedHashes.Invoke().ToList();
        _downloads.RemoveAll(download => !usedHashes.Contains(download.Hash));
    }

    /// <summary>
    /// Callback method for when a piece of a skin arrives.
    /// </summary>
    public void OnChunk(SkinChunk chunk) {
        var download = _downloads.FirstOrDefault(other => other.Tag == chunk.Tag);
        if (!IsActive || download == null || !download.Add(chunk)) {
            return;
        }

        _lastChunkTime = _stopwatch.ElapsedMilliseconds;
        if (!download.IsComplete) {
            return;
        }

        _downloads.Remove(download);
        Task.Run(() => {
            var package = SkinPackage.Read(download.Data, download.Hash, out var problem);
            var files = package == null ? null : SkinCache.Store(package);
            ThreadUtil.RunActionOnMainThread(() => OnComplete(download, files, problem ?? "it can't be stored"));
        });
    }

    /// <summary>
    /// Callback method for when a whole skin arrived and was checked.
    /// </summary>
    /// <param name="download">The received skin.</param>
    /// <param name="files">The stored files, or null if the skin can't be used.</param>
    /// <param name="problem">Why it can't be used, in that case.</param>
    private void OnComplete(SkinDownload download, SkinFiles files, string problem) {
        if (files != null) {
            Logger.Info($"Received a skin of {download.Data.Length} bytes: {download.Hash}");
            _skinManager.OnReceived(download.Hash, files);
            return;
        }

        Logger.Warn($"Can't use a received skin because {problem}: {download.Hash}");

        _attempts.TryGetValue(download.Hash, out var attempts);
        _attempts[download.Hash] = attempts + 1;
        if (_getUsedHashes.Invoke().Contains(download.Hash)) {
            OnMissing(download.Hash);
        }
    }

    /// <summary>
    /// Callback method for when the server needs pieces of the own skin.
    /// </summary>
    public void OnRequest(SkinRequest request) {
        var skin = _skinManager.LocalSkin;
        if (!IsActive || request.Hash == null || skin?.Hash != request.Hash) {
            return;
        }

        _lastUploadTime = _stopwatch.ElapsedMilliseconds;
        _netClient.UpdateManager.SkinChunkSource = TakeChunks;

        lock (_upload) {
            _upload.Add(request);
        }

        if (_readHash == request.Hash) {
            return;
        }

        _readHash = request.Hash;
        Task.Run(() => {
            var package = SkinManager.ReadPackage(skin.Files, out _);
            if (package?.Hash != request.Hash) {
                Logger.Warn($"The files of skin '{skin.Name}' are different now, so they can't be sent");
                return;
            }

            lock (_upload) {
                _ownPackage = package;
            }
        });
    }

    /// <summary>
    /// Get pieces of the own skin for the next message to the server.
    /// </summary>
    /// <param name="count">How many pieces fit in the message.</param>
    private List<SkinChunk> TakeChunks(int count) {
        lock (_upload) {
            if (_ownPackage == null || _upload.Hash != _ownPackage.Hash) {
                return [];
            }

            var tag = SkinHash.GetTag(_ownPackage.Hash);
            var chunks = _upload.Take(
                _budget.GetAvailable(count),
                index => SkinDownload.GetChunk(_ownPackage.Data, tag, index)
            );
            _budget.Use(chunks.Count);
            return chunks;
        }
    }

    /// <summary>
    /// Free the memory of the files of the own skin.
    /// </summary>
    private void ForgetOwnPackage() {
        _readHash = null;
        lock (_upload) {
            _ownPackage = null;
        }
    }

    /// <summary>
    /// Callback method for each Unity update tick, which sends what is due.
    /// </summary>
    private void OnUpdate() {
        var time = _stopwatch.ElapsedMilliseconds;

        if (time >= _useTime) {
            _useTime = null;
            UseChosenSkin();
        }

        if (_readHash != null && time - _lastUploadTime > KeepTime) {
            ForgetOwnPackage();
        }

        if (_downloads.Count == 0 || !IsActive) {
            _lastChunkTime = time;
            return;
        }

        var isStuck = time - _lastChunkTime > StuckTime;
        if (isStuck && _downloads.Count > 1) {
            // Maybe nobody can send this one right now
            var stuckDownload = _downloads[0];
            _downloads.RemoveAt(0);
            _downloads.Add(stuckDownload);
            _lastChunkTime = time;
            isStuck = false;
        }

        var download = _downloads[0];
        var indices = download.GetRequests(time);
        if (indices.Count == 0 && time - _lastRequestTime < (isStuck ? StuckInterval : RequestInterval)) {
            return;
        }

        _lastRequestTime = time;
        _netClient.UpdateManager.AddSkinRequest(new SkinRequest { Hash = download.Hash, Indices = indices });
    }
}
