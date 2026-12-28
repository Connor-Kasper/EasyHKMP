#!/usr/bin/env bash
# Installs Easy HKMP and the Hollow Knight Modding API (Mac, Steam).
# It copies your saves to Documents first (or to your home folder if Documents is blocked). Then it changes the game's Managed folder inside hollow_knight.app, and if you use
# Lumafly, the entry of HKMP in its list. It never needs sudo, never changes app signatures and never turns off Gatekeeper.
#
# Use it from the extracted EasyHKMP.zip, or without downloading anything first:
#   curl -fsSL https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/install-mac.sh | bash
# If it does not find the game, it asks for the folder. You can also add it: bash install-mac.sh "/path/to/Hollow Knight"

APP_ID=367520
RELEASE_URL='https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/EasyHKMP.zip'
SCRIPT_URL='https://github.com/Connor-Kasper/EasyHKMP/releases/latest/download/install-mac.sh'
API_URL='https://github.com/hk-modding/api/releases/download'

# The versions of the game that the mod works with, the newest one first. The newest one is what Steam installs by itself.
# game version | folder of the mod | release of the Modding API | file name | SHA-256 for Mac
VERSIONS=(
    '1.5.12620|HKMP-1.5.12620|1.5.12620-78|moddingapi.v78.macos|37a3e3a43655cc57bc0e68b493fc88659fc6a873e225f8d777d2a8b36969209c'
    '1.5.78.11833|HKMP|1.5.78.11833-77|moddingapi.v77.macos|6f636af4d831d8892aea984c74d154d558fb23cc0c5b768ab6d7ce4655afac25'
)

# Empty if this comes from a pipe
SCRIPT=${BASH_SOURCE[0]:-}

if [ -t 1 ]; then CYAN=$'\e[36m' GREEN=$'\e[32m' RED=$'\e[31m' YELLOW=$'\e[33m' PLAIN=$'\e[0m'; else CYAN='' GREEN='' RED='' YELLOW='' PLAIN=''; fi

step() { printf '\n%s> %s%s\n' "$CYAN" "$1" "$PLAIN"; }
hint() { printf '%s%s%s\n' "$YELLOW" "$1" "$PLAIN"; }
fail() { printf '\n%sNot installed: %s%s\n' "$RED" "$1" "$PLAIN" >&2; exit 1; }
has() { command -v "$1" > /dev/null 2>&1; }
sha256() { shasum -a 256 < "$1" | awk '{print $1}'; }

permission_fail() {
    printf '\n%sNot installed: macOS did not let Terminal change files inside Hollow Knight.%s\n' "$RED" "$PLAIN" >&2
    printf '\nTo allow it:\n' >&2
    printf '  1. Open System Settings (Apple menu in the top left).\n' >&2
    printf '  2. Click Privacy & Security, then App Management.\n' >&2
    printf '  3. Turn on Terminal (or the terminal app you used).\n' >&2
    printf '  4. Close and reopen Terminal, then run this command again.\n' >&2
    exit 1
}

download() { # URL FILE
    if has curl; then curl -fL --retry 2 --connect-timeout 20 -sS -o "$2" "$1"
    else fail 'curl was not found.'; fi
}

extract() { # ZIP FOLDER
    if has unzip; then unzip -q -o "$1" -d "$2"
    elif has tar; then tar -xf "$1" -C "$2"
    else fail 'No program that can open zip files was found.'; fi
}

can_write_dir() { # FOLDER
    local test_file="$1/.easyhkmp-write-test.$$"
    if ( : > "$test_file" ) 2> /dev/null; then
        rm -f -- "$test_file" 2> /dev/null
        return 0
    fi
    return 1
}

# Checks before changing anything whether macOS allows Terminal to write inside the .app bundle
check_writable() {
    local dir
    for dir in "$MANAGED" "$MANAGED/Mods" "$MANAGED/Mods/HKMP"; do
        [ -d "$dir" ] || continue
        can_write_dir "$dir" || permission_fail
    done
}

# Copies files into a folder of the game. They get their real names only after all of them are there, so that a full disk or a
# closed window never leaves half a file. The last one also changes last.
NEW=.easyhkmp-new
replace_files() { # FOLDER FILES
    local folder=$1 file
    shift
    for file in "$@"; do
        { cp -- "$file" "$folder/${file##*/}$NEW" && cmp -s -- "$file" "$folder/${file##*/}$NEW"; } || {
            can_write_dir "$folder" || permission_fail
            return 1
        }
    done
    sync 2> /dev/null
    for file in "$@"; do
        mv -f -- "$folder/${file##*/}$NEW" "$folder/${file##*/}" || {
            can_write_dir "$folder" || permission_fail
            return 1
        }
    done
}

