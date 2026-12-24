// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using InControl;

namespace Hkmp.Menu;

/// <summary>
/// Class that stores keybinds for HKMP, to allow them to be (de)serialized to the settings file.
/// </summary>
internal class Keybinds : PlayerActionSet {
    /// <summary>
    /// Keybind to open the chat.
    /// </summary>
    public PlayerAction OpenChat { get; }

    /// <summary>
    /// Button of a controller to open the chat. The game uses nearly all of them, so players choose it themselves.
    /// </summary>
    public PlayerAction OpenChatController { get; }

    /// <summary>
    /// Key to hold for the emotes.
    /// </summary>
    public PlayerAction OpenEmotes { get; }

    /// <summary>
    /// Button of a controller to hold for the emotes.
    /// </summary>
    public PlayerAction OpenEmotesController { get; }

    public Keybinds() {
        OpenChat = CreatePlayerAction("OpenChat");
        OpenChat.AddDefaultBinding(Key.T);

        OpenChatController = CreatePlayerAction("OpenChatController");

        OpenEmotes = CreatePlayerAction("OpenEmotes");
        OpenEmotes.AddDefaultBinding(Key.G);

        // The game does not use this one
        OpenEmotesController = CreatePlayerAction("OpenEmotesController");
        OpenEmotesController.AddDefaultBinding(InputControlType.LeftStickButton);
    }
}
