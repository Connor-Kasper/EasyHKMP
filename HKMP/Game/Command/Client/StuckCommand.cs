// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using Hkmp.Api.Command.Client;
using Hkmp.Game.Client;
using Hkmp.Ui;

namespace Hkmp.Game.Command.Client;

/// <summary>
/// Command that brings the player back to their last bench, for when the pause menu does not open.
/// </summary>
internal class StuckCommand : IClientCommand {
    /// <inheritdoc />
    public string Trigger => "/stuck";

    /// <inheritdoc />
    public string[] Aliases => ["/bench"];

    /// <inheritdoc />
    public void Execute(string[] arguments) =>
        UiManager.InternalChatBox.AddMessage(BenchReturn.Start() ?? "Going back to your last bench...");
}
