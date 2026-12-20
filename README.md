<p align="center">
  <img src="docs/images/banner.png" alt="Easy HKMP: Hollow Knight with friends" width="100%">
</p>

<h3 align="center">Play Hollow Knight together with your Steam friends.<br>No VPN. No port forwarding. No IP addresses.</h3>

<p align="center">
  <a href="https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/EasyHKMP.zip"><img src="docs/images/download.png" alt="Download Easy HKMP" width="300"></a>
</p>

<p align="center">
  Free &nbsp;·&nbsp; Windows, Steam version &nbsp;·&nbsp; Works with the newest Hollow Knight (1.5.12620) &nbsp;·&nbsp; You don't need Lumafly
</p>

<p align="center">
  <img src="docs/images/boss.webp" alt="Four players fight Hornet together" width="100%">
</p>

## Three steps to play

| 1. Install | 2. Host | 3. Join |
| --- | --- | --- |
| [Download the zip](https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/EasyHKMP.zip), extract it and double-click **Install**. It backs up your saves and sets up everything. | **Start Multiplayer > Host a game > My Steam friends**, and pick a save. | Your friend presses **Start Multiplayer > Join a Steam friend**, or types your join code. |

Everyone who plays needs Easy HKMP. [More about installing](#installing)

<p align="center">
  <img src="docs/images/join.webp" alt="You press Host a game and My Steam friends. Your friend presses Join a Steam friend and picks you. That is it." width="100%">
</p>

Already playing? Open the pause menu and press **Invite Steam friends**, or send the join code shown there.

**Updates come to you:** when a new version is out, the game tells you. Press **Update** under Start Multiplayer and start the game again. You never have to come back here.

## Fight bosses together, or each on your own

Enemies and bosses are the same for everyone: same place, same attacks, same health. Four nails, one Hornet.
Pantheons work together too. If somebody is behind, the mod brings everyone to the same boss.

Would you rather beat every boss yourself? Choose **Everyone has their own** enemies, and you still explore side by side.

## Be someone else

Twelve characters and six cloak colors are built in, drawn across the knight's animations.
Pick one when you join. Your friends see it right away and don't have to install anything.

<p align="center">
  <img src="docs/images/characters.png" alt="The twelve characters: Ember, Frostbite, Sporeling, Mossling, Foxfire, Shadeborn, Gilded, Stargazer, Honeyguard, Waxwick, Needle and Thornrose" width="100%">
</p>

You have your own skins? Drop them into the Skins folder. They are sent to your friends while you play.
Skins also work when you play alone.

## Say it without typing

Hold **G**, point at an emote and let go. Your knight acts it out.

<p align="center">
  <img src="docs/images/emotes.gif" alt="Four players show emotes: jumping for joy, love and laughing" width="100%">
</p>

## Your world, your rules

| The host chooses | |
| --- | --- |
| **One world for everyone** | Everyone plays in the host's save. It remembers each friend's charms, items and place for next time. Friends' own saves are not changed. |
| **Everyone's own save** | Everyone keeps their own progress, in the same Hallownest. |
| **Shared or own enemies** | Beat bosses as a team, or let everyone do it themselves. |
| **Shared items, Geo and Essence** | What one finds, everyone has. Or not. |
| **Co-op or PvP** | Turn on damage between players, with teams. |

You also see your friends' health and their shades, and there is a chat (**T**).
In the pause menu, the host can invite, kick, or let friends change the rules.

<p align="center">
  <img src="docs/images/skin-picker.png" alt="The skin picker" width="49%">
  <img src="docs/images/emote-wheel.png" alt="The emote wheel" width="49%">
</p>

## Installing

1. **[Download EasyHKMP.zip](https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/EasyHKMP.zip)**
2. Right-click the zip and choose **Extract All**.
3. In the extracted folder, double-click **Install** and follow the window.

If Windows shows a blue warning, click **More info**, then **Run anyway**. It appears because the installer is new and not
signed. You can read what it does in [`install.ps1`](installer/install.ps1). It backs up your saves, and installs the
[Modding API](https://github.com/hk-modding/api) and the mod.

**Updates:** when there is a new version, an **Update** button appears under Start Multiplayer. Press it, then start the game again.

## Questions

<details>
<summary><b>Do we all need the same version?</b></summary>

Yes, the same version of Easy HKMP and of Hollow Knight. The game tells you if they differ. It works with the newest version,
1.5.12620, and with 1.5.78.11833. Most testing is done on the newest.
</details>

<details>
<summary><b>Can I play with someone who has the regular HKMP?</b></summary>

No. Everyone needs Easy HKMP. If you use Lumafly, don't update or reinstall HKMP there, because that puts the regular version back.
</details>

<details>
<summary><b>What happens to my save?</b></summary>

The installer makes a copy of your saves first. When you join a friend's world, your own save files are not written to.
In the host's world, progress is saved when the host rests at a bench or quits to the menu.
</details>

<details>
<summary><b>How many can play?</b></summary>

It was tested with up to four players on one PC, and with two over Steam. Larger groups should work, but have not been tested.
</details>

<details>
<summary><b>Does it work with a controller?</b></summary>

Yes. For emotes, hold the left stick in and point with the right stick.
</details>

<details>
<summary><b>The mod is gone after Steam updated the game</b></summary>

Run the installer again.
</details>

<details>
<summary><b>Where do I change keys and what is shown?</b></summary>

Options > Mods > HKMP > Your Settings. Names, health, emotes and skins can all be turned off.
</details>

## It's new, so tell us what breaks

This is an early version, and it gets better fast. Not every boss was played to the end with friends yet. With shared enemies,
helpers from charms such as Grimmchild may only do damage for the player who entered the room first.

Something went wrong, or you have an idea? **[Open an issue](https://github.com/Connor-Kasper/EasyHKMP/issues)** and say which room
or boss it was, and who hosted. If you like it, a star helps others find it.

## Credits

Easy HKMP is a modified version of [HKMP](https://github.com/Extremelyd1/HKMP) by **Extremelyd1** and contributors, who made
multiplayer in Hollow Knight possible. The Steam connection builds on work by **sysHashira**. It is not an official HKMP
release, so please report problems here and not to them. Hollow Knight is made by Team Cherry, who have nothing to do with this mod.

- [What's different from HKMP](FORK_CHANGES.md)
- [Commands, server settings, skin folders and building](docs/HKMP.md)
- License: LGPL-2.1, like HKMP, see [LICENSE](LICENSE)

To make the zip with the builds for both versions of the game, run
`python installer/package.py REFERENCES_1.5.78 REFERENCES_1.5.12620`, each a folder with the assemblies of that version.
