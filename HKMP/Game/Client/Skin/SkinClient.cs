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
    /// The hashes of the skins and spells that arrived whole and are being checked and stored, so they are not asked for
    /// again meanwhile.
    /// </summary>
    private readonly HashSet<string> _storing = [];

    /// <summary>
    /// How often each skin was received with damage, by the hash.
    /// </summary>
    private readonly Dictionary<string, int> _attempts = new();

    /// <summary>
    /// The pieces of the own skin that the server asked for. This is also the lock for itself, for <see cref="_ownPackage"/>
    /// and for those of the spells, because pieces are sent on another thread.
    /// </summary>
    private readonly SkinUpload _upload = new();

    /// <summary>
    /// The pieces of the spells of the own skin that the server asked for.
    /// </summary>
    private readonly SkinUpload _spellsUpload = new();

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
    /// The spells of the own skin, or null if it has none or nobody needs them.
    /// </summary>
    private SkinSpells _ownSpells;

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
        try {
            _skinManager.MissingEvent += hash => OnMissing(hash, null);
            _skinManager.SpellsMissingEvent += OnMissing;
            _skinManager.HashedEvent += SendHash;
            _skinManager.ReloadedEvent += UseChosenSkin;
            MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;

            UseChosenSkin();
        } catch (Exception e) {
            Logger.Error($"Could not initialize skin sharing:\n{e}");
        }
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
        _storing.Clear();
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
    /// Callback method for when a skin or its spells are needed that are not on this computer.
    /// </summary>
    /// <param name="hash">The hash of what is needed.</param>
    /// <param name="spellsOf">The hash of the skin if its spells are needed, or null.</param>
    private void OnMissing(string hash, string spellsOf) {
        if (!IsActive || _downloads.Any(download => download.Hash == hash) || _storing.Contains(hash) ||
            _attempts.TryGetValue(hash, out var attempts) && attempts >= MaxAttempts) {
            return;
        }

        Logger.Info($"Asking the server for {(spellsOf == null ? "a skin" : "the spells of a skin")}: {hash}");

        // Spells can wait until all skins are here
        var index = spellsOf == null ? _downloads.FindIndex(download => download.SpellsOf != null) : -1;
        _downloads.Insert(index < 0 ? _downloads.Count : index, new SkinDownload(hash, spellsOf));
    }

    /// <summary>
    /// Callback method for when another player left or changed their skin.
    /// </summary>
    public void OnOthersChanged() {
        var usedHashes = _getUsedHashes.Invoke().ToList();
        _downloads.RemoveAll(download => !usedHashes.Contains(download.SpellsOf ?? download.Hash));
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
        _storing.Add(download.Hash);
        if (download.SpellsOf != null) {
            Task.Run(() => {
                var spells = SkinSpells.Read(download.Data, download.Hash, out var problem);
                var paths = spells == null ? null : SkinCache.StoreSpells(download.SpellsOf, spells);
                ThreadUtil.RunActionOnMainThread(() => OnSpellsComplete(download, paths, problem ?? "it can't be stored"));
            });
            return;
        }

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
        _storing.Remove(download.Hash);
        if (files != null) {
            Logger.Info($"Received a skin of {download.Data.Length} bytes: {download.Hash}");
            _skinManager.OnReceived(download.Hash, files);
            return;
        }

        OnBad(download, problem);
    }

    /// <summary>
    /// Callback method for when all spells of a skin arrived and were checked.
    /// </summary>
    /// <param name="download">The received spells.</param>
    /// <param name="paths">The stored files, or null if the spells can't be used.</param>
    /// <param name="problem">Why they can't be used, in that case.</param>
    private void OnSpellsComplete(SkinDownload download, string[] paths, string problem) {
        _storing.Remove(download.Hash);
        if (paths != null) {
            Logger.Info($"Received spells of {download.Data.Length} bytes for a skin: {download.SpellsOf}");
            _skinManager.OnSpellsReceived(download.SpellsOf, paths);
            return;
        }

        OnBad(download, problem);
    }

    /// <summary>
    /// Try again to get a skin or its spells that could not be used.
    /// </summary>
    private void OnBad(SkinDownload download, string problem) {
        Logger.Warn($"Can't use a received skin because {problem}: {download.Hash}");

        _attempts.TryGetValue(download.Hash, out var attempts);
        _attempts[download.Hash] = attempts + 1;
        if (_getUsedHashes.Invoke().Contains(download.SpellsOf ?? download.Hash)) {
            OnMissing(download.Hash, download.SpellsOf);
        }
    }

    /// <summary>
    /// Callback method for when the server needs pieces of the own skin.
    /// </summary>
    public void OnRequest(SkinRequest request) {
        var skin = _skinManager.LocalSkin;
        var skinHash = request.SpellsOf ?? request.Hash;
        if (!IsActive || skinHash == null || skin?.Hash != skinHash ||
            request.SpellsOf != null && skin.Files.SpellsHash != request.Hash) {
            return;
        }

        _lastUploadTime = _stopwatch.ElapsedMilliseconds;
        _netClient.UpdateManager.SkinChunkSource = TakeChunks;

        lock (_upload) {
            (request.SpellsOf == null ? _upload : _spellsUpload).Add(request);
        }

        if (_readHash == skinHash) {
            return;
        }

        _readHash = skinHash;
        Task.Run(() => {
            var package = SkinManager.ReadPackage(skin.Files, out _);
            if (package?.Hash != skinHash) {
                Logger.Warn($"The files of skin '{skin.Name}' are different now, so they can't be sent");
                return;
            }

            var spells = skin.Files.SpellsHash == null ? null : SkinManager.ReadSpells(skin.Files.SpellPaths, out _);
            lock (_upload) {
                _ownPackage = package;
                _ownSpells = spells?.Hash == skin.Files.SpellsHash ? spells : null;
            }
        });
    }

    /// <summary>
    /// Get pieces of the own skin for the next message to the server.
    /// </summary>
    /// <param name="count">How many pieces fit in the message.</param>
    private List<SkinChunk> TakeChunks(int count) {
        lock (_upload) {
            var available = _budget.GetAvailable(count);
            var chunks = Take(_upload, _ownPackage?.Hash, _ownPackage?.Data, available);
            chunks.AddRange(Take(_spellsUpload, _ownSpells?.Hash, _ownSpells?.Data, available - chunks.Count));
            _budget.Use(chunks.Count);
            return chunks;
        }

        static List<SkinChunk> Take(SkinUpload upload, string hash, byte[] data, int count) {
            if (hash == null || upload.Hash != hash) {
                return [];
            }

            var tag = SkinHash.GetTag(hash);
            return upload.Take(count, index => SkinDownload.GetChunk(data, tag, index));
        }
    }

    /// <summary>
    /// Free the memory of the files of the own skin.
    /// </summary>
    private void ForgetOwnPackage() {
        _readHash = null;
        lock (_upload) {
            _ownPackage = null;
            _ownSpells = null;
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
        _netClient.UpdateManager.AddSkinRequest(new SkinRequest {
            Hash = download.Hash, SpellsOf = download.SpellsOf, Indices = indices
        });
    }
}