# Prints the first value of a key in one of Steam's text files (case-insensitive, BSD awk safe)
steam_value() { # KEY FILE
    awk -v key="$1" '
        BEGIN { key = tolower(key) }
        {
            line = $0
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            if (tolower(substr(line, 1, q - 1)) != key) next
            line = substr(line, q + 1)
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            print substr(line, 1, q - 1)
            exit
        }
    ' "$2"
}

# Prints all "path" values in a Steam libraryfolders.vdf file
steam_paths() { # FILE
    awk '
        {
            line = $0
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            if (tolower(substr(line, 1, q - 1)) != "path") next
            line = substr(line, q + 1)
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            print substr(line, 1, q - 1)
        }
    ' "$1"
}

# Resolves a directory path without readlink -f (which only exists since macOS 12.3)
resolve_dir() { (cd -- "$1" 2> /dev/null && pwd -P); }

# Prints the folders where Steam keeps games, each one once. Games can also be on another drive
steam_libraries() {
    local steam="$HOME/Library/Application Support/Steam" list library resolved
    [ -d "$steam" ] || return 0
    {
        printf '%s\n' "$steam"
        for list in "$steam/steamapps/libraryfolders.vdf" "$steam/config/libraryfolders.vdf"; do
            [ ! -f "$list" ] || steam_paths "$list"
        done
    } | while IFS= read -r library; do
        [ -d "$library/steamapps" ] || continue
        resolved=$(resolve_dir "$library")
        [ -z "$resolved" ] || printf '%s\n' "$resolved"
    done | awk '!seen[$0]++'
}

# Prints the Steam manifests of the game
find_manifests() {
    local library
    while IFS= read -r library; do
        [ ! -f "$library/steamapps/appmanifest_$APP_ID.acf" ] || printf '%s\n' "$library/steamapps/appmanifest_$APP_ID.acf"
    done < <(steam_libraries)
}

# Prints the folder of the game that a manifest belongs to
game_folder() { printf '%s\n' "${1%/*}/common/$(steam_value installdir "$1")"; }

# Whether this is the app of the game
is_game() {
    case ${1##*/} in
        hollow_knight.app | 'Hollow Knight.app') [ -f "$1/Contents/Resources/Data/Managed/Assembly-CSharp.dll" ] ;;
        *) return 1 ;;
    esac
}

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

# Prints the app of the game for what the player chose: that app, the folder it is in, one above it or a folder inside the app.
# Prints several if there is more than one copy of the game in it
resolve_folder() { # PATH
    local folder up app
    folder=$(resolve_dir "$1") || folder=$(resolve_dir "$(dirname -- "$1")") || return 0
    [ -e "$1" ] || return 0
    up=$folder
    while [ -n "$up" ]; do
        if is_game "$up"; then
            printf '%s\n' "$up"
            return 0
        fi
        up=${up%/*}
    done
    # Also if it is a folder where Steam keeps games
    for app in "$folder"/*.app "$folder"/*/*.app "$folder"/common/*/*.app "$folder"/steamapps/common/*/*.app; do
        ! is_game "$app" || printf '%s\n' "$app"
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
    echo "If you don't have it yet, install it in Steam first."
    echo 'You can also drag the folder from Finder into this window.'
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
                echo 'The right one has hollow_knight.app in it. Try again.' ;;
            *$'\n'*) hint "There is more than one Hollow Knight in $path. Type the folder of the one you play." ;;
            *)
                GAME=$found
                return 0 ;;
        esac
    done
}

