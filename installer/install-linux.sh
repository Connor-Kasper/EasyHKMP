#!/usr/bin/env bash
# Installs Easy HKMP and the Hollow Knight Modding API (Linux and Steam Deck, Steam).
# It works with the Linux version of the game and with the Windows version that Steam runs through Proton.
# It copies your saves to Documents first. Then it changes the game's Managed folder, and if you use Lumafly, the entry of
# HKMP in its list. It never needs sudo.
#
# Use it from the extracted EasyHKMP.zip, or without downloading anything first:
#   curl -fsSL https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/install-linux.sh | bash
# On a Steam Deck, EasyHKMP-Linux.desktop does the same with a double-click. Firefox adds .download to its name, which has to
# be removed first.
# Run it again if you change the Compatibility setting of the game in Steam, because the two versions need other files.
# If it does not find the game, it asks for the folder. You can also add it: ./install-linux.sh "/path/to/Hollow Knight"

APP_ID=367520
RELEASE_URL='https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/EasyHKMP.zip'
SCRIPT_URL='https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/install-linux.sh'
API_URL='https://github.com/hk-modding/api/releases/download'

# The versions of the game that the mod works with, the newest one first. The newest one is what Steam installs by itself.
# game version | folder of the mod | release of the Modding API | file name | SHA-256 for Linux | SHA-256 for Windows
VERSIONS=(
    '1.5.12620|HKMP-1.5.12620|1.5.12620-78|moddingapi.v78|785d87e8e38dace4ea5e2902dfc5d75109e5472f31bd1ca44c4c07361d7c3610|2215288bdff23f2cd5df4df1af81da09238c67bef4318ea61bc132523d19b4f0'
    '1.5.78.11833|HKMP|1.5.78.11833-77|moddingapi.v77|5d2327d76b2c48e2694e43e90689d867eaa9ac1d9e6fd2998c93087de7b61ddb|bc9f0db3d0916b05cd5a2420bb602fb1b239ce3ff6c289fd84bffb682fb8f1d6'
)

# Empty if this comes from a pipe
SCRIPT=${BASH_SOURCE[0]:-}

if [ -t 1 ]; then CYAN=$'\e[36m' GREEN=$'\e[32m' RED=$'\e[31m' YELLOW=$'\e[33m' PLAIN=$'\e[0m'; else CYAN='' GREEN='' RED='' YELLOW='' PLAIN=''; fi

step() { printf '\n%s> %s%s\n' "$CYAN" "$1" "$PLAIN"; }
hint() { printf '%s%s%s\n' "$YELLOW" "$1" "$PLAIN"; }
fail() { printf '\n%sNot installed: %s%s\n' "$RED" "$1" "$PLAIN" >&2; exit 1; }
has() { command -v "$1" > /dev/null 2>&1; }
sha256() { sha256sum < "$1" | cut -d ' ' -f 1; }

download() { # URL FILE
    if has curl; then curl -fL --retry 2 --connect-timeout 20 -sS -o "$2" "$1"
    elif has wget; then wget -q --tries=3 --timeout=20 -O "$2" "$1"
    else fail 'Neither curl nor wget is installed. Install one of them and try again.'; fi
}

extract() { # ZIP FOLDER
    if has unzip; then unzip -q -o "$1" -d "$2"
    elif has bsdtar; then bsdtar -xf "$1" -C "$2"
    elif has python3; then python3 -I -m zipfile -e "$1" "$2"
    else fail 'No program that can open zip files was found. Install unzip and try again.'; fi
}

# Copies files into a folder of the game. They get their real names only after all of them are there, so that a full disk or a
# closed window never leaves half a file. The last one also changes last.
NEW=.easyhkmp-new
replace_files() { # FOLDER FILES
    local folder=$1 file
    shift
    for file in "$@"; do
        { cp -- "$file" "$folder/${file##*/}$NEW" && cmp -s -- "$file" "$folder/${file##*/}$NEW"; } || return 1
    done
    sync -f -- "$folder" 2> /dev/null
    for file in "$@"; do
        mv -f -- "$folder/${file##*/}$NEW" "$folder/${file##*/}" || return 1
    done
}

