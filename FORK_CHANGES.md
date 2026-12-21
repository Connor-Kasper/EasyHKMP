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
- Fixed: a skin could be downloaded twice when it was needed again while it was being stored.
- Twelve built-in characters and six cloak colors. Each player's computer draws them onto the textures of its own game, for
  all animations, so nothing has to be sent for them and no textures of the game are distributed. This includes the knight
  that arrives in dreams and pantheons, which is another object in the game.
- Skins can have their own pictures for spells (`VS.png`, `Wraiths.png` and `VoidSpells.png`, the same names as for Custom
  Knight). Friends see them too, also if they don't have the skin.
- Skins also work without a multiplayer game.
- The health masks of a built-in character have a thin colored edge and a small mark, in the own health bar and for friends.
  They are drawn onto copies of the masks of the running game.
- Each built-in character has its own crystal dash: the light has its color, and some let ice, mushrooms, plants, honeycombs,
  candles, needles or roses grow instead of crystals. These are drawn on each player's computer too.
- Friends now see the crystals of a crystal dash, also without a character.
- Fixed: Grimmchild, Weaverlings, the hatchlings of Glowing Womb and Dreamshield only hurt shared enemies for the player
  who simulates them.
- Each player sends their own hits with the nail, nail arts and spells on shared enemies, and the others apply them. The
  copies of another player's attacks no longer hit these enemies themselves: with lag they missed moving enemies, so the
  hit effects were missing and the damage was lost, or they hit twice. The hits of charm helpers now also show for everyone.
- Fixed: hits on shared enemies could be lost. A hit of another player made the enemy ignore your own hits for a moment, so
  your swing did nothing on any screen, and of two hits that landed almost together, such as the parts of a spell, only the
  first counted for the player who simulates the enemy.
- Fixed: the nail slashes and the crystal dash of a friend had the colors of the own skin instead of theirs.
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
- These enemies are shared now, which HKMP has no entry for: Failed Champion, Entombed Husks, Mossy Vagabonds, Royal
  Retainers, the infected Myla and the Zotelings of the Eternal Ordeal. Shrumelings are shared too, which had a wrong name.
- In a shared world, Grimmkin appear if any player in the room wears Grimmchild, not only the one simulating the room.
- Fixed: when a player broke the large door at the end of King's Pass, players elsewhere in King's Pass were sent to
  Dirtmouth too.
- Enemies go after the nearest player, so an attack looks aimed at the same player on every screen.
- Another player's nail does that player's damage to shared enemies, also with the beam of Grubberfly's Elegy.
- Fixed: on shared enemies, other players' spells, Flukenest, Thorns of Agony and Sharp Shadow did damage based on your own
  charms and nail instead of theirs.
- Fixed: other players' flukes burst on the caster with PvP on, their weaker spell made too many flukes, and their dung fluke
  exploded twice.
- Fixed: your nail bounced off other players' spells, Spore Shroom clouds, Thorns of Agony and Sharp Shadow.
- Progress that only the player doing it counts, such as Brumm's flame, handing flames to Grimm, freed spirits and the next
  step of characters like Bretta or Cornifer, is saved also when another player simulates the room.
- Nail arts of other players also do the right damage when someone has the charm Strength, and their Great Slash no longer
  hits twice.
- Fixed: friends in a Godseeker world had a nail without upgrades, and Void Heart cost them five notches. This is also
  repaired in worlds that exist already.
- With own enemies, attacks of other players do not hurt your enemies, and kills and bench rests only count for yourself.
- Other players can start boss fights, by walking into areas that only noticed the player controlling the enemies.
- Enemies that were killed stay dead for everyone. A rest at a bench by any player brings back those that return in the
  normal game, but not bosses.
- The host can allow players to change settings and use commands, with a button in the pause menu.
- Fixed: after /auth or /deauth in chat, the player's Game Rules menu only changed after they went to another room.
- The rule Shared Items gives everyone the items and abilities that one player finds, also players who are away. It is off by
  default and needs the host's world.
- Some items that were not saved per player in the host's world are saved now, such as the tram pass.
- The health of other players is shown above their heads and in a list, with the masks of the game's own health bar. Each player chooses where, and the host can turn it
  off for everyone.
- The names, masks and emotes above players who stand close are stacked instead of drawn over each other, masks that need
  two lines are split evenly, and all of it hides with the game's HUD, so it is no longer drawn over menus such as the
  bindings of a pantheon. The list of players at the top left also fades with the white and black fades of the game.
- Fixed: your own name could float too high after joining again without restarting the game.
- The pause menu shows the own skin at the top left. Clicking it opens the skin picker.
- The skin can be changed in a pantheon too, for example at its benches. Only in the room of a boss fight in Godhome it
  can't, because the fight can begin at any moment while the game goes on behind the picker.
