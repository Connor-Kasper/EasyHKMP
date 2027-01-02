// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hkmp.Game.LocalCoop;

/// <summary>
/// What one of the two copies of the game tells the other one in local co-op. Everything is sent again with each frame, so it does
/// not matter if one gets lost.
/// </summary>
internal abstract class CoopMessage {
    public abstract void Write(BinaryWriter writer);
    public abstract void Read(BinaryReader reader);
}

/// <summary>
/// From the game that is shown to the hidden one.
/// </summary>
internal class HostMessage : CoopMessage {
    /// <summary>
    /// The controls of the second controller, in the order of <see cref="PadControls.Types"/>.
    /// </summary>
    public readonly byte[] Controls = new byte[PadControls.Count];

    /// <summary>
    /// The port to join, or 0 as long as there is no world yet.
    /// </summary>
    public int GamePort;

    /// <summary>
    /// Whether the game is paused.
    /// </summary>
    public bool IsPaused;

    /// <summary>
    /// The room of player 1, the entrance they came through, and whether they are completely in it.
    /// </summary>
    public string Scene = "";
    public string Gate = "";
    public bool IsInScene;

    /// <summary>
    /// Where player 1 last stood safely.
    /// </summary>
    public float X;
    public float Y;

    /// <summary>
    /// Goes up each time player 2 should come to player 1.
    /// </summary>
    public int CallNumber;

    /// <summary>
    /// The last door of player 2 that player 1 could not follow through.
    /// </summary>
    public int RefusedDoor;

    /// <summary>
    /// The size of the picture of player 2 in split screen, in pixels.
    /// </summary>
    public short ViewWidth;
    public short ViewHeight;

    /// <summary>
    /// How loud the sounds of player 1 are, from 0 to 1.
    /// </summary>
    public float Volume;

    /// <summary>
    /// The name of the skin of player 2, or nothing for the default skin.
    /// </summary>
    public string Skin = "";

    /// <summary>
    /// What the buttons of player 2 do, in the form in which the game saves it, or nothing if they never changed that.
    /// </summary>
    public string Buttons = "";

    /// <summary>
    /// How strong player 1 is: the values of <see cref="StrengthNames"/>.
    /// </summary>
    public readonly short[] Strength = new short[StrengthNames.Length];

    /// <summary>
    /// What the save of player 1 has that is not shared with others over the network, but that player 2 needs to be as strong.
    /// </summary>
    public static readonly string[] StrengthNames = [
        nameof(PlayerData.maxHealthBase), nameof(PlayerData.heartPieces), nameof(PlayerData.MPReserveMax),
        nameof(PlayerData.vesselFragments), nameof(PlayerData.nailSmithUpgrades), nameof(PlayerData.nailDamage),
        nameof(PlayerData.charmSlots)
    ];

    public override void Write(BinaryWriter writer) {
        writer.Write(Controls);
        writer.Write(GamePort);
        writer.Write(IsPaused);
        writer.Write(Scene ?? "");
        writer.Write(Gate ?? "");
        writer.Write(IsInScene);
        writer.Write(X);
        writer.Write(Y);
        writer.Write(CallNumber);
        writer.Write(RefusedDoor);
        writer.Write(ViewWidth);
        writer.Write(ViewHeight);
        writer.Write(Volume);
        writer.Write(Skin ?? "");
        writer.Write(Buttons ?? "");
        foreach (var value in Strength) {
            writer.Write(value);
        }
    }

    public override void Read(BinaryReader reader) {
        reader.ReadBytes(Controls.Length).CopyTo(Controls, 0);
        GamePort = reader.ReadInt32();
        IsPaused = reader.ReadBoolean();
        Scene = reader.ReadString();
        Gate = reader.ReadString();
        IsInScene = reader.ReadBoolean();
        X = reader.ReadSingle();
        Y = reader.ReadSingle();
        CallNumber = reader.ReadInt32();
        RefusedDoor = reader.ReadInt32();
        ViewWidth = reader.ReadInt16();
        ViewHeight = reader.ReadInt16();
        Volume = reader.ReadSingle();
        Skin = reader.ReadString();
        Buttons = reader.ReadString();
        for (var i = 0; i < Strength.Length; i++) {
            Strength[i] = reader.ReadInt16();
        }
    }
}

/// <summary>
/// How far the hidden copy is.
/// </summary>
internal enum GuestStage : byte {
    Starting,
    Ready,
    Joining,
    Playing
}