# Prints the first value of a key in one of Steam's text files
steam_value() { # KEY FILE
    sed -nE 's/^[[:space:]]*"'"$1"'"[[:space:]]+"([^"]*)".*$/\1/Ip' "$2" | head -n 1
}

# Prints the folders where Steam can be: the normal one, Flatpak and Snap
steam_folders() {
    printf '%s\n' "$HOME/.local/share/Steam" "${XDG_DATA_HOME:-$HOME/.local/share}/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" \
        "$HOME/.steam/debian-installation" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" \
        "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" "$HOME/snap/steam/common/.local/share/Steam"
}

# Prints the folders where Steam keeps games, each one once. Games can be in other places too, such as an SD card
steam_libraries() {
    local steam list library
    while IFS= read -r steam; do
        [ -d "$steam" ] || continue
        printf '%s\n' "$steam"
        for list in "$steam/steamapps/libraryfolders.vdf" "$steam/config/libraryfolders.vdf"; do
            [ ! -f "$list" ] || sed -nE 's/^[[:space:]]*"path"[[:space:]]+"([^"]*)".*$/\1/p' "$list"
        done
    done < <(steam_folders) | while IFS= read -r library; do
        # Several of these are links to the same folder
        [ ! -d "$library/steamapps" ] || readlink -f -- "$library"
    done | awk '!seen[$0]++'
}

# Prints the Steam manifests of the game: normally one, but there can be two copies of Steam
find_manifests() {
    local library
    while IFS= read -r library; do
        [ ! -f "$library/steamapps/appmanifest_$APP_ID.acf" ] || printf '%s\n' "$library/steamapps/appmanifest_$APP_ID.acf"
    done < <(steam_libraries)
}

# Prints the folder of the game that a manifest belongs to
game_folder() { printf '%s\n' "${1%/*}/common/$(steam_value installdir "$1")"; }

# Whether this is the folder of the game
is_game() { [ -f "$1/hollow_knight_Data/Managed/Assembly-CSharp.dll" ]; }

# Changes a path as somebody types it or pastes it into a real one. Dragging a folder into the terminal adds quotes or backslashes
clean_path() { # TEXT
    local path=$1
    path=${path#"${path%%[![:space:]]*}"}
    path=${path%"${path##*[![:space:]]}"}
    case $path in
        \'*\' | \"*\") path=${path#?} path=${path%?} ;;
        *\\*) [ -e "$path" ] || path=$(printf '%s\n' "$path" | sed 's/\\\(.\)/\1/g') ;;
    esac
    case $path in
        # A copied file. It has %20 instead of a space
        file://*) path=${path#file://} && printf -v path '%b' "${path//%/\\x}" ;;
        '~') path=$HOME ;;
        '~/'*) path=$HOME/${path#??} ;;
    esac
    printf '%s\n' "$path"
}