- Players who join a host's world for the first time start a new game at King's Pass. With the rule Start Next to the Host,
  which only the host can change, they start where the host last stood still in that room, or else at the host's
  bench.
- Shared Items opens a page where each kind of item is shared or not on its own: movement abilities, spells, nail arts,
  Dream Nail, charms, masks and soul vessels, charm notches, keys and key items, relics, pale ore and rancid eggs. The rule
  shows All, Some or Off. Rules saved before share every kind if Shared Items was on, and nothing if it was off.
- Shared Items also gives mask shards, vessel fragments and what was bought from Sly, Salubra or the Seer before the rule (or
  its kind) was turned on or before a player joined. Before, only what was found while the rule was on counted. This
  applies to worlds from easy11 on: in a world carried over from easy10 where Shared Items was already on, a player who
  had already joined there may not get the mask shards and vessel fragments that were taken before.
- Joining players see the host's rules in Game Rules and can only change them if the host allows it. The multiplayer
  menu has one back button.
- Emotes, on a wheel that is open while a key or controller button is held. The host can turn them off.
  The knight acts them out until the player moves or is hurt.
- Fixed: a player who left in the first room of the game, before its opening credits were shown, could not move after
  joining again.
- The check for changed progress in each frame is much faster and hardly creates garbage, which made the game stop for a
  moment about once a minute.
- The multiplayer menu shows when a newer version is on GitHub, and can install it. For this, the mod asks GitHub for the
  latest version when the game starts. Set `CheckForUpdates` to `false` in `HKMP.GlobalSettings.json` to turn that off.
- Players who share bosses stay together in a pantheon. A player who enters a pantheon that others are already further in
  (also after dying) starts right in the room of the player who is furthest, with the bindings they chose. A player who
  is behind in a pantheon goes straight to that room in one step, instead of every room in between ending by itself one
  after the other. Rest rooms never end by themselves, and a player who is in a rest room is joined there.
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
- Fixed: shared bosses could stand or move differently for the player who doesn't simulate them. An animation that the game
  stopped, paused or started again from a given frame kept playing for the others (Flukemarm kept moving in her idle pose),
  and positions were sent before the game had put the boss in place in that frame (the defeated God Tamer flickered and
  sank into the floor). The exact frame is also kept when another player takes over a boss, and a pose that stood still
  no longer starts moving again for the others then.
- Fixed: after another player took over the enemies of a room, enemies that were spawned during the fight could no longer
  be turned on or off by the game, and some actions of a boss that was still waiting when the room loaded (Grimm) could
  be applied to another action for the others.
- Fixed: shared enemies could be drawn differently for the player who doesn't simulate them. Their layer and depth are
  sent now (a Watcher Knight stayed on its sleeping layer, the nails of the Radiance and the summons of the Vengefly King
  had another depth), a copy keeps the scale of the scene host's enemy (the Enraged Guardian faced the other way), the
  children of enemies face the same way (the spikes of Grimm), spawned enemies start with the right scale, and two scale
  changes in one packet no longer lose the first.
- Fixed: an enemy or attack that turned around right after changing size could keep the old size for the other players.
- Fixed: enemies and attacks that bosses make during a fight were missing or different for the players who don't
  simulate them: the Primal Aspids and Armoured Squits of the Collector in Godhome, the jellyfish of Uumuu, the dung balls
  of White Defender, the nails of Markoth and the turning of his shield, which also appeared twice. Flukefeys that Flukemarm
  sends again could no longer be hit by those players.
- Fixed: parts of a shared boss could look different for the player who doesn't simulate it. The animations of parts are
  now the same for everyone, also for a player who enters during the fight (the vines of Flukemarm stayed calm), and parts
  are matched by name when the copy of a boss lacks some, so their visibility is shared again (the silhouette of Soul
  Tyrant stayed visible).
- Fixed: a player who entered a room during a boss fight could see a part of the boss that was already gone for the
  others, such as an attack that had ended, and missed the newest roar or effect when the boss had done a lot in the
  last seconds.
- Fixed: an enemy could come back to life for a player after it had died, when a late or resent health arrived. Health
  and death now carry how often the enemy came back (Flukefeys that Flukemarm sends again still come back).
- Fixed: when the scene host left during a fight, the new scene host reset the animations of boss parts (the vines of
  Flukemarm calmed down).
- Fixed: the fireballs of Troupe Master Grimm could stand still as one image for the other player in a later fight. An
  object that the game takes again from its pool already plays its animation before it becomes a shared enemy, so that
  animation was never sent; it is sent now when the scene host starts simulating it.