/// <summary>
/// From the hidden game to the one that is shown.
/// </summary>
internal class GuestMessage : CoopMessage {
    public GuestStage Stage;

    /// <summary>
    /// The room of player 2, whether they are completely in it, and where.
    /// </summary>
    public string Scene = "";
    public bool IsInScene;
    public float X;
    public float Y;
    public bool IsDead;

    /// <summary>
    /// The door that player 2 wants to go through. The number goes up with each one.
    /// </summary>
    public int DoorNumber;
    public string DoorScene = "";
    public string DoorGate = "";

    /// <summary>
    /// The soul of player 2, from 0 to 99, and in the vessels.
    /// </summary>
    public short Soul;
    public short ReserveSoul;

    /// <summary>
    /// What went wrong, or empty.
    /// </summary>
    public string Error = "";

    public override void Write(BinaryWriter writer) {
        writer.Write((byte) Stage);
        writer.Write(Scene ?? "");
        writer.Write(IsInScene);
        writer.Write(X);
        writer.Write(Y);
        writer.Write(IsDead);
        writer.Write(DoorNumber);
        writer.Write(DoorScene ?? "");
        writer.Write(DoorGate ?? "");
        writer.Write(Soul);
        writer.Write(ReserveSoul);
        writer.Write(Error ?? "");
    }

    public override void Read(BinaryReader reader) {
        Stage = (GuestStage) reader.ReadByte();
        Scene = reader.ReadString();
        IsInScene = reader.ReadBoolean();
        X = reader.ReadSingle();
        Y = reader.ReadSingle();
        IsDead = reader.ReadBoolean();
        DoorNumber = reader.ReadInt32();
        DoorScene = reader.ReadString();
        DoorGate = reader.ReadString();
        Soul = reader.ReadInt16();
        ReserveSoul = reader.ReadInt16();
        Error = reader.ReadString();
    }
}

/// <summary>
/// The connection between the two copies of the game, which only works inside this computer. It is separate from the multiplayer
/// connection because it has to work before that one and must not wait for anything.
/// </summary>
internal sealed class CoopLink<TSend, TReceive> : IDisposable
    where TSend : CoopMessage
    where TReceive : CoopMessage, new() {
    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly byte[] _buffer = new byte[2048];
    private readonly ulong _token;
    private EndPoint _other;
    private uint _sent;
    private uint _received;

    /// <summary>
    /// The port that this side listens to.
    /// </summary>
    public int Port => ((IPEndPoint) _socket.LocalEndPoint).Port;

    /// <param name="token">A secret number that both sides know, so that no other program can send us anything.</param>
    /// <param name="port">The port of the other side, or 0 to wait until it sends something.</param>
    public CoopLink(ulong token, int port = 0) {
        _token = token;
        _other = port == 0 ? null : new IPEndPoint(IPAddress.Loopback, port);
        _socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        _socket.Blocking = false;
    }

    public void Send(TSend message) {
        if (_other == null) {
            return;
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true)) {
            writer.Write(_token);
            writer.Write(++_sent);
            message.Write(writer);
        }

        try {
            _socket.SendTo(stream.GetBuffer(), 0, (int) stream.Length, SocketFlags.None, _other);
        } catch (SocketException) {
            // The other side is gone or not there yet
        }
    }

    /// <summary>
    /// Get the next message that arrived.
    /// </summary>
    /// <returns>Whether there was one.</returns>
    public bool TryReceive(out TReceive message) {
        message = null;

        while (_socket.Available > 0) {
            EndPoint sender = new IPEndPoint(IPAddress.Loopback, 0);
            int length;
            try {
                length = _socket.ReceiveFrom(_buffer, ref sender);
            } catch (SocketException) {
                // Windows reports here that nobody received an earlier message
                continue;
            }

            try {
                using var reader = new BinaryReader(new MemoryStream(_buffer, 0, length, false), Encoding.UTF8);
                if (reader.ReadUInt64() != _token) {
                    continue;
                }

                var number = reader.ReadUInt32();
                if (number <= _received) {
                    continue;
                }

                var received = new TReceive();
                received.Read(reader);

                _received = number;
                _other ??= sender;
                message = received;
                return true;
            } catch (Exception e) when (e is IOException or ArgumentException) {
                // Not from us
            }
        }

        return false;
    }

    public void Dispose() => _socket.Close();
}