# Prints the game folder for what the player chose: that folder, one above it, the game's program or a folder inside the game.
# Prints several if there is more than one copy of the game in it
resolve_folder() { # PATH
    local folder up game
    [ -e "$1" ] || return 0
    folder=$(readlink -f -- "$1")
    [ -d "$folder" ] || folder=${folder%/*}
    up=$folder
    while [ -n "$up" ]; do
        if is_game "$up"; then
            printf '%s\n' "$up"
            return 0
        fi
        up=${up%/*}
    done
    # Also if it is a folder where Steam keeps games
    for game in "$folder"/*/ "$folder"/common/*/ "$folder"/steamapps/common/*/; do
        ! is_game "${game%/}" || printf '%s\n' "${game%/}"
    done
}

# Lets the player type the folder of the game until it is the right one
ask_folder() {
    local answer path found
    step 'I could not find Hollow Knight by myself'
    if ! { : < /dev/tty; } 2> /dev/null; then
        fail "Install Hollow Knight in Steam first. If you have it already, add its folder:
  curl -fsSL $SCRIPT_URL | bash -s -- \"/path/to/Hollow Knight\""
    fi
    echo 'If you have the game, type or paste the path of its folder.'
    echo 'To find it in Steam: right-click Hollow Knight, then Manage > Browse local files.'
    echo "If you don't have it yet, install it in Steam first. If it is on an SD card, put the card in and run this again."
    while :; do
        printf '\nPath of the folder (or just press Enter to stop): ' > /dev/tty
        answer=''
        read -r answer < /dev/tty || [ -n "$answer" ] || answer=''
        path=$(clean_path "$answer")
        if [ -z "$path" ]; then
            printf '\nStopped. Nothing was installed or changed.\n'
            exit 1
        fi
        found=$(resolve_folder "$path")
        case $found in
            '')
                hint "Hollow Knight is not in this folder: $path"
                echo 'The right one has the folder hollow_knight_Data in it. Try again.' ;;
            *$'\n'*) hint "There is more than one Hollow Knight in $path. Type the folder of the one you play." ;;
            *)
                GAME=$found
                return 0 ;;
        esac
    done
}

# Finds the Steam manifest that belongs to the game folder, if there is one
find_manifest_of_game() {
    MANIFEST="${GAME%/common/*}/appmanifest_$APP_ID.acf"
    [ -f "$MANIFEST" ] || MANIFEST=''
}

# Whether Steam is done with installing or updating the game
steam_ready() { [ -z "$MANIFEST" ] || [ "$(steam_value StateFlags "$MANIFEST")" = 4 ]; }

# Prints which files Steam installed: windows (they run through Proton) or linux
find_platform() {
    local windows='' linux=''
    [ ! -f "$GAME/hollow_knight.exe" ] || windows=1
    { [ ! -f "$GAME/hollow_knight.x86_64" ] && [ ! -f "$GAME/UnityPlayer.so" ]; } || linux=1
    if [ -n "$windows" ] && [ -n "$linux" ]; then
        # Left over from switching between the two: Steam writes down which one it uses now
        if [ -n "$MANIFEST" ] && [ "$(steam_value platform_override_source "$MANIFEST")" = windows ]; then echo windows; else echo linux; fi
    elif [ -n "$windows" ]; then echo windows
    elif [ -n "$linux" ]; then echo linux; fi
}

# Prints the line of VERSIONS for the installed game, or nothing if the mod does not work with it. The game's main file
# contains its version as text, with or without the Modding API. The text comes after its length, so that a longer version
# with the same start does not count.
find_version() {
    local entry game length
    [ -f "$GAME_DLL" ] || return 0
    for entry in "${VERSIONS[@]}"; do
        game=${entry%%|*}
        printf -v length "\\x$(printf '%02x' $((${#game} * 2 + 1)))"
        if tr -d '\000' < "$GAME_DLL" | LC_ALL=C grep -aF -- "$length$game" > /dev/null; then
            printf '%s\n' "$entry"
            return 0
        fi
    done
}

game_running() { LC_ALL=C grep -aqE 'hollow_knight\.(exe|x86_64|x86)' /proc/[0-9]*/cmdline 2> /dev/null; }

lumafly_running() { grep -qi '^lumafly' /proc/[0-9]*/comm 2> /dev/null; }

# Whether a file is a copy of HKMP, whatever it is called. Every .NET file contains its own name
is_hkmp() { tr '\000' '\n' < "$1" | LC_ALL=C grep -axF 'HKMP.dll' > /dev/null; }

