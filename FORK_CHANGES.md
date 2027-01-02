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
- Fixed: players with another version than the host got no answer at all since easy3, instead of the message about it. Now
  it also works when only one of the two has easy19.
- Fixed: players with a longer name in another alphabet, such as 11 Cyrillic or 7 Chinese letters, got no answer from the
  host and could not host either.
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
  latest version when the game starts. Set `CheckForUpdates` to `false` in `HkmpMod.GlobalSettings.json` to turn that off.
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
- Sleeping enemies with a wake region (Funglings, Fungoons) no longer fall asleep and freeze next to the simulating
  player when another player walks away from them. The region wakes its enemy when anything enters it and puts it to
  sleep when anything leaves it, and other players' bodies count too: now only our own player goes through it, it only
  sleeps when no other player is still in it, and the first other player to enter or the last to leave is passed on
  like other areas that wake enemies.
- Fixed: in dream rooms (the Dream Nail room, the dreams of Failed Champion, Soul Tyrant and Lost Kin, and the Backer
  Shrine) platforms stopped appearing near a player once someone had fallen back into the room, while others stayed out
  where nobody was. Each game counted the players near a platform from messages and only showed or hid it when that
  count changed. A fall makes the player leave and enter the room again, so the room changes hands and the other copy of
  each platform is used: that copy had never been shown, but the counts said it was. Now every game decides by itself,
  each frame, for all players in the room: a platform appears while any player is in its inner area and disappears once
  no player is in its outer area, like the game does for its own player. Nothing is sent for it any more. The falling
  platforms of the Dream Nail sequence (which the game shows when it switches them on) are unchanged.
- Fixed: a player who was not next to the large door at the end of King's Pass when another player broke it got a black
  screen. The door breaking in that player's game faded the screen out for going to Dirtmouth, before the mod kept the
  player in King's Pass. Now the door just opens for them, with its sound, and only players next to it go along.
- Fixed: walking into a room of one of the big lifts (Forgotten Crossroads to the City of Tears, the City of Tears to the
  Resting Grounds) could drop the player out of the bottom of the room, where they fell forever with the camera left
  behind. The game sets "liftArrival" when a lift leaves a room with the player in it, and the lift in the next room
  takes out the player standing in it and clears it. The mod shared this value with the whole world, and the arriving
  player's clearing was never sent (a player only becomes scene host just after the room has loaded), so after anyone's
  first ride everybody else's next lift room took them as if they came by lift. It is no longer shared, values of it in
  a world or save file are ignored, and it is forgotten when the player enters a room any other way than by lift. A
  player in the world of a host who still falls out of the bottom of a room is now sent to their bench, because
  leaving and joining again brings them back where they last stood.
- Fixed: players could walk through gates that the game keeps closed until something is done, like the two gates of
  the City of Tears room Ruins2_01 that close off the lever to a shortcut until the Great Husk Sentry is killed. The mod
  lets players walk into a fight whose gates are closed, and took these locked gates for the gates of a fight. Gates
  that are closed when the room loads (22 gates in 19 rooms, among them the rooms of False Knight, Gruz Mother, Hornet,
  Soul Master, Dung Defender and Uumuu) now stay solid until they open the normal way.
- The inventory (and the map page in it) no longer pauses the game while connected. Since Hollow Knight 1.5.12620
  opening it sets the time scale to 0 and shows a blurred still picture of the screen, so the enemies of that player
  stood still (also for the others when that player was the scene host) and that player could not be hit. While
  connected the world now keeps going behind the inventory and is still drawn there, like in the pause menu and like the
  inventory of earlier game versions. Playing alone it still pauses. Because time keeps running, the hero stops when the
  inventory opens (the new game only takes away control and keeps the speed, so the hero slid on behind the menu), and
  while connected the inventory opens only when the hero is on the ground (not in the air or on a wall), as in game
  version 1.5.78. Disconnecting while the inventory is open keeps the world running until the inventory is closed.
