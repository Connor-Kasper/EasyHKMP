# About HKMP

This is the text of the original [HKMP](https://github.com/Extremelyd1/HKMP) README, with the parts about skins updated. Its parts about
connecting and port forwarding do not apply to Easy HKMP, see [its own page](../README.md).

## Usage
The main interface of the mod can be found in the pause menu in-game.
There is an option to host a game on the entered port and an option to join a game at the entered address and entered port.
Playing multiplayer with people on your LAN is straightforward, but playing over the internet requires some extra work.
Namely, the port of the hosted game should be forwarded in your router to point to the device you are hosting on.
Alternatively, you could use software to facilitate extending your LAN, such as [Hamachi](https://vpn.net).

The interface can also be hidden by pressing a key-bind (`right ALT` by default). This key-bind can be changed in the config for the mod, which can be found at the following locations depending on OS:

- **Windows**: `%appdata%\..\LocalLow\Team Cherry\Hollow Knight\HkmpMod.GlobalSettings.json`
- **Mac**: `~/Library/Application Support/unity.Team Cherry.Hollow Knight/HkmpMod.GlobalSettings.json`
- **Linux**: `~/.config/unity3d/Team Cherry/Hollow Knight/HkmpMod.GlobalSettings.json`

The key-binds are stored in keycode form, please consult [this list](https://gist.github.com/Extremelyd1/4bcd495e21453ed9e1dffa27f6ba5f69) for all possible keycode options.

In addition to the pause menu UI, there is a chat window that allows users to enter commands.
The chat input can be opened with a key-bind (`T` by default), which feature the following commands:
- `connect <address> <port> <username>`: Connect to a server at the given address and port with the given username.
- `host <start|stop> [port]`: Start a server on the given port or stop an existing server.
- `list`: List the names of the currently connected players.
- `stuck` (or `bench`): Go back to your last bench if you are stuck, like "I'm Stuck" in the pause menu.
- `set <setting name> [value]`: Read or write a setting with the given name and given value. For a list of possible
  settings, see the section below.
- `announce <message>`: Broadcast a chat message to all connected players.
- `kick <auth key|username|ip address>`: Kick the player with the given authentication key, username or IP address.
- `ban <auth key|username>`: Ban the player with the given authentication key or username. If given a username, will only
  issue the ban if a user with the given username is currently connected to the server.
- `unban <auth key>`: Unban the player with the given authentication key.
- `banip <auth key|username|ip address>`: Ban the IP of the player with the given authentication key, username or IP address.
  If given an auth key or a username, will only issue the ban if a user with the given auth key or username is currently
  connected to the server.
- `unbanip <ip address>`: Unban the IP of the player with the given IP address.

### Authentication/authorization
Each user will locally generate an auth key for authentication and authorization.
This key can be used to whitelist and authorize specific users to allow them to join
the server or execute commands that require higher permission.

- `whitelist [args]`: Manage the whitelist with following options:
  - `whitelist <on|off>`: Enable/disable the whitelist.
  - `whitelist <add|remove> [name|auth key]`: Add/remove the given username or auth key to/from 
  the whitelist. If given a username that does not correspond with an online player, the username will be
  added to the 'pre-list'. Then if a new player with a username on this list will login, they are automatically
  whitelisted.
  - `whitelist <clear> [prelist]`: Clear the whitelist (or the pre-list if `prelist` was given as argument).
- `auth [name|auth key]`: Authorize the online player with the given username or auth key.
- `deauth [name|auth key]`: De-authorize the online player with the given username or auth key.

### Standalone server
It is possible to run a standalone server on Windows, Linux and Mac.
The latest executable of the server can be found on the [releases page](https://github.com/Extremelyd1/HKMP/releases).
For Linux and Mac, the server can be run with [Mono](https://www.mono-project.com) installed.
After installing Mono, the same executable can be run using `mono HKMPServer.exe <port>`.
Currently, the only command-line argument is the port that the server should be hosted on.

Alternatively, a Docker image is available on [DockerHub](https://hub.docker.com/r/maximalmax90/hkmpserver) (courtesy of [maximalmax90](https://github.com/maximalmax90)).

The server will read/create a settings file called `serversettings.json`, which can be changed to alter the default startup settings of the server.
Alternatively, settings can be changed by running the settings command on the command line.
In addition to the commands described above, the standalone server also has the following commands:
- `exit`: Will gracefully exit the server and disconnect its users.

### Settings
There are a lot of configurable settings that can change how the mod functions.
The client settings are available in the pause menu UI of the mod, while the sever
settings can be changed with the settings command.

#### Client settings
The client settings contain the following entries:
- **Team Selection**: Allows the player to change their current team.
  This setting can only be changed when it is enabled server-side.
- **Skins**: Opens a page for choosing and adding skins, see [Skins](#skins).
  In a multiplayer game, this only has effect if skins are enabled on the server.
- **Display ping**: Whether a ping display is enabled in the top-left side of the in-game screen.
  This will display the current RTT (round trip time) of the client-server connection.

#### Server settings
This section contains the settings for the server. These values can be read and modified by the `set` command described above.
All names for the settings are case insensitive, but are written in case for clarity.
- `IsPvpEnabled`: whether player vs. player damage is enabled.
  - Aliases: `pvp`
- `IsBodyDamageEnabled`: whether contact damage is enabled, namely when player models touch, both of them will be damaged.
  This only has effect if PvP is also enabled.
  - Aliases: `bodydamage`
- `AlwaysShowMapIcons`: whether player's map locations are always shared on the in-game map.
  - Aliases: `globalmapicons`
- `OnlyBroadcastMapIconWithWaywardCompass`: whether a player's map location is only shared when they have the Wayward Compass charm equipped.
  Note that if map locations are always shared, this setting has no effect.
  - Aliases: `compassicon`, `compassicons`, `waywardicon`, `waywardicons`
- `DisplayNames`: Whether overhead names should be displayed.
  - Aliases: `names`
- `TeamsEnabled`: Whether player teams are enabled.
  Players on the same team cannot damage each other.
  Teams can be selected from the client settings menu.
  - Aliases: `teams`
- `AllowSkins`: Whether player skins are allowed.
  If disabled, players will not be able to use a skin on the server, nor will it be transmitted to other players.
  - Aliases: `skins`
- `AllowParries`: Whether Nail slashes and Nail Arts can be parried. Only applicable when `IsPvpEnabled` is true.
  - Aliases: `parries`

The rest of the settings contain entries for damage values of most PvP enabled spells and abilities.
Setting them to a value of `0` will completely disable the damage.
Following is a list of the setting names for these along with their aliases in the parentheses:
- `NailDamage` (`naildmg`)
- `GrubberflyElegyDamage` (`elegydmg`)
- `VengefulSpiritDamage` (`vsdmg`, `fireballdamage`, `fireballdmg`)
- `ShadeSoulDamage` (`shadesouldmg`)
- `DesolateDiveDamage` (`desolatedivedmg`, `ddivedmg`)
- `DescendingDarkDamage` (`descendingdarkdmg`, `ddarkdmg`)
- `HowlingWraithDamage` (`howlingwraithsdamage`, `howlingwraithsdmg`, `wraithsdmg`)
- `AbyssShriekDamage` (`abyssshriekdmg`, `shriekdmg`)
- `GreatSlashDamage` (`greatslashdmg`)
- `DashSlashDamage` (`dashslashdmg`)
- `CycloneSlashDamage` (`cycloneslashdmg`, `cyclonedmg`)
- `SporeShroomDamage` (`sporeshroomdmg`)
- `SporeDungShroomDamage` (`sporedungshroomdmg`, `dungshroomdmg`)
- `ThornOfAgonyDamage` (`thornsofagonydamage`, `thornsofagonydmg`, `thornsdamage`, `thornsdmg`)
- `SharpShadowDamage` (`sharpshadowdmg`)

### Skins
Skins can be installed by dropping a folder into the skins directory (`<steam>/Hollow Knight/hollow_knight_Data/Managed/Mods/HKMP/Skins`).
If this directory structure is not present yet, it should be generated once you have launched the game at least once with HKMP installed.
This folder can be named anything, but the files should be texture sheets that Hollow Knight also normally uses.
The folder needs at least a `Knight.png`, and can also have a `Sprint.png`, and a `DreamArrival.png` for the moment in which you arrive in a dream or a pantheon. Only you see that one. It can also have a `VS.png`, a `Wraiths.png` and a `VoidSpells.png` for the spells and the healing, which your friends see too. With a `Hud.png`, an `OrbFull.png` and a `Liquid.png`, the health and soul in the corner change as well, but only for you. Skins that are one folder deeper are found too.
You can also drop a zip file with a skin in there, it is unpacked when the game starts or when you press `Reload Skins`.

The menu of the mod has a page for this under `Your Settings`, `Skins`. It opens the folder, reads it again after you added skins, and lets you choose a skin by name.
The choice is used in every game from then on.

Skins also work when you play alone: open the skin picker from the pause menu, or choose a skin on that page.
The skin picker opens by itself when you enter a multiplayer world. It shows twelve built-in characters, six cloak colors and your own skins, and has four slots for presets.
It can be turned off in the picker itself or on the same page, which can also open it later. It doesn't open near enemies or in a pantheon.

Other players see your skin even if they don't have it: they receive it through the host while you play, which can take a few minutes for large skins.
Until then, they see the default knight. Received skins are kept in the `SkinCache` folder next to the `Skins` folder, which holds at most 400 MB.
Skins can be up to 64 MB and 4096 x 4096 pixels to be sent. Larger ones are only seen by players who have the same skin in their own `Skins` folder. The host can turn all of this off with the rule for skins.

Each skin folder also gets an `id.txt` file with the ID of the skin on your computer, which add-ons use.

## Contributing
There are a few ways you can contribute to this project, which are all outlined below.
Please also read and adhere to the [contributing guide](https://github.com/Extremelyd1/HKMP/blob/master/CONTRIBUTING.md).

### Github issues
If you have any suggestions or bug reports, please leave them at the [issues page of Easy HKMP](https://github.com/Connor-Kasper/EasyHKMP/issues), not with the HKMP team.
Make sure to label the issues correctly and provide a proper explanation.
Suggestions or feature requests can be labeled with "Enhancement", bug reports with "Bug", etc.

## Build instructions
### Client mod
The HKMP mod can also be built from scratch.
This requires a few dependencies from the Hollow Knight game and the modding API.
Namely, the following assemblies are needed from **the modding API**:
- `Assembly-CSharp.dll (modified by the modding API)`
- `MMHOOK_Assembly-CSharp.dll`
- `MMHOOK_PlayMaker.dll`
- `MonoMod.Utils.dll`

And the following assemblies are needed from **the Hollow Knight game/Unity**:
- `PlayMaker.dll`
- `UnityEngine.AudioModule.dll`
- `UnityEngine.CoreModule.dll`
- `UnityEngine.dll`
- `UnityEngine.ImageConversionModule.dll`
- `UnityEngine.InputLegacyModule`
- `UnityEngine.ParticleSystemModule.dll`
- `UnityEngine.Physics2DModule.dll`
- `UnityEngine.TextRenderingModule.dll`
- `UnityEngine.UI.dll`
- `UnityEngine.UIModule.dll`

For Hollow Knight 1.5.12620 also `MMHOOK_TeamCherry.TK2D.dll` (modding API), `TeamCherry.TK2D.dll`,
`TeamCherry.Localization.dll` and `Unity.TextMeshPro.dll`.

All the files above can be found in the following directory based on your operating system (and might vary depending on installation):
- **Windows**: `C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight\hollow_knight_Data\Managed`.
- **Mac**: `~/Library/Application Support/Steam/steamapps/common/Hollow Knight/hollow_knight.app/`, then click "open package contents" and `content -> resources -> data -> managed`
- **Linux**: `~/.local/share/Steam/steamapps/common/Hollow Knight/hollow_knight_Data/Managed`

With these assemblies handy (either in their original Hollow Knight directory or moved somewhere else) 
you should copy and rename the `HKMP/LocalBuildProperties_example.props` file to `HKMP/LocalBuildProperties.props`
and fill the paths in it to your locally used paths.
After this the source code can be compiled into a DLL, and you should be good to go!

### Standalone server
The standalone server can also be built from scratch.
There are technically two dependencies for the server:
- The built HKMP mod DLL (`HKMP.dll`)
- The Newtonsoft JSON library DLL (`Newtonsoft.Json.dll`)

The HKMP mod DLL is linked from the Release directory of the mod project and does not have to be manually copied.
The Newtonsoft JSON library, however, can be found in your modded Hollow Knight installation as denoted above.
This DLL should be placed in the `HKMPServer/Lib/` directory and will be embedded together with the HKMP DLL
during the build process.

Make sure to first build the HKMP mod before building the server to ensure the latest version is embedded.

## Patreon
If you like this project and are interested in its development, consider becoming a supporter on
[Patreon](https://www.patreon.com/Extremelyd1). You will get access to development posts, sneak peeks
and early access to new features. Additionally, you'll receive a role in the Discord server with access
to exclusive channels.

## Copyright and license
HKMP is a game modification for Hollow Knight that adds multiplayer.  
Copyright (C) 2023  Extremelyd1

    This library is free software; you can redistribute it and/or
    modify it under the terms of the GNU Lesser General Public
    License as published by the Free Software Foundation; either
    version 2.1 of the License, or (at your option) any later version.

    This library is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
    Lesser General Public License for more details.

    You should have received a copy of the GNU Lesser General Public
    License along with this library; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301
    USA