# Moves other copies of HKMP in the Mods folder, such as the regular HKMP in a folder of its own, to Mods/Disabled. With two
# copies, the Modding API starts neither of them. It only loads the files directly in each folder, and nothing in Disabled.
move_other_hkmp() { # MODS
    local mods=$1 folder name target file others i
    local -a copies
    for folder in "$mods"/*/; do
        folder=${folder%/}
        name=${folder##*/}
        if [ ! -d "$folder" ] || [ "$name" = HKMP ] || [ "$name" = Disabled ]; then continue; fi

        copies=() others=''
        for file in "$folder"/*.dll; do
            [ -f "$file" ] || continue
            if is_hkmp "$file"; then copies+=("$file")
            elif [[ ${file##*/} != BouncyCastle* ]]; then others=1; fi
        done
        [ ${#copies[@]} -gt 0 ] || continue

        # A copy taken out of another mod's folder gets a name of its own, so Lumafly doesn't take it for that mod
        [ -z "$others" ] || name="HKMP (from $name)"
        target="$mods/Disabled/$name"
        for ((i = 2; ; i++)); do
            [ -e "$target" ] || break
            target="$mods/Disabled/$name ($i)"
        done
        mkdir -p -- "$mods/Disabled" || fail 'Could not change the game folder.'
        if [ -z "$others" ]; then
            # A folder with only HKMP in it
            mv -- "$folder" "$target" || fail "Could not move the other copy of HKMP: $folder"
        else
            # A folder of another mod that also contains HKMP: only HKMP is moved
            { mkdir -- "$target" && mv -- "${copies[@]}" "$target/"; } || fail "Could not move the other copy of HKMP out of $folder"
        fi
        echo "Moved another copy of HKMP from Mods/${folder##*/} to Mods/Disabled/${target##*/}"
    done
}

# Lumafly replaces the mods it installed from its list with their newest version when "Update all" is clicked or an add-on is
# installed. If it has HKMP written down as one of those, it is written down as another version of HKMP instead: Lumafly's own
# way of keeping such a version, which it then only replaces when the player clicks Update, Reset or Reinstall on HKMP.
lumafly() { # check|change
    python3 -I - "$1" "$LUMAFLY" "$MANAGED" "$BACKUP" << 'PYTHON'
import json, os, shutil, sys
action, folder, managed, backup = sys.argv[1:]
path = os.path.join(folder, 'InstalledMods.json')
def read(name):
    with open(name, encoding='utf-8-sig') as file:
        return json.load(file)
try:
    used = read(os.path.join(folder, 'HKInstallerSettings.json')).get('ManagedFolder')
    mods = read(path)
except FileNotFoundError:
    sys.exit(1)
if not used or os.path.realpath(used) != os.path.realpath(managed) or 'HKMP' not in (mods.get('Mods') or {}):
    sys.exit(1)
if action == 'check':
    sys.exit(0)
os.makedirs(backup, exist_ok=True)
shutil.copy2(path, os.path.join(backup, 'Lumafly InstalledMods.json'))
old = mods['Mods'].pop('HKMP')
if not isinstance(mods.get('NotInModlinksMods'), dict):
    mods['NotInModlinksMods'] = {}
mods['NotInModlinksMods']['HKMP'] = {'Installed': True, 'ModlinksMod': True, 'Enabled': True, 'Pinned': bool((old or {}).get('Pinned'))}
with open(path + '.new', 'w', encoding='utf-8') as file:
    json.dump(mods, file, indent=2, ensure_ascii=False)
os.replace(path + '.new', path)
PYTHON
}

register_with_lumafly() {
    [ -f "$LUMAFLY/InstalledMods.json" ] || return 0
    if ! has python3; then
        echo "If you use Lumafly, don't click Update on HKMP or Update all there."
        return 0
    fi
    lumafly check 2> /dev/null || return 0
    if lumafly_running; then
        step 'Please close Lumafly. The installer then continues by itself.'
        while lumafly_running; do sleep 1; done
        # Lumafly saves its list when it closes
        sleep 2
    fi
    step 'Telling Lumafly to keep Easy HKMP'
    if lumafly change; then
        echo 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
        echo "Its old list is in: $BACKUP"
    else
        echo "Could not change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
    fi
}

backup_saves() {
    local folder library name count=0
    local -a folders=(
        "${XDG_CONFIG_HOME:-$HOME/.config}/unity3d/Team Cherry/Hollow Knight"
        "$HOME/.var/app/com.valvesoftware.Steam/.config/unity3d/Team Cherry/Hollow Knight"
        "$HOME/snap/steam/common/.config/unity3d/Team Cherry/Hollow Knight"
    )
    # The Windows version keeps its saves in the folder that Proton makes for it
    while IFS= read -r library; do
        folders+=("$library/steamapps/compatdata/$APP_ID/pfx/drive_c/users/steamuser/AppData/LocalLow/Team Cherry/Hollow Knight")
    done < <({
        steam_libraries
        # The game can be in a Steam folder that was not found
        [ -z "$MANIFEST" ] || readlink -f -- "${MANIFEST%/steamapps/*}"
    } | awk '!seen[$0]++')
    for folder in "${folders[@]}"; do
        [ -d "$folder" ] || continue
        [ "$count" -gt 0 ] || step 'Backing up your saves'
        count=$((count + 1))
        name=Saves
        [ "$count" = 1 ] || name="Saves $count"
        mkdir -p -- "$BACKUP" || fail 'Could not copy your saves, so nothing was changed.'
        # The folder or files in it can be links to another place. One that leads nowhere can only be copied as a link
        cp -aL -- "$folder" "$BACKUP/$name" 2> /dev/null ||
            { rm -rf -- "${BACKUP:?}/$name" && cp -aH -- "$folder" "$BACKUP/$name"; } ||
            fail 'Could not copy your saves, so nothing was changed.'
    done
    if [ "$count" != 0 ]; then echo "Saved in: $BACKUP"
    elif [ -z "$MANIFEST" ]; then
        # The game is not in a folder of Steam, so its saves can be anywhere
        hint "I didn't find any saves to copy. If you have some, copy them yourself before you play."
    fi
}

install_api() { # RELEASE NAME HASH
    local zip="$TEMP/api.zip" files="$TEMP/api" file
    local -a new=()
    step 'Installing the Modding API'
    echo 'Downloading from github.com/hk-modding/api ...'
    download "$API_URL/$1/$2.zip" "$zip" || fail 'Could not download the Modding API. Check your internet connection and try again.'
    [ "$(sha256 "$zip")" = "$3" ] || fail 'The download of the Modding API is damaged. Try again.'
    { mkdir -- "$files" && extract "$zip" "$files"; } || fail 'Could not extract the Modding API.'
    [ -f "$files/Assembly-CSharp.dll" ] || fail 'The download of the Modding API is not complete.'
    # The game's main file goes last, so that the game stays unmodded if something goes wrong before
    for file in "$files"/*; do
        case ${file##*/} in
            Assembly-CSharp.dll) ;;
            *.dll | *.xml | *.so) new+=("$file") ;;
        esac
    done
    replace_files "$MANAGED" "${new[@]}" "$files/Assembly-CSharp.dll" ||
        fail 'Could not change the game folder. Is the disk full?'
    echo 'Done.'
}