- Fixed: some levers, gates and floors were only switched in the game of the player who hit them, like the two levers of
  the City of Tears room Ruins1_05c that open its gates. The game saves some objects under an ID or a room other than
  their own name and room (the levers in Ruins1_05c count as Ruins1_05, the lever in Ruins1_31b and the gate in
  Ruins1_31 share one key, the Fungus3_04 lever drops the Garden Slide Floor, the Hall of Gods statue cages, a Shiny
  Item in Deepnest_26b), and the mod looked them up by name and room, so it never sent them and never switched them for
  the others. The mod now uses the key the game itself saves. Worlds that already shared the Rancid Egg of Ruins1_05c or
  the Tram Pass of Deepnest_26b under the old key keep them. The gate in Ruins1_31 now also opens right away for players
  in that room when someone pulls its lever in Ruins1_31b, and the arena of Ruins1_31b (its Battle Scene v2 saves under
  Ruins1_31) is shared like the other arenas. A scan of all 501 rooms of the game also found 25 world objects the shared
  save did not know at all, now shared like the others: 20 masks that hide secret areas (Remasker, Inverse Remasker,
  Secret Mask), two breakable walls (Crossroads_27, Fungus1_12), a vine platform (Fungus1_21) and two of the grubs of
  the Collector (Ruins2_11). Each of the Collector's three bottles counts as one grub (in 1.5.78, where the game saves
  the three as one bottle, that one still counts as three).
- Fixed: a player in the world of a host saw a play time of "0m 0s" on the screen after the ending, and the game gave
  them the speedrun achievements for it (the end in under 10 and 5 hours, 100% in under 20 hours). The game only adds
  the time played when it saves, and players in a host's world never save. The play time is now that of the world: every
  player adds their time to it every 10 seconds and sends it, and the server and everyone keep the highest time, so the
  time that players play together counts once. The host's save file shows the same time, which now also counts the time
  that friends played while the host was paused. The percentage on that screen was already each player's own.
- Fixed: dream warriors attacked at once when a player came into their room with shared enemies, before anyone woke
  them with the Dream Nail: Elder Hu, No Eyes and Markoth even without the Dream Nail, Xero and Gorb once it was there
  (their part of the room only loads then). The game turns them on for a moment while the room loads to prepare them
  (AwakenChildren) and off again right after; the mod registered them in between, noted them as active and turned them
  on for the player who simulates the room, and for everyone else through the shared state. The state that the game
  gives back is noted now (also for the part of the room that loads later, which showed Xero and Gorb to the others).
  Only game version 1.5.12620 prepares them this way.
- Fixed: with shared enemies (and shared bosses), a player who did not simulate the room could not start a dream warrior fight. Their ghost went away and the
  music started, but the warrior stayed off for everyone, because only the scene host's game turns it on. Dream-nailing
  the ghost of any of the seven warriors now starts the fight in the game of every player in the room, so the scene host
  turns the warrior on and the ghost goes away for everyone, whoever woke it.
