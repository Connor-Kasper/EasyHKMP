// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Api.Addon;
using Hkmp.Game.Server;

namespace Hkmp.Networking.Packet.Data;

/// <summary>
/// Packet data for the client info data.
/// </summary>
internal class ClientInfo : IPacketData {
    /// <inheritdoc />
    public bool IsReliable => false;

    /// <inheritdoc />
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>
    /// The username of the client.
    /// </summary>
    public string Username { get; set; }

    /// <summary>
    /// The version of the mod that the client uses.
    /// </summary>
    public string ModVersion { get; set; }

    /// <summary>
    /// The version of Hollow Knight that the client uses.
    /// </summary>
    public string GameVersion { get; set; }

    /// <summary>
    /// The PIN from the join code or invite that the client used, or 0 if there was none.
    /// </summary>
    public uint JoinPin { get; set; }

    /// <summary>
    /// The authentication key of the client.
    /// </summary>
    public string AuthKey { get; set; }

    /// <summary>
    /// A list of addon data of the client.
    /// </summary>
    public List<AddonData> AddonData { get; set; }

    /// <inheritdoc />
    public void WriteData(IPacket packet) {
        packet.Write(ModVersion);
        packet.Write(JoinPin);
        packet.Write(Username);
        packet.Write(AuthKey);

        AddonData ??= [];

        var addonDataLength = (byte) System.Math.Min(byte.MaxValue, AddonData.Count);

        packet.Write(addonDataLength);

        for (var i = 0; i < addonDataLength; i++) {
            packet.Write(AddonData[i].Identifier);
            packet.Write(AddonData[i].Version);
        }

        // Hosts on easy18 and older do not read what follows if their version is another one. They take this byte as "no
        // data of addons" and answer that the versions are different. Without it, they could not read the packet at all
        packet.Write((byte) 0);
        packet.Write(GameVersion ?? "");
    }

    /// <inheritdoc />
    public void ReadData(IPacket packet) {
        ModVersion = packet.ReadString(32);
        JoinPin = packet.ReadUInt();
        // The limit here is in bytes, and a character can have up to 4. The server checks the number of characters later
        Username = packet.ReadString(ServerManager.UsernameMaxLength * 4);
        AuthKey = packet.ReadString();

        var addonDataLength = packet.ReadByte();

        AddonData = [];

        for (var i = 0; i < addonDataLength; i++) {
            var id = packet.ReadString();
            var version = packet.ReadString();

            if (id.Length > Addon.MaxNameLength || version.Length > Addon.MaxVersionLength) {
                throw new ArgumentException("Identifier or version of addon exceeds max length");
            }

            AddonData.Add(new AddonData(id, version));
        }

        // Another version of the mod might not send this, and has to get the answer that its version is wrong
        if (ModVersion != Version.String) {
            GameVersion = "";
            return;
        }

        packet.ReadByte();
        GameVersion = packet.ReadString(32);
    }
}

/// <summary>
/// Addon data class denoting identifying information about an addon.
/// </summary>
internal class AddonData : IEquatable<AddonData> {
    /// <summary>
    /// The identifier of the addon (aka name).
    /// </summary>
    public string Identifier { get; }

    /// <summary>
    /// The version of the addon.
    /// </summary>
    public string Version { get; }

    public AddonData(string identifier, string version) {
        Identifier = identifier;
        Version = version;
    }

    /// <inheritdoc/>
    public bool Equals(AddonData other) {
        if (ReferenceEquals(null, other)) {
            return false;
        }

        if (ReferenceEquals(this, other)) {
            return true;
        }

        return Identifier == other.Identifier && Version == other.Version;
    }

    /// <inheritdoc/>
    public override bool Equals(object obj) {
        if (ReferenceEquals(null, obj)) {
            return false;
        }

        if (ReferenceEquals(this, obj)) {
            return true;
        }

        if (obj.GetType() != GetType()) {
            return false;
        }

        return Equals((AddonData) obj);
    }

    /// <inheritdoc/>
    public override int GetHashCode() {
        unchecked {
            return ((Identifier != null ? Identifier.GetHashCode() : 0) * 397) ^
                   (Version != null ? Version.GetHashCode() : 0);
        }
    }
}
