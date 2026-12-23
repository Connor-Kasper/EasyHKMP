// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Linq;
using Hkmp.Api.Command.Server;
using Hkmp.Api.Server;
using Hkmp.Game.Server;
using Hkmp.Networking;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;

namespace Hkmp.Game.Command.Server;

/// <summary>
/// Command for kicking users.
/// </summary>
internal class KickCommand : IServerCommand {
    /// <inheritdoc />
    public string Trigger => "/kick";

    /// <inheritdoc />
    public string[] Aliases => Array.Empty<string>();

    /// <inheritdoc />
    public bool AuthorizedOnly => true;

    /// <summary>
    /// The server manager instance.
    /// </summary>
    private readonly ServerManager _serverManager;

    public KickCommand(ServerManager serverManager) {
        _serverManager = serverManager;
    }

    /// <inheritdoc />
    public void Execute(ICommandSender commandSender, string[] args) {
        if (args.Length < 2) {
            commandSender.SendMessage($"Invalid usage: {Trigger} <auth key|username|ip address>");
            return;
        }

        var identifier = args[1];

        // Cast each element in the collection of players to ServerPlayerData
        var players = _serverManager.Players.Select(p => (ServerPlayerData) p).ToList();

        // Check if the identifier argument is an authentication key, which by definition means that it can't
        // be a player name or IP address
        if (AuthUtil.IsValidAuthKey(identifier)) {
            if (!CommandUtil.TryGetPlayerByAuthKey(players, identifier, out var playerWithAuthKey)) {
                commandSender.SendMessage("Could not find player with given auth key");
                return;
            }

            KickPlayer(commandSender, playerWithAuthKey, "Player with auth key has been kicked");
            return;
        }

        // Check if a player is connected that has the same IP as the given argument
        if (PeerId.TryParseAddress(identifier, out var address) &&
            CommandUtil.TryGetPlayerByIpAddress(players, address, out var playerWithIp)) {
            KickPlayer(commandSender, playerWithIp, $"Player with IP '{identifier}' has been kicked");
            return;
        }

        // Check if a player is connected with the same name as the given argument
        if (CommandUtil.TryGetPlayerByName(_serverManager.Players, identifier, out var playerWithName)) {
            KickPlayer(commandSender, playerWithName, $"Player '{playerWithName.Username}' has been kicked");
            return;
        }

        commandSender.SendMessage($"Could not find player with name, auth key or IP address '{identifier}'");
    }

    /// <summary>
    /// Kick the given player, unless it is the host and someone else tries that.
    /// </summary>
    /// <param name="commandSender">The sender of the command.</param>
    /// <param name="player">The player to kick.</param>
    /// <param name="message">The message for the sender if the player is kicked.</param>
    private void KickPlayer(ICommandSender commandSender, IServerPlayer player, string message) {
        if (_serverManager.IsHostKey(player.AuthKey) && !_serverManager.IsHost(commandSender)) {
            commandSender.SendMessage(ServerManager.HostOnlyMessage);
            return;
        }

        commandSender.SendMessage(message);
        _serverManager.KickPlayer(player.Id);
    }
}
