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
    /// How long the spells of a skin that the server asked for can stay without a single piece arriving, before another
    /// player can ask for other spells of that skin. Only the player who wears the skin knows which spells are right.
    /// </summary>
    private const long SpellsWaitTime = 15000;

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

        /// <summary>
        /// When it was asked for, or when the last piece arrived, in milliseconds.
        /// </summary>
        public long LastProgress { get; set; }

        /// <summary>
        /// The number of bytes that count for the limit. Spells only count when they are there, because there can be one
        /// set of them for each skin at most.
        /// </summary>
        public long Size => Download.Data?.Length ?? (Download.SpellsOf == null ? SkinPackage.MaxSize : 0);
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
    /// The skins by their hash, see <see cref="GetKey"/>.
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

        // Only skins that someone else uses right now, so the server can't be made to keep or send anything else.
        // Whether spells are the right ones is only known when the player who wears the skin sends them
        var users = _getUsers.Invoke(request.SpellsOf ?? request.Hash).Where(user => user != id).ToList();
        if (users.Count == 0) {
            return;
        }

        (ushort Id, SkinRequest Request)? ownRequest;
        lock (_lock) {
            var key = GetKey(request.Hash, request.SpellsOf);
            if (!_skins.TryGetValue(key, out var skin)) {
                // A skin whose size is not known yet can be as large as allowed. Whoever needs this one asks again later
                if (_skins.Values.Sum(other => other.Size) > MaxTotalSize || !MakeRoomForSpells(request.SpellsOf)) {
                    return;
                }

                skin = new RelayedSkin {
                    Download = new SkinDownload(request.Hash, request.SpellsOf),
                    LastProgress = _stopwatch.ElapsedMilliseconds
                };
                _skins[key] = skin;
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

            skin.LastProgress = _stopwatch.ElapsedMilliseconds;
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
            foreach (var pair in _skins.ToList()) {
                var download = pair.Value.Download;
                if (!isAllowed || !_getUsers.Invoke(download.SpellsOf ?? download.Hash).Any()) {
                    _skins.Remove(pair.Key);
                }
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
    /// The key of a skin or of the spells of a skin in <see cref="_skins"/>. Two skins can have the same spells.
    /// </summary>
    private static string GetKey(string hash, string spellsOf) => spellsOf == null ? hash : spellsOf + "/" + hash;

    /// <summary>
    /// Whether the server can start getting spells of the given skin. There is one set of spells for each skin, so a player
    /// can't make the server wait for spells that nobody has. Other spells of the same skin that are not complete are
    /// replaced if nothing arrived for them for a while.
    /// </summary>
    /// <param name="spellsOf">The hash of the skin, or null if a skin is asked for.</param>
    private bool MakeRoomForSpells(string spellsOf) {
        if (spellsOf == null) {
            return true;
        }

        foreach (var pair in _skins.Where(pair => pair.Value.Download.SpellsOf == spellsOf).ToList()) {
            if (pair.Value.Download.IsComplete ||
                _stopwatch.ElapsedMilliseconds - pair.Value.LastProgress < SpellsWaitTime) {
                return false;
            }

            _skins.Remove(pair.Key);
        }

        return true;
    }

    /// <summary>
    /// Get pieces for the next message to a player.
    /// </summary>
    /// <param name="id">The ID of the player.</param>
    /// <param name="count">How many pieces fit in the message.</param>
    private List<SkinChunk> TakeChunks(ushort id, int count) {
        lock (_lock) {
            if (!_uploads.TryGetValue(id, out var upload) || upload.Hash == null ||
                !_skins.TryGetValue(GetKey(upload.Hash, upload.SpellsOf), out var skin)) {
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
            : (skin.Source.Value, new SkinRequest {
                Hash = skin.Download.Hash, SpellsOf = skin.Download.SpellsOf, Indices = indices
            });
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
            if (_skins.TryGetValue(GetKey(download.Hash, download.SpellsOf), out var skin) && skin.Download == download) {
                skin.Download = new SkinDownload(download.Hash, download.SpellsOf);
                skin.Source = null;
            }
        }
    }
}