- Fixed: the staff that False Knight and Failed Champion throw when they die flew without spinning for the other
  player and lay somewhere else, the other way around; the spin is now shared. Effects that a boss makes and then
  carries along keep their place on it for everyone (the roar of Dung Defender came out of his belly).
- Fixed: when the Crystal Guardian or Enraged Guardian was killed during his laser, the laser stayed on the other
  players' screens until they left the room. Parts that the copy of an enemy takes out of itself at the start now go
  away when the copy is destroyed.
- Fixed: every dung ball of Dung Defender made an error in the log of the other players (SpinSelfSimple without the
  Rigidbody2D that the copy of an enemy has removed). The copy no longer keeps that component.
- Fixed: a player who dropped out while joining (accepted, but gone before the connection was finished) stayed on the
  server as a ghost: the others kept seeing them, the same name could not join again ("Username already in use"), and
  shared doors and levers threw an error on the server. Such a player is now removed like one who timed out. The
  server also forgets the enemies of a session when hosting stops, so hosting again in the same game run no longer
  shows enemies dead or damaged from the last session to the players who come into the room later.
- Fixed: when a tracked part of an enemy (a boss part) changed and was destroyed right after, its visibility was sent
  every frame for the rest of the room and the other players' copy of that part switched on and off. A destroyed part
  now counts as hidden, so its state is sent once and players who come in later get it too.
- Fixed: two update packets sent at the same moment (an overlapping send tick during a stutter, or the last packet when
  leaving) could get the same sequence number. The other side then dropped the important data of one of them for good.
  Stamping, registering and increasing the number now happen in one step, and a send tick waits out the previous one.
- Fixed: since easy12, the dirt trail of Dung Defender was missing for everyone, even for the player who simulates the
  fight, so nobody could see where he was under the ground. Preparing the copy of his corpse runs its first state, which
  sends "DUNG DEFENDER DEFEAT" to the room; the events that held-back enemies miss when a room is entered were noting
  that one too and gave it to the trail, which then turned itself off. Events that the mod sends while it prepares a
  copy are no longer noted (such events were also noted for Broken Vessel, "STOP SPAWN", the spikes of Troupe Master
  Grimm, "BOSS AWAKE", and Grey Prince Zote, "ZOTE KILLED").
- Fixed: the Enraged Guardian (and the Crystal Guardian) noticed the nearest player, but turned to the scene host's own
  player and shot his laser that way, so the player fighting him saw the lasers go out behind the boss. Enemies that find
  the player through the game's global "Hero" variable (also Lost Kin and the Watcher Knights) now get a copy of it of
  their own, which follows the player they go after like their other variables already did.
- Fixed: a player who caught up with the others in a pantheon (who entered later, or died and entered again) saw only
  the time since they entered on its end screen. They now take over the time of the run of the players they join (the
  longest, if several), so everyone ends with the time of the whole run. Alone, or without shared bosses, the time is the
  game's own. The game saves no times, only which pantheons were completed, so no record changes.
- Fixed: enemies that wait until a player comes close (Massive Moss Charger after burrowing, and every enemy with an
  alert range) could stop noticing anyone while another player was in the room. The simulating player overwrote the
  game's own "player in range" flag every quarter second with a check of only the players' centre point, and the game
  only sets that flag again when someone enters or leaves the range. Now the flag is only ever switched on for other
  players (when their body touches the range) and only switched back off if the mod itself switched it on. Ranges that
  an enemy moves out of itself (Massive Moss Charger's range under the ground) are now found through its FSM, so other
  players can wake it too. The game's own range code only sees the simulating player's own colliders: before, another
  player walking out of a range (on enemies with a rigidbody, like Brooding Mawlek's arms and most husks) made the enemy
  forget the simulating player standing in it. Line of sight no longer looks for the simulating player across the room
  just because another player is in the range.
- Easy HKMP now also works for players who have the regular HKMP from Lumafly. Lumafly put the regular HKMP back over
  Easy HKMP when "Update all" was clicked or an HKMP add-on was installed, once its list has a newer HKMP. The installer
  (and the mod at each start, when Lumafly is closed and manages this game) now writes Easy HKMP down in Lumafly's list
  of mods (InstalledMods.json, a backup is kept) as a custom version of HKMP, Lumafly's own way of keeping one, so only
  clicking Update, Reset or Reinstall on HKMP itself replaces it. HKMP add-ons keep working with it, because it is still
  called HKMP. With a second copy of HKMP in another folder of Mods, the Modding API started neither ("Duplicate mod
  detected"): the installer now moves such copies to Mods\Disabled, and the title screen tells players with such a copy
  what to do.

This version cannot play together with the regular HKMP (2.4.3) from Lumafly. Everyone needs this version.