# Sets APP, GAME (the folder it is in) and the Steam manifest that belongs to it, if there is one
use_game() { # FOLDER OR APP
    GAME=${1%/} APP=''
    case $GAME in
        *.app)
            APP=$GAME
            GAME=${GAME%/*}
            ;;
    esac
    MANIFEST="${GAME%/common/*}/appmanifest_$APP_ID.acf"
    [ -f "$MANIFEST" ] || MANIFEST=''
}

# Whether Steam is done with installing or updating the game
steam_ready() { [ -z "$MANIFEST" ] || [ "$(steam_value StateFlags "$MANIFEST")" = 4 ]; }

# Prints the line of VERSIONS for the installed game, or nothing if the mod does not work with it. The game's main file
# contains its version as text, with or without the Modding API. The text comes after its length, so that a longer version
# with the same start does not count. Uses octal escape so bash 3.2 handles it.
find_version() {
    local entry game octal length
    [ -f "$GAME_DLL" ] || return 0
    for entry in "${VERSIONS[@]}"; do
        game=${entry%%|*}
        octal=$(printf '%03o' $((${#game} * 2 + 1)))
        length=$(printf "\\$octal")
        if LC_ALL=C tr -d '\000' < "$GAME_DLL" | LC_ALL=C grep -aF -- "$length$game" > /dev/null; then
            printf '%s\n' "$entry"
            return 0
        fi
    done
}

game_running() {
    pgrep -i -x 'hollow_knight' > /dev/null 2>&1 ||
        pgrep -i -f 'hollow_knight\.app/Contents/MacOS/' > /dev/null 2>&1
}

lumafly_running() {
    pgrep -i -x 'lumafly' > /dev/null 2>&1 ||
        pgrep -i -f 'Lumafly\.app/Contents/MacOS/' > /dev/null 2>&1
}

# Whether a file is a copy of HKMP, whatever it is called. Every .NET file contains its own name
is_hkmp() { LC_ALL=C tr '\000' '\n' < "$1" | LC_ALL=C grep -axF 'HKMP.dll' > /dev/null; }

# Moves other copies of HKMP in the Mods folder, such as the regular HKMP in a folder of its own, to Mods/Disabled. With two
# copies, the Modding API starts neither of them. It only loads the files directly in each folder, and nothing in Disabled.
move_other_hkmp() { # MODS
    local mods=$1 folder name target file others i
    local -a copies
    [ -d "$mods" ] || return 0
    for folder in "$mods"/*/; do
        folder=${folder%/}
        name=${folder##*/}
        if [ ! -d "$folder" ] || [ "$name" = HKMP ] || [ "$name" = Disabled ]; then continue; fi

        copies=()
        others=''
        for file in "$folder"/*.dll; do
            [ -f "$file" ] || continue
            if is_hkmp "$file"; then
                copies[${#copies[@]}]=$file
            else
                case ${file##*/} in
                    BouncyCastle*) ;;
                    *) others=1 ;;
                esac
            fi
        done
        [ ${#copies[@]} -gt 0 ] || continue

        # A copy taken out of another mod's folder gets a name of its own, so Lumafly doesn't take it for that mod
        [ -z "$others" ] || name="HKMP (from $name)"
        target="$mods/Disabled/$name"
        i=2
        while [ -e "$target" ]; do
            target="$mods/Disabled/$name ($i)"
            i=$((i + 1))
        done
        mkdir -p -- "$mods/Disabled" || {
            can_write_dir "$mods" || permission_fail
            fail 'Could not change the game folder.'
        }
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
# Uses perl with core JSON::PP (never python3, which is only a stub on a fresh Mac).
lumafly() { # check|change FOLDER
    perl -MJSON::PP -MCwd=realpath -MFile::Copy=copy -MFile::Path=make_path -e '
        use strict;
        use warnings;
        my ($action, $folder, $managed, $backup) = @ARGV;
        my $settings_path = "$folder/HKInstallerSettings.json";
        my $mods_path = "$folder/InstalledMods.json";
        sub read_json {
            my ($file) = @_;
            open my $fh, "<", $file or exit 1;
            local $/;
            my $raw = <$fh>;
            close $fh;
            $raw =~ s/^\xEF\xBB\xBF//;
            return JSON::PP->new->utf8->decode($raw);
        }
        my $settings = eval { read_json($settings_path) } or exit 1;
        my $mods = eval { read_json($mods_path) } or exit 1;
        my $used = $settings->{ManagedFolder};
        exit 1 if !defined $used || $used eq "";
        my $real_used = realpath($used);
        my $real_managed = realpath($managed);
        exit 1 if !defined $real_used || !defined $real_managed || $real_used ne $real_managed;
        exit 1 if ref($mods->{Mods}) ne "HASH" || !exists $mods->{Mods}{HKMP};
        exit 0 if $action eq "check";

        make_path($backup);
        copy($mods_path, "$backup/Lumafly InstalledMods.json") or die "copy failed: $!\n";
        my $old = delete $mods->{Mods}{HKMP};
        $mods->{NotInModlinksMods} = {} if ref($mods->{NotInModlinksMods}) ne "HASH";
        my $pinned = (ref($old) eq "HASH" && $old->{Pinned}) ? JSON::PP::true : JSON::PP::false;
        $mods->{NotInModlinksMods}{HKMP} = {
            Installed   => JSON::PP::true,
            ModlinksMod => JSON::PP::true,
            Enabled     => JSON::PP::true,
            Pinned      => $pinned,
        };
        my $out = JSON::PP->new->utf8->pretty->indent_length(2)->space_before(0)->canonical->encode($mods);
        open my $ofh, ">", "$mods_path.new" or die "write failed: $!\n";
        print {$ofh} $out or die "write failed: $!\n";
        close $ofh or die "close failed: $!\n";
        rename("$mods_path.new", $mods_path) or die "rename failed: $!\n";
    ' -- "$1" "$2" "$MANAGED" "$BACKUP"
}

register_with_lumafly() {
    local dir waited=0 has_perl_json=''
    if has perl && perl -MJSON::PP -e 1 2> /dev/null; then
        has_perl_json=1
    fi
    # .NET 8 Lumafly uses Library/Application Support; older Lumafly/Scarab used ~/.config
    for dir in "$HOME/Library/Application Support/HKModInstaller" "$HOME/.config/HKModInstaller"; do
        [ -f "$dir/InstalledMods.json" ] || continue
        if [ -z "$has_perl_json" ]; then
            echo "If you use Lumafly, don't click Update on HKMP or Update all there."
            return 0
        fi
        lumafly check "$dir" 2> /dev/null || continue
        if [ "$waited" = 0 ] && lumafly_running; then
            step 'Please close Lumafly. The installer then continues by itself.'
            while lumafly_running; do sleep 1; done
            # Lumafly saves its list when it closes
            sleep 2
            waited=1
        fi
        step 'Telling Lumafly to keep Easy HKMP'
        if lumafly change "$dir"; then
            echo 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
            echo "Its old list is in: $BACKUP"
        else
            echo "Could not change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
        fi
        return 0
    done
}

backup_saves() {
    local folder="$HOME/Library/Application Support/unity.Team Cherry.Hollow Knight"
    [ -d "$folder" ] || return 0
    step 'Backing up your saves'
    mkdir -p -- "$BACKUP" || fail 'Could not copy your saves, so nothing was changed.'
    # The folder or files in it can be links to another place. One that leads nowhere can only be copied as a link
    cp -RpL -- "$folder" "$BACKUP/Saves" 2> /dev/null ||
        { rm -rf -- "${BACKUP:?}/Saves" && cp -RpH -- "$folder" "$BACKUP/Saves"; } ||
        fail 'Could not copy your saves, so nothing was changed.'
    echo "Saved in: $BACKUP"
}

install_api() { # RELEASE NAME HASH
    local zip="$TEMP/api.zip" files="$TEMP/api" file
    local -a new
    new=()
    step 'Installing the Modding API'
    echo 'Downloading from github.com/hk-modding/api ...'
    download "$API_URL/$1/$2.zip" "$zip" || fail 'Could not download the Modding API. Check your internet connection and try again.'
    [ "$(sha256 "$zip")" = "$3" ] || fail 'The download of the Modding API is damaged. Try again.'
    { mkdir -- "$files" && extract "$zip" "$files"; } || fail 'Could not extract the Modding API.'
    [ -f "$files/Assembly-CSharp.dll" ] || fail 'The download of the Modding API is not complete.'
    [ -f "$files/libunityscenerepacker.dylib" ] || fail 'The download of the Modding API is not for Mac.'
    # The game's main file goes last, so that the game stays unmodded if something goes wrong before
    for file in "$files"/*; do
        [ -f "$file" ] || continue
        case ${file##*/} in
            Assembly-CSharp.dll) ;;
            *.dll | *.xml | *.dylib) new[${#new[@]}]=$file ;;
        esac
    done
    if [ ${#new[@]} -gt 0 ]; then
        replace_files "$MANAGED" "${new[@]}" "$files/Assembly-CSharp.dll" ||
            fail 'Could not change the game folder. Is the disk full?'
    else
        replace_files "$MANAGED" "$files/Assembly-CSharp.dll" ||
            fail 'Could not change the game folder. Is the disk full?'
    fi
    echo 'Done.'
}

install_mod() { # SOURCE
    local target="$MANAGED/Mods/HKMP" file
    local -a mod_files
    mod_files=()
    step 'Installing the mod'
    if [ -f "$target/HKMP.dll" ] && ! cmp -s -- "$target/HKMP.dll" "$1/HKMP.dll"; then
        mkdir -p -- "$BACKUP/Old HKMP" || fail 'Could not copy your old HKMP, so it was not changed.'
        # Only what the old version needs to run. Documents can be synced online, so the private key, the certificate and the
        # player lists stay in the mod folder, where the new version keeps using them
        for file in "$target"/*; do
            [ -f "$file" ] || continue
            case ${file##*/} in
                *.dll | *.pdb | *.xml | *.txt | *.md)
                    cp -p -- "$file" "$BACKUP/Old HKMP/" || fail 'Could not copy your old HKMP, so it was not changed.' ;;
            esac
        done
        echo "Kept a copy of your old HKMP in: $BACKUP/Old HKMP"
    fi
    for file in "$1"/*; do
        [ -f "$file" ] || continue
        mod_files[${#mod_files[@]}]=$file
    done
    [ ${#mod_files[@]} -gt 0 ] || fail 'The download of Easy HKMP is not complete. Try again.'
    mkdir -p -- "$target" || {
        can_write_dir "$MANAGED" || permission_fail
        fail 'Could not change the game folder. Is the disk full?'
    }
    replace_files "$target" "${mod_files[@]}" || fail 'Could not change the game folder. Is the disk full?'
    echo 'Done.'
}

# Asks which copy of the game to use if there is more than one. Without a terminal it is the first one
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
    while :; do
        case $answer in
            '' | *[!0-9]* | 0*) ;;
            *) [ "$answer" -le $# ] && break ;;
        esac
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
    exit "$code"
}

main() {
    local here='' entry game folder release name mac_hash waited=0 oldest tmp manifest from
    local -a manifests
    manifests=()
    MANIFEST='' TEMP='' MANAGED='' APP='' GAME=${1:-}

    if [ -n "$SCRIPT" ] && [ -f "$SCRIPT" ]; then
        here=$(resolve_dir "$(dirname -- "$SCRIPT")")
    fi
    trap finish EXIT
    trap 'exit 130' INT TERM

    printf '%sEasy HKMP installer%s\n' "$GREEN" "$PLAIN"
    [ "$(id -u)" != 0 ] || fail 'Please run this as your normal user, without sudo.'
    tmp=${TMPDIR:-/tmp}
    tmp=${tmp%/}
    TEMP=$(mktemp -d "$tmp/easyhkmp.XXXXXX") || fail 'Could not make a temporary folder.'

    step 'Looking for Hollow Knight'
    if [ -z "$GAME" ]; then
        while IFS= read -r manifest; do
            [ -z "$manifest" ] || manifests[${#manifests[@]}]=$manifest
        done < <(find_manifests)
        if [ ${#manifests[@]} -gt 0 ]; then
            choose_game "${manifests[@]}"
            GAME=$(game_folder "$MANIFEST")
        fi
        # Steam can also still list a game whose folder was moved or deleted
        if [ -z "$GAME" ] || { steam_ready && ! is_game "$GAME/hollow_knight.app"; }; then
            ask_folder
            use_game "$GAME"
        fi
    else
        use_game "$GAME"
    fi
    [ -n "$APP" ] || APP="$GAME/hollow_knight.app"
    echo "Found: $APP"
    MANAGED="$APP/Contents/Resources/Data/Managed"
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
    head -c 1 "$GAME_DLL" > /dev/null 2>&1 || permission_fail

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
        if has open; then open "steam://gameproperties/$APP_ID" > /dev/null 2>&1; fi
        while [ -z "$entry" ]; do
            sleep 2
            if steam_ready; then entry=$(find_version); fi
        done
    fi
    IFS='|' read -r game folder release name mac_hash <<< "$entry"
    echo "Version: $game (Mac)"

    # Check before downloading or touching files so a macOS App Management block stops cleanly with nothing half done
    check_writable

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

    # macOS asks whether Terminal may use Documents. If not, the copy goes to the home folder
    BACKUP="$HOME/Documents"
    can_write_dir "$BACKUP" || BACKUP=$HOME
    BACKUP="$BACKUP/Hollow Knight Backup $(date '+%Y-%m-%d %H.%M.%S')"

    backup_saves
    install_api "$release" "$name" "$mac_hash"
    install_mod "$here/files/$folder"
    move_other_hkmp "$MANAGED/Mods"
    register_with_lumafly

    from=''
    [ -z "$MANIFEST" ] || from=' from Steam'
    printf '\n%sDone. Start Hollow Knight%s and choose Start Multiplayer.%s\n' "$GREEN" "$from" "$PLAIN"
}

# Everything is in functions, so that nothing happens if only a part of this file was downloaded
main "$@"