- Fixed: the switch in the Forgotten Crossroads room Crossroads_03 that opens its two gates only opened them in the game of
  the player who hit it; the others saw them open only after leaving the room. Its FSM has a name of its own ("toll
  switch") that the mod did not know as a lever, so it only took over the saved state. It now opens the gates right away
  for everyone in the room.
- Fixed: after a room was loaded again while the player was already in it (for example dying and coming back at a bench
  in the same room), that player's game ignored what the others set off there until they left the room: bridge levers
  (the two bridges in Fungus2_21), breakable objects and poles, falling stalactites, dropping platforms, cut vines,
  jelly eggs, lifeblood cocoons and some lifts. They now happen for that player too.
- Fixed: when the Hollow Knight was beaten, only one player could end the game and the others were stuck in his room.
  His body, which the player takes in to start the ending, now works in every player's own game, so each player in the
  room takes in the body and sees the cinematic and the credits of their ending (with or without Void Heart). Before,
  the other players' copy of the body followed the scene host's and stopped halfway. When the scene host dream nails
  the Hollow Knight held by Hornet, the other players in the room who have Void Heart go into the dream with them,
  instead of staying behind with a knight that waits for nobody.
  A player who comes into the room after his death still gets his body, a player who comes in while Hornet holds him
  can still dream nail him or follow, and when the scene host leaves during the hold, Hornet keeps holding him for the
  others (before, he fell out of the room).
- Fixed: Shared Items did not cover maps or the Hunter's Journal, so a player whose friend bought a map still could not open
  the map at all. Worse, the journal is picked up from the floor in the Hunter's room, and that object counted as a shared
  item: once one player took it, it was gone for the others too, but they never got the journal. Shared Items has two new
  kinds, on by default: "Maps" (the map itself, the quill, the map of each area, and the pins and markers from Iselda) and
  "Hunter's Journal". They work like the other one-time items: everyone gets them once, with the usual popup ("Found by"
  the player who got it), also players who come back later and what someone already had before the rule was on. Getting
  a map or pin also shows it on the map like Iselda's shop does. The enemies in the journal were already shared. The
  Collector's Map stays each player's own, as before.
- New: the others get a short popup when a player opens a Stag Station ("Bob opened it - you can travel there too"
  in the host's world), gets the map of an area while maps are not shared, upgrades the nail while nail upgrades are not
  shared, or frees a grub ("Grub freed (23/46)", "Freed by Bob"). With sharing on, the usual shared item popup is the
  message. Only what a player's own game does counts, not loading a save, joining, or values that arrive from others; each
  thing is told once, and the player who did it gets no popup. Grubs are counted by the server and only count when the
  player is in the room of the bottle. In other languages, the popups for Stag Stations and maps use the game's own
  words: the name of the station from the Stag's menu, and the name of the area with the game's word for map.
- New: Shared Items has a "Nail Upgrades" kind, on by default. When one player upgrades the nail at the Nailsmith, everyone's
  nail gets the same upgrade and damage ("Bob upgraded the nail - yours is upgraded too"). Only the buyer pays the Geo.
  While Pale Ore is shared too, everyone's Pale Ore for it is used up, once for each upgrade, also when two players buy
  the same one at the same moment: the game only has as much as the upgrades cost. The nail never gets worse, and
  players who come back later get it too. After the last upgrade the Nailsmith leaves his hut for everyone, like after
  his own last upgrade, so nobody gets stuck talking to him. An upgrade from another player waits while a player talks
  to the Nailsmith; when he asks whether to buy that same upgrade, the answer is no for them, so nothing is paid.
- Fixed: popups with a long text went out of the popup; the text now gets smaller.
- Fixed: a shop that was open (Iselda, Sly, Salubra, Lemm and the others) kept showing what the player had just got from
  another player through Shared Items, so it could be bought a second time. The open list is now built again without
  it. When the player is being asked whether to buy that very item, or Cornifer asks whether to buy a map that just
  arrived, the answer is no for them, so nothing is paid.
- New: what a player spends of a shared kind is now taken from everyone, not only what they pick up: relics sold to Lemm
  (with Shared Geo the Geo is still paid once), Pale Ore given to the Nailsmith (only while nail upgrades are shared
  too, otherwise everyone keeps their own for their own nail), Rancid Eggs given to Jiji or Jinn, and Simple Keys used on
  a door or the Godseeker's coffin. Everyone loses as many as that player spent, but never goes below zero, and players
  who come back later lose them too. While a player has a shop open, talks to the Nailsmith, or is being asked for a key
  or an egg, this waits until they are done. If another player just used the last one, or opened that same door, the
  answer to that question is no for them. Doors that another player opened with a key now open right away for everyone
  in the room. The others get a popup ("Bob sold it - yours is gone too").
  Picking things up still adds up as before. Masks, Vessel Fragments and notches are never taken away, like in the game.
- Fixed: after the arena in the Ancient Basin room Abyss_17 was won, its gate was closed again for anyone who came back
  into the room, the winner too, with no fight left to open it. When the room loads after the win, the game turns off
  all parts of that fight at once, its gate included, in a way the mod did not watch: it turned the gate on again once
  it knew who simulates the room. The mod now keeps such parts off, like those the game turns off one by one.
- Fixed: in Soul Master's room in the City of Tears (Ruins1_24), when a player who does not simulate the room took
  Desolate Dive after the fight, the gates of the room stayed closed for everyone, that player too, until the player who
  simulates the room took it as well. The game opens them at the end of the cutscene after taking the spell, but only in
  the game of the player who took it, and the gates are those of the player who simulates the room. Now the gates open
  for everyone when any player takes it.
- Changed: players no longer need the same HKMP add-ons. Before, one add-on that only one of them had, like HkmpPouch, kept
  the others from joining. Now an add-on works between the players who have it in the same version and is off for the
  rest. A player whose add-on is off because the host does not have it sees that in the chat.
- Fixed: a kicked player could join again right away with the same join code or from the Steam friends list. Now they can't
  come back until the host hosts again.
- Fixed: the key that players are recognized by is stored in the world of everyone they played with, so somebody could
  copy the key of a host from there and join that host's game as if they were the host. Such a connection is refused now.
- New: "Friends' Skins" in Your Settings: all, only the ones that come with the mod, or none.
- New: the join code in the pause menu is hidden until "Copy join code" is pressed, so it is not in streams and recordings.
- New: before a save slot is played, the mod keeps a copy of it, up to 10 for each slot, in the folder EasyHKMP Backups next to
  the saves. The installer's README says how to put one back.
- Changed: when nothing arrives from the other side, the game now waits 12 seconds instead of 5 before it leaves the session.
- Fixed: an empty Steam packet stayed at the front of the queue and blocked everything behind it.
- Fixed: in the fights with the Radiance and Absolute Radiance, a player who was a moment behind or joined later had no
  HUD for the whole fight. The game hides it for the intro and shows it again in a step that lasts less than a frame, and
  their game skipped that step.
- Fixed: joining these fights in a later phase. The player landed on the floor of the first phase, fell into the pit again
  and again and fell through the platforms. Now they are brought to the platforms or as far up the climb as the others
  got, without damage, the platforms carry them, and the camera follows them in both rooms.
- Fixed: when the player who simulates the Radiance leaves during a later phase, the next one keeps the platforms, the
  respawn points and the camera areas instead of falling out of the room.
- Fixed: the Radiance stood still forever when the player who simulates her died or left while a friend was already at the
  top of the climb. When a player takes over a room, all parts of every boss and enemy are now put into their current state
  before the first of them goes on, so none of them misses what another one tells it.
- Fixed: Oro and Mato start their fight over, and Mato never lands, when the player who simulates them dies or leaves.
- Fixed: Grimm had his full health again when the player who simulated him died or left. The start of a boss is no longer
  announced again on such a change, and its health stays what it was.
- Fixed: Dung Defender can be thrown out of the ground with a Desolate Dive or Descending Dark by every player, not only
  by the one who simulates the room.
- New: Linux and Steam Deck, with the Linux version of the game and with the Windows version through Proton. The installer
  install-linux.sh finds the game in all Steam libraries, copies the saves, installs the right files of the Modding API for that
  version and the mod, moves other copies of HKMP to Mods/Disabled and changes the entry of HKMP in Lumafly's list.
- Changed: on Linux, the system reports packets that nobody received. This is no longer treated as an error of the connection.
- New: the multiplayer menu, the list of players in the pause menu and all text fields work with a controller and with the
  keys of the game. On a Steam Deck and with a controller, Steam's keyboard opens for text fields.
- New: "Chat on a controller" in Your Settings, a button to open the chat. It has none at first.
- Fixed: text that was typed in the chat but not sent was sent the next time the chat was opened.
- Fixed: a text field stopped typing when the mouse left it.
- Fixed: after accepting an invite while choosing a save to host with, the game was still set to host.
- New: the rule "More Boss Health", off by default. A boss gets 50% more health for every player in its room after the first. Its
  health stays the same and the damage it takes is divided instead, so phases still start at the right moment and it follows
  the number of players during the fight. Only for shared bosses.
- New: the mod counts how many people play. It downloads a text file from the release `player-count` on GitHub once per player, and
  one for the day on days on which the player hosts or joins a game. Nothing about the player is sent. "Count Me" in Your
  Settings turns it off, and so does `CheckForUpdates`.
- New: playing together without Steam, for the game from the Microsoft Store or the Xbox app, also with people who have the Steam
  version. The host's router is asked over UPnP to pass on a port, and the join code has the IP address, the port and a random
  PIN in it. The host refuses players without that PIN, and an address after ten wrong ones. The port closes when hosting stops, and after at most an hour if the
  game crashes, on routers that can do that.
- New: the installer finds the game from the Microsoft Store and copies its saves. The mod's own copies of a save slot work with
  that version too, which does not keep its saves as normal files.
- Changed: without Steam, the menu leaves out what needs it, and the first name in it has a number, because two players with the
  same name cannot play together.
- Changed: when Steam could not connect to the host, the rest of the time was lost, because Steam only tries again when there is
  something new to send. Now the game listens to Steam's answer, tries a second time by itself and has 45 seconds for it
  instead of 30. If Steam refuses, it stops at once.
- Changed: the menu says why joining failed: Steam could not reach the host, the host's PC was reached but no game answered,
  Steam is offline, or Steam refused the account. It counts the seconds while connecting, and the message stays until the
  player does something else.
- Fixed: joining a friend through the friend list or an invite could end in nothing. If Steam does not answer within 15
  seconds or can't open the game, the menu says so. An invite that is accepted in the options, another menu or a game
  without multiplayer now joins as soon as the main menu is back, and one that is accepted while hosting gets a message.
- Fixed: when Steam could not create the lobby for friends and invites, the host did not notice it. Now the game tries again
  after 5 and 15 seconds, when the button for inviting is pressed and when Steam is connected again. If it still does not
  work, the chat tells the host to use the join code. If the code can't work either, because Steam is offline on the host's
  PC, it says that instead. These messages, and the ones about invites that are accepted during a game, wait until the chat can
  be seen, so they are not missed while the game loads, in the pause menu or in another window.
- Changed: the friend list says what to do when it is empty, and when Steam is offline.
- Fixed: a player whose connection ended right after it was made could not join that host again until they hosted again. The
  host now removes a connection that nothing was sent over after 10 seconds, or as soon as it is closed.
- Fixed: when the last data of a player arrived just after they left, the host made a new player out of it, and coming back
  did not work the first time.
- Changed: leaving the multiplayer menu stops joining. Before, the game could start later while the player did something else.
- Fixed: the cage in front of the fourth pantheon only opened for the player who opened it. The others had to leave the room and
  come back. What the others open or complete also counts for the pantheon doors right away, without loading the room again, and
  the lock that a player breaks counts for everyone, no matter who of them was in the room first.
- Fixed: a player could stay invisible for the others after changing rooms on a bad connection. When the news about a room was
  lost and sent again, it could arrive after the news about the next room, and the host then put the player in the wrong one.
- Fixed: what was sent in the moment a player joined could be lost, such as the room they are in or that someone else joined.
- Fixed: a player whose data arrived at the moment the host stopped could not join the next game of that host.
- New: an installer for Mac (`installer/install-mac.sh`), for the Steam version of the game.
- Fixed: joining could stay on "Connecting" or end without a message, for example when the host left while the friend was still
  choosing a save, when an invite was accepted during another try, or when hosting could not start.
- Fixed: when Steam created the lobby for friends and invites late, the game threw it away and asked for another one.
- Changed: when the mod can't start, the main menu says why and what to do. A missing or damaged file that is not needed for
  playing, such as a skin or a list of banned players, no longer stops it from starting.
- Fixed: the installer for Windows stopped when Steam listed a folder on a drive that is gone, and when Windows did not let it copy
  the saves to Documents. They go to the user's own folder then.
- Fixed: a player who stood under a block on a vine when another player cut the vine got stuck in the ground. The block now
  falls through a player under it, and when it has landed, that player is put on top of it.
- Changed: when the installer does not find the game, it asks for its folder instead of stopping: with a window on Windows, and
  in the terminal on Linux and Mac.
- New: EasyHKMP-manual.zip, for people who want to copy the files by hand. It has the mod for both versions of the game and the
  steps. The Modding API is not in it, the steps say where to get it.
- Fixed: bosses that wait above their arena, such as the Hive Knight, fell through the floor when the player who simulated them
  left and another player took over. Bosses also keep their speed then, and Hornet gets her needle back instead of waiting for it.
- New: local co-op for 1.5.12620 on Windows. Two people play on one computer and one screen with two controllers, or keyboard and
  controller. The hero of player 2 runs in a second, hidden copy of the game that the mod starts and ends. That copy never saves
  and does not use Steam, and only talks to the first one on the same computer. The camera shows both players.
- Fixed: a player who died in Godhome outside of a boss fight, for example by the hands of another player in the Hall of Gods,
  was brought to the place of their last dream instead of their bench. They keep their geo, like in the White Palace.
- Fixed: the kill count of the Eternal Ordeal was different for players who entered later or came back. Everyone now sees the
  count of the player who simulates the Zotes, and the Zotes keep coming when that player dies or leaves.
- Fixed: players who joined did not see the map icons of others until those moved or put on their Wayward Compass again.
- Fixed: local co-op with keyboard and one controller could not be started by a click with the mouse.
- Fixed: the gates at the Watcher Knights stayed shut although all six were dead. A player who came back to the fight, or
  joined it late, got the stage of the fight but not how many knights were left, so if they simulated the end of it, the
  number never reached zero. It is now passed on for every fight that counts its enemies, like most arenas.
- Fixed: a Watcher Knight slept for the rest of the fight if the player who simulated him left in the moment he was woken.
- Fixed: the Watcher Knights were missing for a player who came into the room through another door than the usual one, and
  could fall through the floor for the others when that player left.
- Fixed: a Mantis Petra of an arena was gone, and the arena could not be finished, if the player who simulated her left after
  she was summoned.
- Fixed: in local co-op, one controller could move both players if it was there twice, because Steam Input, DS4Windows and
  similar programs add a controller of their own that repeats the real one. Two controllers on which the same things are
  pressed at the same time now count as one.
- Fixed: in the dream with the Dream Nail, a player who came in while another was further ahead could not go on: their camera
  stayed on the first screen and the first platforms never appeared. Conversations, thrones and doors with a camera area of
  their own are no longer passed on to other players either.
- Fixed: enemies that climb around walls, such as Tiktiks and Crystal Crawlers, could come off the wall and circle on the
  spot for good when the player who ran the room left it while they turned at a corner.
- Fixed: if another mod had an error whenever the player moved, their position was not sent anymore. The others saw them
  standing still at the start while everything they did played there.
- Added: "I'm Stuck" in the pause menu brings you back to your last bench without losing geo or leaving a shade, for when a
  gate stays shut or you end up inside a wall. In a fight of Godhome it leaves the fight. `/stuck` in the chat does the same if
  the pause menu does not open.
- Local co-op needs 1.4 GB of free memory instead of 2.5 GB. The hidden copy of player 2 gives the memory back that it does
  not use, such as the pictures and sounds that it never shows or plays.
- Added: local co-op on Linux, Steam Deck and Mac. Not tried on real computers with these systems yet.
- Fixed: when a friend started the tram, or called it from a station, everyone else inside got a black screen as soon as they
  left. Everyone inside rides along now, no matter who starts it, and the door at a station is open for those who come out.
- New: "More Boss Health" can also be 100% for every extra player, not only 50%. In the chat of a server that is
  `/set doublebosshealth on`.
- New: friends can join online while two people play local co-op. "Local co-op" now asks who else can join: nobody, Steam
  friends, people with an invite, or people without Steam. The pause menu then doesn't stop the game. Everyone plays in the
  world of player 1, and items are shared with everyone.
- Fixed: after the scene that follows taking the King's Brand, the players did not see each other until they entered another
  room. The same could happen when two players entered a room at about the same time.
- Fixed: the closed gates of the Lost Kin and other dream bosses did not let a second player in. Over the internet, the gates
  of other arenas could stay shut too.
- Fixed: the map could stay open after letting go of its key. It closes by itself now.
- Fixed: a trial of the Colosseum only counted for the player who took the reward, so the next trial stayed locked for the
  others. Now it counts for everyone in the arena, and everyone gets the reward they don't have yet.
- Fixed: players did not get the achievements for bosses and other progress of a friend until they loaded a save file alone.
- Fixed: in local co-op, player 2 never showed up in a new Godseeker file. Their hidden copy waited for a button in the intro.
- Fixed: a save file with the same entry twice, or with one that is damaged, could not be hosted or used to join. The first
  entry counts now, as in the game itself, and a damaged one is left out.
- Fixed: in large rooms, enemies near one player stayed frozen until the player whose game controls the room came close, and
  only took damage. The game switches enemies on around the camera, and now the other players count for that too.
- Fixed: Cornifer wanted money for a map that a friend already got for everyone, if the player had never met him before.
- Fixed: whoever died in the Mantis Lords fight could not come back in while a friend was still fighting. The cage around
  the arena lets them in now, like the gates of the other arenas, and closes behind them.
- Fixed: Godhome fights that never ended when the player whose game controls the boss died or left at the wrong moment. Sly
  did not come back after a stun or between his phases, and the bodies of Dung Defender and Broken Vessel did not end the
  fight.
- Fixed: the gate of the Ancestral Mound stayed closed for a player who was not there when a friend killed the Elder Baldur.
  The Snail Shaman now comes to the gate for them too.
- Fixed: when a friend dropped down first in the dream of the Soul Tyrant, the floor closed above the player whose game
  controls the room, who could not follow. They can now fall through it.
- Fixed: a dark room stayed dark until the next room when a friend bought the Lumafly Lantern for both.
- If hosting does not work, the chat also says what went wrong, to send it to us.
- New: "Game Modes" in the menu of the mod, for the host. The first one is "Shared Health": everyone has the same masks, hits and
  healing count for all, no matter in which room, and when they run out, everyone dies. The player with the fewest masks sets
  the maximum. A death in a dream or in Godhome is only one for those who are there. `/set sharedhealth on` in the chat.
- New: split screen in local co-op. "Screen: Split" gives each player their own half, with their own camera, health, inventory,
  map and shops, and both can be in different rooms. Pressing both sticks brings player 2 to player 1. It needs about 2.2 GB of
  free memory, because the hidden copy of the game has to draw as well. "Shared" is one picture for both, as before.
- New game mode: "Randomizer". It mixes up 165 items: all movement abilities, spells and nail arts, the Dream Nail, keys, charms,
  mask shards, vessel fragments, relics, ore, the grubs, and what the player gets from Sly, Salubra, Leg Eater, Iselda, the
  Seer, the Grubfather, the Grey Mourner and 18 bosses. Shops ask for at most 400 Geo in it. The game can always be finished
  without tricks. What stays: the King's Brand, Unn, Defender's Crest, the rewards of the Colosseum, Nailmaster's Glory,
  Grubberfly's Elegy, Salubra's notches and blessing, maps, pins and the upgrades of the Dream Nail. Elder Baldurs can be hit
  with the nail in such a world, because the player can come to them without a spell. It only works with "Saves: Host's World",
  and only for a save that is new when the host starts with it. The host's save keeps where everything is, so it is the same
  after a break and for friends who join later. Every other save stays as it is, also when this is switched on.
  `/set randomizer on` in the chat.
- Fixed: in local co-op, player 2 always had the normal buttons on their controller. They now have the ones that are saved in the
  game for that kind of controller, and either player can change theirs in the pause menu while both are playing.
- New: player 2 in local co-op can have their own name, on the page where local co-op starts, and their own skin. The skin picker
  has a button that switches between the two players.
- New: the health and soul in the corner can come from a skin too, with `Hud.png`, `OrbFull.png` and `Liquid.png`, the names that
  Custom Knight uses. Only the player who wears the skin sees them.
- Fixed: in local co-op on a save with many masks and vessels, player 2 got up to four masks and two vessels too many, and their
  vessels did not refill their soul.
- Fixed: only the player whose game controls the room could break the thorns of Hornet in Kingdom's Edge.
- Fixed: the gates of Hornet in Greenpath stayed closed after the fight in a randomized world, and for a player who already had
  the Mothwing Cloak.
- Fixed: charms that Divine made unbreakable only went to the player who paid for them, also with shared charms on.
- Fixed: the flames of the Grimm Troupe could be counted twice, because the other players did not know that a Grimmkin was
  defeated and could defeat it again. The game only goes on with exactly three flames, so Grimm did not show up, or the way to
  the Nightmare King stayed closed. The host now counts the flames that were taken, which also repairs worlds where this
  already happened.
- Local co-op can be chosen on a Mac with CrossOver too. Nobody has tried it there yet.
- Fixed: if the player whose game controls a trial in the Colosseum of Fools died or left, the trial stopped for the others,
  because their game had the waves switched off and did not count the enemies. They go on with the same wave now, and if an enemy
  gets lost in that moment, the wave ends after a few seconds without enemies.
- Fixed: a player who came later, or came back after they died, could not get into a trial, because the gate in the lobby was
  closed for them and the gate and the wall of the arena were in their way. The gate in the lobby opens for everyone while somebody
  is in a trial and leads to the same one, and the gate and the wall let players in, but not out.
- Fixed: the player could lose control when they entered a trial with a friend.
- Fixed: a player could stay marked as dead after a death that the game did not finish. They had 1 mask and nothing could hurt
  them, and a spell or spikes froze them. The mod notices that and makes them alive again, or brings them to their bench.

This version cannot play together with the regular HKMP (2.4.3) from Lumafly. Everyone needs this version.