install_mod() { # SOURCE
    local target="$MANAGED/Mods/HKMP" file
    step 'Installing the mod'
    if [ -f "$target/HKMP.dll" ] && ! cmp -s -- "$target/HKMP.dll" "$1/HKMP.dll"; then
        mkdir -p -- "$BACKUP/Old HKMP" || fail 'Could not copy your old HKMP, so it was not changed.'
        # Only what the old version needs to run. Documents can be synced online, so the private key, the certificate and the
        # player lists stay in the mod folder, where the new version keeps using them
        for file in "$target"/*; do
            case ${file##*/} in
                *.dll | *.pdb | *.xml | *.txt | *.md)
                    cp -a -- "$file" "$BACKUP/Old HKMP/" || fail 'Could not copy your old HKMP, so it was not changed.' ;;
            esac
        done
        echo "Kept a copy of your old HKMP in: $BACKUP/Old HKMP"
    fi
    { mkdir -p -- "$target" && replace_files "$target" "$1"/*; } || fail 'Could not change the game folder. Is the disk full?'
    echo 'Done.'
}

# Opens a terminal window with this script in it, for when somebody double-clicked it
open_terminal() { # SCRIPT ARGUMENTS
    local terminal
    export EASYHKMP_WINDOW=1
    for terminal in konsole gnome-terminal ptyxis kgx xfce4-terminal kitty foot alacritty x-terminal-emulator xterm; do
        has "$terminal" || continue
        case $terminal in
            gnome-terminal | ptyxis | kgx) exec "$terminal" -- bash "$@" ;;
            xfce4-terminal) exec "$terminal" -x bash "$@" ;;
            kitty | foot) exec "$terminal" bash "$@" ;;
            *) exec "$terminal" -e bash "$@" ;;
        esac
    done
    unset EASYHKMP_WINDOW
}

# Asks which copy of the game to use if there are two copies of Steam. Without a terminal it is the first one
choose_game() { # MANIFESTS
    local manifest answer='' i=0
    MANIFEST=$1
    [ $# -gt 1 ] || return 0

    if ! { : < /dev/tty; } 2> /dev/null; then
        for manifest in "${@:2}"; do
            hint "There is another copy of the game: $(game_folder "$manifest")"
            hint 'To use the mod there, run this:'
            printf '  curl -fsSL %s | bash -s -- %q\n' "$SCRIPT_URL" "$(game_folder "$manifest")"
        done
        return 0
    fi

    echo 'There is more than one copy of the game:'
    for manifest in "$@"; do
        i=$((i + 1))
        echo "  $i. $(game_folder "$manifest")"
    done
    while [[ ! $answer =~ ^[1-9][0-9]?$ ]] || [ "$answer" -gt $# ]; do
        printf 'Which one do you play? Type its number and press Enter: ' > /dev/tty
        read -r answer < /dev/tty || fail 'No copy of the game was chosen.'
    done
    MANIFEST=${!answer}
}

finish() {
    local code=$?
    [ -z "$TEMP" ] || rm -rf -- "$TEMP"
    # Only there if something went wrong
    [ -z "$MANAGED" ] || rm -f -- "$MANAGED"/*"$NEW" "$MANAGED/Mods/HKMP"/*"$NEW" 2> /dev/null
    if [ -n "$EASYHKMP_WINDOW" ]; then
        printf '\nPress Enter to close this window.'
        read -r < /dev/tty
    fi
    exit "$code"
}

main() {
    local here='' entry game folder release name linux_hash windows_hash platform waited=0 oldest documents from
    local -a manifests
    MANIFEST='' TEMP='' MANAGED='' GAME=${1:-}

    if [ -n "$SCRIPT" ] && [ -f "$SCRIPT" ]; then
        here=$(cd -- "$(dirname -- "$SCRIPT")" && pwd)
        if [ ! -t 0 ] && [ ! -t 1 ] && [ -z "$EASYHKMP_WINDOW" ] && [ -n "$DISPLAY$WAYLAND_DISPLAY" ]; then
            open_terminal "$here/${SCRIPT##*/}" "$@"
        fi
    fi
    trap finish EXIT
    trap 'exit 130' INT TERM

    printf '%sEasy HKMP installer%s\n' "$GREEN" "$PLAIN"
    [ "$(id -u)" != 0 ] || fail 'Please run this as your normal user, without sudo.'
    TEMP=$(mktemp -d) || fail 'Could not make a temporary folder.'

    step 'Looking for Hollow Knight'
    if [ -z "$GAME" ]; then
        mapfile -t manifests < <(find_manifests)
        if [ ${#manifests[@]} -gt 0 ]; then
            choose_game "${manifests[@]}"
            GAME=$(game_folder "$MANIFEST")
        fi
        # Steam can also still list a game whose folder was moved or deleted
        if [ -z "$GAME" ] || { steam_ready && ! is_game "$GAME"; }; then
            ask_folder
            find_manifest_of_game
        fi
    else
        GAME=${GAME%/}
        find_manifest_of_game
    fi
    echo "Found: $GAME"
    MANAGED="$GAME/hollow_knight_Data/Managed"
    GAME_DLL="$MANAGED/Assembly-CSharp.dll"

    if ! steam_ready; then
        step 'Steam is updating Hollow Knight. The installer then continues by itself.'
        while ! steam_ready; do
            sleep 2
            waited=$((waited + 2))
            # Steam can plan an update for later, and then nothing happens until somebody starts it
            [ "$waited" != 20 ] || hint 'Nothing happens? Open Steam > Downloads and start the update of Hollow Knight there.'
        done
    fi
    [ -f "$GAME_DLL" ] || fail "This does not look like the Hollow Knight folder: $GAME"

    entry=$(find_version)
    if [ -z "$entry" ]; then
        oldest=${VERSIONS[${#VERSIONS[@]} - 1]%%|*}
        [ -n "$MANIFEST" ] || fail "The mod needs Hollow Knight ${VERSIONS[0]%%|*} or $oldest."
        step 'The mod does not work with this version of Hollow Knight yet'
        echo 'In Steam, open the settings of Hollow Knight (the gear, then Properties). There:'
        echo '  1. Click "Game Versions & Betas" (or "Betas").'
        echo "  2. Choose $oldest."
        echo '  3. Wait until Steam has downloaded it. The installer then continues by itself.'
        echo 'If you already have one of these versions, a file of the game is damaged. In the same settings, click'
        echo '"Installed Files" and then "Verify integrity of game files".'
        if has xdg-open; then xdg-open "steam://gameproperties/$APP_ID" > /dev/null 2>&1 & fi
        while [ -z "$entry" ]; do
            sleep 2
            if steam_ready; then entry=$(find_version); fi
        done
    fi
    IFS='|' read -r game folder release name linux_hash windows_hash <<< "$entry"

    platform=$(find_platform)
    case $platform in
        windows) echo "Version: $game (the Windows version, through Proton)" ;;
        linux) echo "Version: $game (the Linux version)" ;;
        *) fail "This does not look like the Hollow Knight folder: $GAME" ;;
    esac

    if [ ! -f "$here/files/$folder/HKMP.dll" ]; then
        # Started without the rest of the zip
        step 'Downloading Easy HKMP'
        download "$RELEASE_URL" "$TEMP/mod.zip" || fail 'Could not download Easy HKMP. Check your internet connection and try again.'
        { mkdir -- "$TEMP/mod" && extract "$TEMP/mod.zip" "$TEMP/mod"; } || fail 'The download of Easy HKMP is damaged. Try again.'
        here="$TEMP/mod"
        [ -f "$here/files/$folder/HKMP.dll" ] || fail 'The download of Easy HKMP is not complete. Try again.'
        echo 'Done.'
    fi

    if game_running; then
        step 'Please close Hollow Knight. The installer then continues by itself.'
        while game_running; do sleep 1; done
    fi

    documents=$(xdg-user-dir DOCUMENTS 2> /dev/null)
    if [ -z "$documents" ] || [ "${documents%/}" = "$HOME" ]; then documents="$HOME/Documents"; fi
    BACKUP="$documents/Hollow Knight Backup $(date '+%Y-%m-%d %H.%M.%S')"
    LUMAFLY="${XDG_CONFIG_HOME:-$HOME/.config}/HKModInstaller"

    backup_saves
    if [ "$platform" = windows ]; then install_api "$release" "$name.windows" "$windows_hash"
    else install_api "$release" "$name.linux" "$linux_hash"; fi
    install_mod "$here/files/$folder"
    move_other_hkmp "$MANAGED/Mods"
    register_with_lumafly

    from=''
    [ -z "$MANIFEST" ] || from=' from Steam'
    printf '\n%sDone! Start Hollow Knight%s and choose Start Multiplayer.%s\n' "$GREEN" "$from" "$PLAIN"
}

# Everything is in functions, so that nothing happens if only a part of this file was downloaded
main "$@"
