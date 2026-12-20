#!/usr/bin/env bash
# Hustle by Ear for Linux. Installs the mod into the Windows game, which Steam runs through Proton.
#   bash Hustle-by-Ear-Linux.sh            install or update
#   bash Hustle-by-Ear-Linux.sh check      say whether the mod and the screen reader work together
#   bash Hustle-by-Ear-Linux.sh remove     remove the mod
# Add the game folder at the end if it is not found by itself. Never goes online.
# build-linux.sh puts the files to install after the last line.
set -u
VERSION="@VERSION@"
GAME="Scam With Your Friends"
APPID=4954910

say() { printf '%s\n' "$*"; }
fail() { printf 'Error: %s\n' "$*" >&2; exit 1; }

find_game() {
    local root vdf lib
    for root in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.steam/debian-installation" \
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/snap/steam/common/.local/share/Steam"; do
        [ -d "$root/steamapps" ] || continue
        vdf="$root/steamapps/libraryfolders.vdf"
        while IFS= read -r lib; do
            if [ -f "$lib/steamapps/common/$GAME/$GAME.exe" ]; then
                printf '%s\n' "$lib/steamapps/common/$GAME"
                return 0
            fi
        done < <(printf '%s\n' "$root"; [ -f "$vdf" ] && sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*\r\{0,1\}$/\1/p' "$vdf")
    done
    return 1
}

launch_line() {
    local linda
    linda=$(command -v linda 2>/dev/null) || linda=linda
    printf 'WINEDLLOVERRIDES="winhttp=n,b" %s --wine-exec %%command%%\n' "$linda"
}

copy_text() {
    if [ -n "${WAYLAND_DISPLAY:-}" ] && command -v wl-copy >/dev/null 2>&1; then printf '%s' "$1" | wl-copy >/dev/null 2>&1
    elif [ -n "${DISPLAY:-}" ] && command -v xclip >/dev/null 2>&1; then printf '%s' "$1" | xclip -selection clipboard >/dev/null 2>&1
    elif [ -n "${DISPLAY:-}" ] && command -v xsel >/dev/null 2>&1; then printf '%s' "$1" | xsel --clipboard --input >/dev/null 2>&1
    else return 1; fi
}

action=install
case "${1:-}" in
    install|check|remove) action=$1; shift ;;
    -h|--help|help) sed -n '2,7s/^# \{0,1\}//p' "$0"; exit 0 ;;
esac
dir=${1:-}
[ -n "$dir" ] || dir=$(find_game) || fail "$GAME was not found. Install it in Steam first, or put its folder at the end of this command."
dir=${dir%/}
[ -f "$dir/$GAME.exe" ] || fail "That folder does not contain $GAME.exe: $dir"
mod="$dir/BepInEx/plugins/HustleByEar"
log="$dir/BepInEx/LogOutput.log"

if [ "$action" = check ]; then
    say "Game folder: $dir"
    if [ -f "$mod/HustleByEar.dll" ]; then say "Mod files: installed"; else say "Mod files: missing. Run this file without the word check."; exit 1; fi
    if command -v linda >/dev/null 2>&1; then say "LINDA command: found"; else say "LINDA command: not found. See https://github.com/getlinda/linda"; fi
    if [ ! -f "$log" ] || [ "$mod/HustleByEar.dll" -nt "$log" ]; then
        say "The game has not loaded the mod since it was installed. Start the game once. If this stays, the Steam launch options are missing or wrong. They should be:"
        launch_line
        exit 1
    fi
    line=$(grep -a 'NVDA controller loaded' "$log" | tail -n 1 | tr -d '\r')
    case "$line" in
        *"loaded: True, NVDA running: True"*) say "Result: the mod loaded and reached the screen reader." ;;
        *"loaded: True"*) say "Result: the mod loaded but did not reach the screen reader. Start LINDA before the game and check the launch options:"; launch_line; exit 1 ;;
        "") say "Result: the mod loader started but the mod did not."; exit 1 ;;
        *) say "Result: the mod loaded but its speech file did not."; exit 1 ;;
    esac
    exit 0
fi

# Only a process that has the game as its program counts, not an editor or terminal that names it.
if pgrep -f "^[^ ]*[A-Z]:.*$GAME\.exe" >/dev/null 2>&1; then fail "The game is running. Close it and run this again."; fi

if [ "$action" = remove ]; then
    rm -rf -- "$mod" || fail "The mod could not be removed from $mod"
    say "Hustle by Ear is removed. Clear the game's launch options in Steam too."
    exit 0
fi

start=$(awk '/^__FILES__$/ { print NR + 1; exit }' "$0")
[ -n "$start" ] || fail "This file has nothing to install in it. Download it again."
tmp=$(mktemp -d) || fail "No temporary folder could be made."
trap 'rm -rf -- "$tmp"' EXIT
# Unpack next to nothing first, so a damaged download changes nothing in the game.
tail -n "+$start" "$0" | tar -xzf - -C "$tmp" 2>/dev/null || fail "The download is damaged. Download it again."
[ -f "$tmp/BepInEx/plugins/HustleByEar/HustleByEar.dll" ] || fail "The download is damaged. Download it again."
cp -R "$tmp/." "$dir/" || fail "The files could not be copied to $dir"
touch "$mod/HustleByEar.dll"
if [ -d "$dir/BepInEx/plugins/ScamAccess" ]; then
    rm -rf -- "$dir/BepInEx/plugins/ScamAccess"
    say "The older mod, Scam Access, is removed. Its settings are kept."
fi

line=$(launch_line)
say "Hustle by Ear $VERSION is installed in: $dir"
say ""
say "One more step in Steam, only once:"
say "1. In the Steam library, open Properties of $GAME."
say "2. In General, put this line in Launch Options:"
say "$line"
if copy_text "$line"; then say "The line is copied. Paste it there."; fi
say "3. Start LINDA, then start the game."
say ""
say "No speech in the game? Close it and run: bash \"$0\" check"
exit 0
__FILES__
