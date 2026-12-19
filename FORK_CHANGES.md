# Easy HKMP: changes to HKMP

Easy HKMP is a modified version of [HKMP](https://github.com/Extremelyd1/HKMP) by Extremelyd1 and contributors, based on
commit `b20abb3`. Like HKMP, it is licensed under LGPL-2.1 (see `LICENSE`). It is not an official HKMP release.

The Steam networking (`HKMP/Networking`) and the ban command changes come from
[HKMP pull request 152](https://github.com/Extremelyd1/HKMP/pull/152) by sysHashira. The other features of that pull
request are not included.

Changes made in December 2026:

- Connect over Steam, without a VPN or port forwarding, by choosing a friend, accepting an invite or entering a join code.
- Join codes hold the host's Steam account number and a random PIN that changes each time a game is hosted. The host
  refuses Steam players that have no valid PIN, except Steam friends when hosting for friends.
- When hosting over Steam, direct connections are only accepted from the host's own computer.
- New multiplayer menu, and a panel in the pause menu for inviting and kicking players.
- The host chooses what is shared: the host's world or everyone's own save file, and the same enemies or everyone's own.
- In the host's world (the default), the host's save also stores where each player last stood, and players continue there.
  The save files of joining players are never written to, and their own progress does not carry over.
- Fixed: other players did not take over the enemies of a room when the player controlling them disconnected.
- Fixed: playing without shared saves could overwrite the co-op characters stored with a save file.
- Simpler settings: buttons for co-op and PvP rules, a reset button, a separate damage menu and skins shown by name.
- An installer that also installs the Modding API and backs up saves.
- The host refuses players with another version of the mod, with a message that says so.
- Fixed: a refused player was disconnected before receiving the reason, and saw a time-out instead.
- Fixed: a player dropping out could keep a processor core of the host busy until they timed out.
- Fixed: joining again after an earlier attempt could leave a thread running at full speed.
- Enemies go after the nearest player, so an attack looks aimed at the same player on every screen.
- Another player's nail does that player's damage to shared enemies, also with the beam of Grubberfly's Elegy.
- With own enemies, attacks of other players do not hurt your enemies, and kills and bench rests only count for yourself.
- Other players can start boss fights, by walking into areas that only noticed the player controlling the enemies.
- Enemies that were killed stay dead for everyone. A rest at a bench by any player brings back those that return in the
  normal game, but not bosses.
- The host can allow players to change settings and use commands, with a button in the pause menu.
- The multiplayer menu shows when a newer version is on GitHub, and can install it. For this, the mod asks GitHub for the
  latest version when the game starts. Set `CheckForUpdates` to `false` in `HKMP.GlobalSettings.json` to turn that off.
- With "Shared, own bosses", players share normal enemies, but everyone has their own bosses, arenas and Colosseum.
- Players and enemies move smoothly between the positions that are received.
- Doors, breakable walls, levers, platforms, vines and falling stalactites react on all screens at once.
- Effects of jumping, landing and water are shown for other players. Splashes and sparks from their nail appear at them
  instead of at you.
- Lifeblood creatures are the same for everyone, and popping one gives the mask to everyone in the room.
- Shades are shown to everyone in the room with the name of their owner. Others can help to defeat a shade; its owner gets
  the Geo and soul, wherever they are.
- Players can walk into an arena through its closed gates, but not out of it.
- If a geo rock or Geo chest is opened while a player is somewhere else, their share drops when they enter that room.
- Shared Geo: one amount for everyone, with the same pieces of Geo on every screen. The server decides who picks up a piece.
- Shared Items: everyone gets the items and abilities that one player finds, also players who are away. It is off by default
  and needs the host's world. A message with a picture shows what was found and by whom.
- Shared Essence: the same for Essence, as its own rule. With it off, each player can take the Essence of a defeated dream
  warrior, which only one player could before.
- `/set` without a setting lists all settings, and understands `on` and `off`.
- Some items that were not saved per player in the host's world are saved now, such as the tram pass.
- Fixed: enemies stood still after the player controlling them left the room.
- Fixed: doors and floors that were broken before broke again, with shaking, each time the room was entered.
- Fixed: enemies stood still in a room whose boss was already dead.
- Fixed: allowed players and bans were lost when restarting the game.
- Fixed: a damaged or handmade packet could stop the server, and an allowed player could lock the host out.

This version cannot play together with the regular HKMP (2.4.3) from Lumafly. Everyone needs this version.
