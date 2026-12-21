// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// Receives the files of a skin in small pieces. The receiver asks for a limited number of pieces at a time and asks again for
/// those that are lost, so it sets the pace, and no piece has to be sent reliably.
/// </summary>
internal class SkinDownload {
    /// <summary>
    /// The size of a piece in bytes. Small enough that some fit in a message next to the positions of players and enemies.
    /// </summary>
    public const int ChunkSize = 256;

    /// <summary>
    /// How many pieces can be on their way.
    /// </summary>
    private const int Window = 192;

    /// <summary>
    /// How many pieces that were asked for later have to arrive before one counts as lost.
    /// </summary>
    private const int MaxReordering = 24;

    /// <summary>
    /// The time in milliseconds after which a piece counts as lost if nothing else arrives.
    /// </summary>
    private const int Timeout = 2000;

    /// <summary>
    /// The time in milliseconds between requests for the first piece, which tells how large the skin is.
    /// </summary>
    private const int FirstTimeout = 500;

    /// <summary>
    /// When each piece that is on its way was asked for, and its place in the order of the requests.
    /// </summary>
    private readonly Dictionary<int, (long Time, int Number)> _open = new();

    /// <summary>
    /// The lost pieces that have to be asked for again.
    /// </summary>
    private readonly Queue<int> _lost = new();

    /// <summary>
    /// Which pieces arrived, or null if the size is not known yet.
    /// </summary>
    private bool[] _received;

    /// <summary>
    /// The number of pieces that arrived.
    /// </summary>
    private int _numReceived;

    /// <summary>
    /// The first piece that was never asked for.
    /// </summary>
    private int _next;

    /// <summary>
    /// The number of pieces that were asked for, including repeated ones.
    /// </summary>
    private int _numRequested;

    /// <summary>
    /// The last time that the first piece was asked for.
    /// </summary>
    private long _lastFirstRequest = -FirstTimeout;

    /// <summary>
    /// The hash of the skin.
    /// </summary>
    public string Hash { get; }

    /// <summary>
    /// The hash of the skin whose spells these are, or null if this is a skin.
    /// </summary>
    public string SpellsOf { get; }

    /// <summary>
    /// The start of the hash, which the pieces have.
    /// </summary>
    public ulong Tag { get; }

    /// <summary>
    /// The bytes that arrived, or null if the size is not known yet.
    /// </summary>
    public byte[] Data { get; private set; }

    /// <summary>
    /// Whether everything arrived.
    /// </summary>
    public bool IsComplete => _received != null && _numReceived == _received.Length;

    public SkinDownload(string hash, string spellsOf = null) {
        Hash = hash;
        SpellsOf = spellsOf;
        Tag = SkinHash.GetTag(hash);
    }

    /// <summary>
    /// Get the pieces to ask for now.
    /// </summary>
    /// <param name="time">The current time in milliseconds.</param>
    /// <returns>The indices of the pieces, which can be none.</returns>
    public List<int> GetRequests(long time) {
        var requests = new List<int>();

        if (_received == null) {
            if (time - _lastFirstRequest >= FirstTimeout) {
                _lastFirstRequest = time;
                requests.Add(0);
            }

            return requests;
        }

        SetLost(request => time - request.Time > Timeout);

        while (_open.Count < Window && requests.Count < SkinRequest.MaxIndices) {
            int index;
            if (_lost.Count > 0) {
                index = _lost.Dequeue();
            } else if (_next < _received.Length) {
                index = _next++;
            } else {
                break;
            }

            if (_received[index]) {
                continue;
            }

            _open[index] = (time, _numRequested++);
            requests.Add(index);
        }

        return requests;
    }

    /// <summary>
    /// Store a piece that arrived.
    /// </summary>
    /// <param name="chunk">The piece.</param>
    /// <returns>Whether it belongs to this skin and did not arrive earlier.</returns>
    public bool Add(SkinChunk chunk) {
        if (chunk.Tag != Tag || chunk.Size is <= 0 or > SkinPackage.MaxSize || Data != null && Data.Length != chunk.Size) {
            return false;
        }

        if (chunk.Data.Length == 0 || chunk.Data.Length != GetChunkLength(chunk.Size, chunk.Index)) {
            return false;
        }

        if (_received == null) {
            Data = new byte[chunk.Size];
            _received = new bool[(chunk.Size + ChunkSize - 1) / ChunkSize];
        }

        if (_open.TryGetValue(chunk.Index, out var arrived)) {
            _open.Remove(chunk.Index);

            // Pieces are sent in the order of the requests, so one that should have arrived long before this is lost
            SetLost(request => request.Number < arrived.Number - MaxReordering);
        }

        if (_received[chunk.Index]) {
            return false;
        }

        Array.Copy(chunk.Data, 0, Data, chunk.Index * ChunkSize, chunk.Data.Length);
        _received[chunk.Index] = true;
        _numReceived++;
        return true;
    }

    /// <summary>
    /// Get a piece that arrived, for sending it on to someone else.
    /// </summary>
    /// <returns>The piece, or null if it did not arrive yet.</returns>
    public SkinChunk GetChunk(int index) =>
        _received != null && index >= 0 && index < _received.Length && _received[index] ? GetChunk(Data, Tag, index) : null;

    /// <summary>
    /// Get a piece of a whole skin.
    /// </summary>
    /// <param name="data">The bytes of the skin.</param>
    /// <param name="tag">The start of the hash.</param>
    /// <param name="index">The index of the piece.</param>
    /// <returns>The piece, or null if there is no piece with the index.</returns>
    public static SkinChunk GetChunk(byte[] data, ulong tag, int index) {
        var length = GetChunkLength(data.Length, index);
        if (length <= 0) {
            return null;
        }

        var chunk = new SkinChunk { Tag = tag, Size = data.Length, Index = index, Data = new byte[length] };
        Array.Copy(data, index * ChunkSize, chunk.Data, 0, length);
        return chunk;
    }

    /// <summary>
    /// Get the number of bytes of a piece, which is zero or negative if a skin of the given size does not have the piece.
    /// </summary>
    private static int GetChunkLength(int size, int index) =>
        index < 0 ? 0 : (int) System.Math.Min(ChunkSize, size - (long) index * ChunkSize);

    /// <summary>
    /// Ask again for the pieces whose request matches the given condition.
    /// </summary>
    private void SetLost(Func<(long Time, int Number), bool> condition) {
        foreach (var index in _open.Where(pair => condition.Invoke(pair.Value)).Select(pair => pair.Key).ToList()) {
            _open.Remove(index);
            _lost.Enqueue(index);
        }
    }
}
