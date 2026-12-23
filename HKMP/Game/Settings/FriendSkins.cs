// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
namespace Hkmp.Game.Settings;

/// <summary>
/// Which skins of other players to show. The order is that of the options in the menu.
/// </summary>
internal enum FriendSkins {
    /// <summary>
    /// Show none, so everyone else looks like the normal knight.
    /// </summary>
    Off,

    /// <summary>
    /// Show only the characters and cloak colors that come with the mod, not the pictures that players made themselves.
    /// </summary>
    BuiltIn,

    /// <summary>
    /// Show all of them.
    /// </summary>
    All
}
