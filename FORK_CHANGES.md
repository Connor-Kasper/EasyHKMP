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
- Fixed: if players loaded the same room again at the same moment, more than one could control its enemies, and others did
  not see a boss.
- Fixed: playing without shared saves could overwrite the co-op characters stored with a save file.
- Simpler settings: buttons for co-op and PvP rules, a reset button and a separate damage menu.
- Friends see each other's skins without having the files: the host passes them on in the background, and they are kept in
  a cache of limited size. Skins are recognized by their files, chosen by name, and remembered. The Skins folder can be
  opened and read again from the menu. Zip files in it are unpacked. A skin that is too large to be sent is shown to
  players who have the same files.
- Twelve built-in characters and six cloak colors. Each player's computer draws them onto the textures of its own game, for
  all animations, so nothing has to be sent for them and no textures of the game are distributed. This includes the knight
  that arrives in dreams and pantheons, which is another object in the game.
- Skins also work without a multiplayer game.
- The health masks of a built-in character have a thin colored edge and a small mark, in the own health bar and for friends.
- Each built-in character has its own crystal dash: the light has its color, and some let ice, mushrooms, plants, honeycombs,
  candles, needles or roses grow instead of crystals. These are drawn on each player's computer too.
- Friends now see the crystals of a crystal dash, also without a character.
- Fixed: Grimmchild, Weaverlings, the hatchlings of Glowing Womb and Dreamshield only hurt shared enemies for the player
  who simulates them.
- Fixed: the nail slashes and the crystal dash of a friend had the colors of the own skin instead of theirs.
  They are drawn onto copies of the masks of the running game.
- Nail art effects of bosses, such as Oro and Mato, use the knight's pictures. They keep their normal colors with any skin.
- A skin picker with previews and four presets opens when a player joins a game, or from the menu. It
  closes at once when the player is hurt or leaves the room, because the game goes on in the meantime.
- An installer that also installs the Modding API and backs up saves.
- Works with Hollow Knight 1.5.12620 as well as 1.5.78.11833. Players need the same version of the game, because some
  rooms have other objects in the newer one. The host refuses others, with a message that says what to do.
- The host refuses players with another version of the mod, with a message that says so.
- Fixed: a refused player was disconnected before receiving the reason, and saw a time-out instead.
- Fixed: a player dropping out could keep a processor core of the host busy until they timed out.
- Fixed: joining again after an earlier attempt could leave a thread running at full speed.
- Enemies go after the nearest player, so an attack looks aimed at the same player on every screen.
- Another player's nail does that player's damage to shared enemies, also with the beam of Grubberfly's Elegy.
- Nail arts of other players also do the right damage when someone has the charm Strength, and their Great Slash no longer
  hits twice.
- Fixed: friends in a Godseeker world had a nail without upgrades, and Void Heart cost them five notches. This is also
  repaired in worlds that exist already.
- With own enemies, attacks of other players do not hurt your enemies, and kills and bench rests only count for yourself.
- Other players can start boss fights, by walking into areas that only noticed the player controlling the enemies.
- Enemies that were killed stay dead for everyone. A rest at a bench by any player brings back those that return in the
  normal game, but not bosses.
- The host can allow players to change settings and use commands, with a button in the pause menu.
- The rule Shared Items gives everyone the items and abilities that one player finds, also players who are away. It is off by
  default and needs the host's world.
- Some items that were not saved per player in the host's world are saved now, such as the tram pass.
- The health of other players is shown above their heads and in a list, with the masks of the game's own health bar. Each player chooses where, and the host can turn it
  off for everyone.
- The pause menu shows the own skin in the top right corner. Clicking it opens the skin picker.
- Emotes, on a wheel that is open while a key or controller button is held. The host can turn them off.
  The knight acts them out until the player moves or is hurt.
- Fixed: a player who left in the first room of the game, before its opening credits were shown, could not move after
  joining again.
- The check for changed progress in each frame is much faster and hardly creates garbage, which made the game stop for a
  moment about once a minute.
- The multiplayer menu shows when a newer version is on GitHub, and can install it. For this, the mod asks GitHub for the
  latest version when the game starts. Set `CheckForUpdates` to `false` in `HKMP.GlobalSettings.json` to turn that off.
- Players who share bosses stay together in a pantheon: the room of a player who is behind ends by itself, until everyone is
  in the same room. Rest rooms never end by themselves.
- Fixed: the camera was stuck for players who entered some boss rooms of Godhome after the fight had started.
- Fixed: a boss that died before a player entered its room was not counted for them in Godhome.
- Fixed: a player could be stuck in a boss room of Godhome if the fight ended while they were still entering.
- Fixed: enemies stood still in a room whose boss was already dead.
- Fixed: with a bad connection, a boss could be missing or die at once for one player, because late messages about the boss
  of the room before were used for it. Messages that were sent again could also be used twice.
- Fixed: effects of a boss went on for ever if it died or its player left in the middle of an attack, and a Vengefly King
  in Godhome did not summon anymore after another player took over.
- Fixed: in Hollow Knight 1.5.12620, joining again without restarting the game left out the enemies or got stuck in the menu.
- Fixed: a player who joined again without restarting the game still used the numbering of messages of the connection before.
- Fixed: allowed players and bans were lost when restarting the game.
- Fixed: bad data of one player could stop the server for everyone, and allowed players could remove the host.
- Fixed: IP bans did not work for players that connected directly, and the whitelist could lock out the host.

This version cannot play together with the regular HKMP (2.4.3) from Lumafly. Everyone needs this version.
