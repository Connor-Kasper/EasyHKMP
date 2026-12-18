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
- The host chooses what is saved: everyone on their own file, own files with the same enemies, or the host's world.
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

This version cannot play together with the regular HKMP (2.4.3) from Lumafly. Everyone needs this version.
