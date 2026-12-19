// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Hkmp.Game.SkinSharing;
using Hkmp.Logging;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Server;

namespace Hkmp.Game.Server;

/// <summary>
/// Gives the files of skins to players who don't have them. The server gets them once from a player who uses the skin, and
/// keeps them in memory as long as someone uses it.
/// </summary>
internal class SkinRelay {
    /// <summary>
    /// The largest number of bytes of all skins together. If there are more, players don't see the other skins.
    /// </summary>
    private const long MaxTotalSize = 192 * 1024 * 1024;

    /// <summary>
    /// A skin that the server has or is getting.
    /// </summary>
    private class RelayedSkin {
        /// <summary>
        /// The pieces that the server has.
        /// </summary>
        public SkinDownload Download { get; set; }

        /// <summary>
        /// The ID of the player that the server gets it from, or null if there is none yet.
        /// </summary>
        public ushort? Source { get; set; }
    }

    /// <summary>
    /// Function to get the update manager of a player.
    /// </summary>
    private readonly Func<ushort, ServerUpdateManager> _getUpdateManager;

    /// <summary>
    /// Function to get the IDs of the players who use the skin with the given hash.
    /// </summary>
    private readonly Func<string, IEnumerable<ushort>> _getUsers;

    /// <summary>
    /// Function to get whether skins are allowed.
    /// </summary>
    private readonly Func<bool> _areSkinsAllowed;

    /// <summary>
    /// Object to lock asynchronous accesses. Never held while calling an update manager, because those call
    /// <see cref="TakeChunks"/> while they are locked themselves.
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// The skins by their hash.
    /// </summary>
    private readonly Dictionary<string, RelayedSkin> _skins = new();

    /// <summary>
    /// What was not sent yet to each player.
    /// </summary>
    private readonly Dictionary<ushort, SkinUpload> _uploads = new();

    /// <summary>
    /// Players who sent something else than the skin with the hash.
    /// </summary>
    private readonly HashSet<(ushort Id, string Hash)> _badSources = [];

    /// <summary>
    /// Limits how much is sent.
    /// </summary>
    private readonly SkinBudget _budget = new();

    /// <summary>
    /// Measures the time for requests.
    /// </summary>
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public SkinRelay(
        Func<ushort, ServerUpdateManager> getUpdateManager,
        Func<string, IEnumerable<ushort>> getUsers,
        Func<bool> areSkinsAllowed
    ) {
        _getUpdateManager = getUpdateManager;
        _getUsers = getUsers;
        _areSkinsAllowed = areSkinsAllowed;
    }

    /// <summary>
    /// Callback method for when a player asks for pieces of a skin.
    /// </summary>
    public void OnRequest(ushort id, SkinRequest request) {
        if (request.Hash == null || !_areSkinsAllowed.Invoke()) {
            return;
        }

        // Only skins that someone else uses right now, so the server can't be made to keep or send anything else
        var users = _getUsers.Invoke(request.Hash).Where(user => user != id).ToList();
        if (users.Count == 0) {
            return;
        }

        (ushort Id, SkinRequest Request)? ownRequest;
        lock (_lock) {
            if (!_skins.TryGetValue(request.Hash, out var skin)) {
                // A skin whose size is not known yet can be as large as allowed. Whoever needs this one asks again later
                if (_skins.Values.Sum(other => (long) (other.Download.Data?.Length ?? SkinPackage.MaxSize)) > MaxTotalSize) {
                    return;
                }

                skin = new RelayedSkin { Download = new SkinDownload(request.Hash) };
                _skins[request.Hash] = skin;
            }

            if (!_uploads.TryGetValue(id, out var upload)) {
                upload = new SkinUpload();
                _uploads[id] = upload;
            }

            upload.Add(request);
            ownRequest = GetOwnRequest(skin, users);
        }

        var updateManager = _getUpdateManager.Invoke(id);
        if (updateManager != null) {
            updateManager.SkinChunkSource ??= count => TakeChunks(id, count);
        }

        Send(ownRequest);
    }

