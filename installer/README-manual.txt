EASY HKMP, MANUAL INSTALL

This is for when the installer doesn't work for you, or if you'd rather copy the files yourself.
Everybody else: EasyHKMP.zip is easier, it does all of this for you.
https://github.com/Connor-Kasper/EasyHKMP

BEFORE YOU START
Close the game and copy your saves somewhere safe. This is where they are:
  Windows: %USERPROFILE%\AppData\LocalLow\Team Cherry\Hollow Knight
           (press Win+R, paste that and press Enter)
  Linux:   ~/.config/unity3d/Team Cherry/Hollow Knight
  Steam Deck and Linux with Proton:
           ~/.local/share/Steam/steamapps/compatdata/367520/pfx/drive_c/users/steamuser/AppData/LocalLow/Team Cherry/Hollow Knight
  Mac:     ~/Library/Application Support/unity.Team Cherry.Hollow Knight

1. FIND THE MANAGED FOLDER
In Steam, right-click Hollow Knight and choose Manage > Browse local files. From there, open:
  Windows, Linux and Steam Deck: hollow_knight_Data, then Managed
  Mac: right-click hollow_knight.app > Show Package Contents, then Contents/Resources/Data/Managed
Leave that folder open, everything goes in there.

2. CHECK YOUR VERSION OF THE GAME
The main menu shows it in a corner. If Steam keeps your game up to date, it's 1.5.12620. The mod works with that one
and with 1.5.78.11833. If you have another one, update the game or choose one of these two in Steam: right-click
Hollow Knight > Properties > Game Versions & Betas.

3. GET THE MODDING API
The mod needs it. I didn't put it in here, so please get it from its own page:
  for 1.5.12620:    https://github.com/hk-modding/api/releases/tag/1.5.12620-78
  for 1.5.78.11833: https://github.com/hk-modding/api/releases/tag/1.5.78.11833-77
Download the zip with windows, linux or macos in its name. On a Steam Deck or Linux, take windows if the game runs through
Proton (then there is a hollow_knight.exe in the game folder).
Extract it and copy all the files into the Managed folder. Say yes when it asks to replace files.

4. COPY THE MOD
In this download, open the folder with your version of the game, then Mods. Copy the HKMP folder from there into the
Mods folder in Managed. No Mods folder there yet? Then make one.
It should look like this: Managed/Mods/HKMP/HKMP.dll
If you have the regular HKMP in another folder in Mods, take that one out. With two of them, neither starts.

5. START THE GAME
It worked if the main menu says "Modding API" in the top left, with HKMP in the list below it, and there is a
Start Multiplayer button. Only the Modding API and no HKMP? Then look at step 4 again. Nothing at all? Step 3.

UPDATES
You don't have to do this again for a new version of the mod. Press Update under Start Multiplayer when it shows up.
Only when Steam updates the game itself, the Modding API is gone. Then do steps 2 to 4 again.

REMOVE IT
Delete Managed/Mods/HKMP. To get rid of the Modding API too, right-click Hollow Knight in Steam > Properties >
Installed Files > Verify integrity of game files. If you use other mods, leave the Modding API there, they need it.

If you get stuck, tell me where: https://github.com/Connor-Kasper/EasyHKMP/issues
This is a modified version of HKMP by Extremelyd1 and contributors (LGPL-2.1), not an official release. The licences are in
the HKMP folder.
