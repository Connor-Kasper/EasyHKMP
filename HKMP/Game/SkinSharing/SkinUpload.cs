// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Game.SkinSharing;

/// <summary>
/// The pieces of a skin that another player asked for and that were not sent yet.
/// </summary>
internal class SkinUpload {
    /// <summary>
    /// The largest number of pieces that can wait. Nobody asks for more at a time.
    /// </summary>
    private const int MaxWaiting = 256;

    /// <summary>
    /// The indices of the pieces, in the order in which they are sent.
    /// </summary>
    private readonly List<int> _waiting = [];

    /// <summary>
    /// The hash of the skin.
    /// </summary>
    public string Hash { get; private set; }

    /// <summary>
    /// The hash of the skin whose spells are sent, or null if it is a skin.
    /// </summary>
    public string SpellsOf { get; private set; }

    /// <summary>
    /// Remember which pieces the other player asked for. If they are of another skin, the pieces of the last one are no
    /// longer needed.
    /// </summary>
    public void Add(SkinRequest request) {
        if (request.Hash != Hash || request.SpellsOf != SpellsOf) {
            Hash = request.Hash;
            SpellsOf = request.SpellsOf;
            _waiting.Clear();
        }

        foreach (var index in request.Indices) {
            if (_waiting.Count < MaxWaiting && !_waiting.Contains(index)) {
                _waiting.Add(index);
            }
        }
    }

    /// <summary>
    /// Get the pieces for the next message.
    /// </summary>
    /// <param name="count">The largest number of pieces.</param>
    /// <param name="getChunk">Function to get a piece, or null if it is not available yet.</param>
    /// <returns>The pieces, which can be none.</returns>
    public List<SkinChunk> Take(int count, Func<int, SkinChunk> getChunk) {
        var chunks = new List<SkinChunk>();
        for (var i = 0; i < _waiting.Count && chunks.Count < count;) {
            var chunk = getChunk.Invoke(_waiting[i]);
            if (chunk == null) {
                i++;
                continue;
            }

            chunks.Add(chunk);
            _waiting.RemoveAt(i);
        }

        return chunks;
    }
}

/// <summary>
/// Limits how many bytes of skins are sent per second to all players together, so a host with a slow connection can still send
/// everything else.
/// </summary>
internal class SkinBudget {
    /// <summary>
    /// The number of bytes per second.
    /// </summary>
    private const int BytesPerSecond = 200 * 1024;

    /// <summary>
    /// The largest number of bytes that can be saved up.
    /// </summary>
    private const int MaxSaved = 8 * 1024;

    /// <summary>
    /// Measures the time.
    /// </summary>
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    /// <summary>
    /// The number of bytes that can be sent.
    /// </summary>
    private double _bytes = MaxSaved;

    /// <summary>
    /// The time in seconds up to which <see cref="_bytes"/> is calculated.
    /// </summary>
    private double _lastTime;

    /// <summary>
    /// Get how many of the given number of pieces can be sent now.
    /// </summary>
    public int GetAvailable(int count) {
        var time = _stopwatch.Elapsed.TotalSeconds;
        _bytes = System.Math.Min(MaxSaved, _bytes + (time - _lastTime) * BytesPerSecond);
        _lastTime = time;

        return System.Math.Min(count, (int) (_bytes / SkinChunk.PacketSize));
    }

    /// <summary>
    /// Count pieces that are sent.
    /// </summary>
    public void Use(int count) => _bytes -= count * SkinChunk.PacketSize;
}