    /// <summary>
    /// Callback method for when a player sends a piece of their skin.
    /// </summary>
    public void OnChunk(ushort id, SkinChunk chunk) {
        (ushort Id, SkinRequest Request)? ownRequest = null;
        lock (_lock) {
            // Only pieces that the server asked this player for
            var skin = _skins.Values.FirstOrDefault(other => other.Source == id && other.Download.Tag == chunk.Tag);
            if (skin == null || skin.Download.IsComplete || !skin.Download.Add(chunk)) {
                return;
            }

            if (skin.Download.IsComplete) {
                // This takes a moment. Until then, others can already get the pieces, because they check the hash as well
                var download = skin.Download;
                Task.Run(() => Check(id, download));
            } else {
                ownRequest = GetOwnRequest(skin, [id]);
            }
        }

        Send(ownRequest);
    }

    /// <summary>
    /// Forget the skins that nobody uses anymore. Called when a player leaves or changes their skin.
    /// </summary>
    public void RemoveUnused() {
        var isAllowed = _areSkinsAllowed.Invoke();
        lock (_lock) {
            foreach (var hash in _skins.Keys.Where(hash => !isAllowed || !_getUsers.Invoke(hash).Any()).ToList()) {
                _skins.Remove(hash);
            }
        }
    }

    /// <summary>
    /// Callback method for when a player disconnects.
    /// </summary>
    public void OnDisconnect(ushort id) {
        lock (_lock) {
            _uploads.Remove(id);
            _badSources.RemoveWhere(source => source.Id == id);

            foreach (var skin in _skins.Values.Where(skin => skin.Source == id)) {
                skin.Source = null;
            }
        }

        RemoveUnused();
    }

    /// <summary>
    /// Forget everything.
    /// </summary>
    public void Clear() {
        lock (_lock) {
            _skins.Clear();
            _uploads.Clear();
            _badSources.Clear();
        }
    }

    /// <summary>
    /// Get pieces for the next message to a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="count">How many pieces fit in the message.</param>
    private List<SkinChunk> TakeChunks(ushort id, int count) {
        lock (_lock) {
            if (!_uploads.TryGetValue(id, out var upload) || upload.Hash == null ||
                !_skins.TryGetValue(upload.Hash, out var skin)) {
                return [];
            }

            var chunks = upload.Take(_budget.GetAvailable(count), skin.Download.GetChunk);
            _budget.Use(chunks.Count);
            return chunks;
        }
    }

    /// <summary>
    /// Get what the server has to ask for itself.
    /// </summary>
    /// <param name="skin">The skin.</param>
    /// <param name="users">The IDs of players who use it.</param>
    /// <returns>The player to ask and the request, or null if nothing is needed right now.</returns>
    private (ushort Id, SkinRequest Request)? GetOwnRequest(RelayedSkin skin, List<ushort> users) {
        if (skin.Download.IsComplete) {
            return null;
        }

        if (skin.Source == null || !users.Contains(skin.Source.Value)) {
            var sources = users.Where(user => !_badSources.Contains((user, skin.Download.Hash))).ToList();
            if (sources.Count == 0) {
                return null;
            }

            skin.Source = sources[0];
        }

        var indices = skin.Download.GetRequests(_stopwatch.ElapsedMilliseconds);
        return indices.Count == 0
            ? null
            : (skin.Source.Value, new SkinRequest { Hash = skin.Download.Hash, Indices = indices });
    }

    /// <summary>
    /// Send a request of the server itself, if there is one.
    /// </summary>
    private void Send((ushort Id, SkinRequest Request)? request) {
        if (request.HasValue) {
            _getUpdateManager.Invoke(request.Value.Id)?.AddSkinRequest(request.Value.Request);
        }
    }

    /// <summary>
    /// Check the hash of a complete skin, and get it from someone else if it is wrong.
    /// </summary>
    private void Check(ushort source, SkinDownload download) {
        if (SkinPackage.GetHash(download.Data) == download.Hash) {
            Logger.Info($"Received a skin of {download.Data.Length} bytes from player {source}: {download.Hash}");
            return;
        }

        Logger.Warn($"The skin from player {source} does not match its hash: {download.Hash}");

        lock (_lock) {
            _badSources.Add((source, download.Hash));
            if (_skins.TryGetValue(download.Hash, out var skin) && skin.Download == download) {
                skin.Download = new SkinDownload(download.Hash);
                skin.Source = null;
            }
        }
    }
}
