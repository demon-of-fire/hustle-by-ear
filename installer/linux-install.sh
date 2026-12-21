#!/usr/bin/env bash
# Hustle by Ear for Linux. Opened from a file manager it uses windows, in a terminal it uses text.
# It copies the mod into the game, sets the game's launch options in Steam, and never goes online.
# build-linux.sh puts the files to install after the last line.
set -u
VERSION="@VERSION@"
NAME="Hustle by Ear"
GAME="Scam With Your Friends"
APPID=4954910
LINDA_URL="https://github.com/getlinda/linda"
OVERRIDE='WINEDLLOVERRIDES="winhttp=n,b"'
file=$0                       # this file, or the copy the program unpacked
self=${HBE_SELF:-$0}          # what the user opened
launcher="$HOME/.local/share/hustle-by-ear/linux-launch.sh" # Steam starts the game through this
if [ -n "${HBE_PACKAGE:-}" ]; then again="Hustle by Ear Setup"; else again="this file"; fi # what to open next time
tmp=$(mktemp -d) || exit 1
cleanup() { rm -rf -- "${tmp:?}"; if [ -n "${HBE_SELF:-}" ]; then rm -f -- "$file"; fi; }
trap cleanup EXIT

have() { command -v "$1" >/dev/null 2>&1; }

usage() {
    cat <<TEXT
$NAME $VERSION for Linux. Open this file to install, update, check or remove the mod.
In a terminal these words also work after the file name:
  install   install or update
  check     say whether the mod and the screen reader work together
  remove    remove the mod and its launch options
Put the game folder at the end if the game is not found by itself.
TEXT
}

# ---------- talking to the user ----------

pick_ui() {
    if [ -t 0 ] && [ -t 1 ]; then ui=text; return; fi
    if [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
        if have zenity; then ui=zenity; return; fi
        if have kdialog; then ui=kdialog; return; fi
        # No dialog program: open $again again inside a terminal window.
        if [ -z "${HBE_TERMINAL:-}" ]; then
            export HBE_TERMINAL=1
            local t
            for t in "ptyxis --" "gnome-terminal --wait --" "kgx --" "mate-terminal --disable-factory -x" "konsole -e" "xfce4-terminal --disable-server -x" "x-terminal-emulator -e" "xterm -e"; do
                # shellcheck disable=SC2086
                if have "${t%% *}"; then $t bash "$file" "$@"; exit; fi
            done
        fi
    fi
    ui=plain
}

speak() { # last resort without any window
    printf '%s\n' "$1"
    if have notify-send; then notify-send "$NAME" "$1" >/dev/null 2>&1; fi
    if have linda; then linda say "$1" >/dev/null 2>&1; elif have spd-say; then spd-say -- "$1" >/dev/null 2>&1; fi
    return 0
}

ask() { # question, word on the yes button
    case $ui in
        zenity) zenity --question --no-markup --width=520 --title="$NAME Setup" --ok-label="$2" --cancel-label="Cancel" --text="$1" 2>/dev/null ;;
        kdialog) kdialog --title "$NAME Setup" --yes-label "$2" --no-label "Cancel" --yesno "$1" 2>/dev/null ;;
        text) printf '%s\n\nPress Enter for yes, or type n and press Enter for no: ' "$1"; local a; read -r a || return 1; case $a in [nN]*) return 1 ;; esac ;;
        *) return 0 ;;
    esac
}

tell() {
    case $ui in
        zenity) zenity --info --no-markup --width=520 --title="$NAME Setup" --text="$1" 2>/dev/null ;;
        kdialog) kdialog --title "$NAME Setup" --msgbox "$1" 2>/dev/null ;;
        text) printf '\n%s\n' "$1"; pause ;;
        *) speak "$1" ;;
    esac
    return 0
}

fail() {
    busy_end
    case $ui in
        zenity) zenity --error --no-markup --width=520 --title="$NAME Setup" --text="$1" 2>/dev/null ;;
        kdialog) kdialog --title "$NAME Setup" --error "$1" 2>/dev/null ;;
        text) printf '\nError: %s\n' "$1" >&2; pause ;;
        *) speak "Error: $1" ;;
    esac
    exit 1
}

pause() { # keeps a terminal window we opened from closing before it is read
    if [ -n "${HBE_TERMINAL:-}" ]; then printf '\nPress Enter to close: '; read -r _; fi
    return 0
}

menu() { # prints install, check or remove
    local q="$NAME is already installed. What do you want to do?" a
    case $ui in
        zenity) a=$(zenity --list --title="$NAME Setup" --text="$q" --width=520 --height=320 --hide-header --column=Choice \
            "Update or repair to version $VERSION" "Check that speech works" "Remove $NAME" 2>/dev/null) || return 1 ;;
        kdialog) a=$(kdialog --title "$NAME Setup" --menu "$q" Update "Update or repair to version $VERSION" Check "Check that speech works" Remove "Remove $NAME" 2>/dev/null) || return 1 ;;
        text) printf '%s\n1. Update or repair to version %s\n2. Check that speech works\n3. Remove %s\nType a number and press Enter, or just Enter for 1: ' "$q" "$VERSION" "$NAME" >&2
            read -r a || return 1; case $a in ""|1) a=Update ;; 2) a=Check ;; 3) a=Remove ;; *) return 1 ;; esac ;;
        *) a=Update ;;
    esac
    case $a in Update*) echo install ;; Check*) echo check ;; Remove*) echo remove ;; *) return 1 ;; esac
}

busy=
busy_start() {
    case $ui in
        zenity) exec 9> >(exec zenity --progress --pulsate --auto-close --no-cancel --width=520 --title="$NAME Setup" --text="$1" >/dev/null 2>&1); busy=1 ;;
        text) printf '%s\n' "$1" ;;
    esac
    return 0
}
busy_end() { if [ -n "$busy" ]; then { echo 100 >&9; } 2>/dev/null; exec 9>&-; busy=; fi; return 0; }

# ---------- Steam ----------

steam_roots() {
    printf '%s\n' "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.steam/debian-installation" \
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" "$HOME/snap/steam/common/.local/share/Steam"
}

# Sets steam_root, and dir unless the user gave the game folder.
find_game() {
    local root vdf lib
    while IFS= read -r root; do
        [ -d "$root/steamapps" ] || continue
        vdf="$root/steamapps/libraryfolders.vdf"
        while IFS= read -r lib; do
            if [ -n "$dir" ]; then [ "$lib/steamapps/common/$GAME" -ef "$dir" ] || continue
            elif [ -f "$lib/steamapps/common/$GAME/$GAME.exe" ]; then dir="$lib/steamapps/common/$GAME"
            else continue; fi
            steam_root=$root
            return 0
        done < <(printf '%s\n' "$root"; [ -f "$vdf" ] && sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*\r\{0,1\}$/\1/p' "$vdf")
    done < <(steam_roots)
    return 0
}

find_linda() {
    local p
    linda=$(command -v linda 2>/dev/null) && return 0
    for p in "$HOME/.nix-profile/bin" "$HOME/.local/state/nix/profile/bin" "/etc/profiles/per-user/${USER:-nobody}/bin" /run/current-system/sw/bin /nix/var/nix/profiles/default/bin "$HOME/.local/bin" /usr/local/bin /usr/bin; do
        if [ -x "$p/linda" ]; then linda="$p/linda"; return 0; fi
    done
    linda=
    return 1
}

steam_kind() {
    case $steam_root in */.var/app/*) echo flatpak ;; */snap/*) echo snap ;; *) echo normal ;; esac
}

steam_cmd() {
    case $(steam_kind) in
        flatpak) flatpak run com.valvesoftware.Steam "$@" ;;
        snap) snap run steam "$@" ;;
        *) steam "$@" ;;
    esac
}

steam_running() { pgrep -u "$(id -u)" -x steam >/dev/null 2>&1; }

close_steam() {
    local i
    steam_cmd -shutdown >/dev/null 2>&1 9>&- </dev/null &
    for i in $(seq 1 120); do
        steam_running || return 0
        sleep 0.5
    done
    return 1
}

open_steam() {
    export -f steam_cmd steam_kind
    export steam_root
    setsid bash -c steam_cmd >/dev/null 2>&1 9>&- </dev/null &
}

# Reads or writes the game's launch options in one localconfig.vdf. Values stay in Steam's own escaped form.
# Reading prints the value. Writing prints the whole new file, and ends with 3 when there is no place for the value.
vdf_options() { # read|write file [new value]
    mode=$1 new=${3:-} want="/software/valve/steam/apps/$APPID" appid=$APPID LC_ALL=C awk '
        function path(   i, p) { p = ""; for (i = 2; i <= depth; i++) p = p "/" tolower(name[i]); return p }
        function tabs(n,   s) { s = ""; while (n-- > 0) s = s "\t"; return s }
        function option(n) { return tabs(n) "\"LaunchOptions\"\t\t\"" ENVIRON["new"] "\"" }
        BEGIN { write = ENVIRON["mode"] == "write"; want = ENVIRON["want"]; apps = want; sub(/\/[^\/]*$/, "", apps) }
        {
            t = $0; gsub(/^[ \t]+|[ \t\r]+$/, "", t)
            if (t == "{") { depth++; name[depth] = pending }
            else if (t == "}") {
                p = path()
                if (p == want && !done) { if (write) print option(depth); done = 1 }
                else if (p == apps && !done) {
                    if (write) { print tabs(depth) "\"" ENVIRON["appid"] "\""; print tabs(depth) "{"; print option(depth + 1); print tabs(depth) "}" }
                    done = 1
                }
                depth--
            }
            else if (match(t, /^"([^"\\]|\\.)*"/)) {
                key = substr(t, 2, RLENGTH - 2); rest = substr(t, RLENGTH + 1); sub(/^[ \t]+/, "", rest)
                if (rest == "") pending = key
                else if (tolower(key) == "launchoptions" && path() == want) {
                    if (write) print option(depth); else print substr(rest, 2, length(rest) - 2)
                    done = 1
                    next
                }
            }
            if (write) print
        }
        END { if (depth != 0 || !done) exit 3 }' "$2"
}

unescape() { printf '%s' "$1" | sed 's/\\\(["\\]\)/\1/g'; }
escape() { printf '%s' "$1" | sed 's/["\\]/\\&/g'; }

without_ours() { # launch options as they were before this mod
    local o
    o=$(printf '%s' "$1" | sed -e 's/WINEDLLOVERRIDES="winhttp=n,b" *//' -e 's#"[^"]*/hustle-by-ear/linux-launch\.sh" *##' -e 's#[^ ]*linda --wine-exec *##' -e 's/ *$//')
    [ "$o" = "%command%" ] && o=
    printf '%s' "$o"
}

with_ours() { # adds the mod to launch options, keeping what the user already had
    local o wrap=""
    o=$(without_ours "$1")
    case $o in *WINEDLLOVERRIDES=*) return 1 ;; esac
    # A Flatpak or Snap Steam can't see the launcher.
    if [ "$(steam_kind)" = normal ]; then wrap="\"$launcher\" "; fi
    case $o in
        *%command%*) printf '%s' "$OVERRIDE ${o%%%command%*}$wrap%command%${o#*%command%}" ;;
        "") printf '%s' "$OVERRIDE $wrap%command%" ;;
        *) printf '%s' "$OVERRIDE $wrap%command% $o" ;;
    esac
}

# Goes through every Steam account on this PC. plan_options fills the lists, write_options saves them.
plan_options() { # with_ours|without_ours
    local f raw old new
    plan_files=() plan_values=() plan_seen=0 plan_bad=0
    [ -n "$steam_root" ] || return 0
    for f in "$steam_root"/userdata/[1-9]*/config/localconfig.vdf; do
        [ -f "$f" ] || continue
        if ! raw=$(vdf_options read "$f"); then plan_bad=1; continue; fi
        plan_seen=$((plan_seen + 1))
        old=$(unescape "$raw")
        if ! new=$($1 "$old"); then plan_bad=1; continue; fi
        if [ "$old" != "$new" ]; then plan_files+=("$f"); plan_values+=("$(escape "$new")"); fi
    done
    return 0
}

write_options() {
    local i f ok=0
    for i in "${!plan_files[@]}"; do
        f=${plan_files[$i]}
        if cp -p -- "$f" "$f.before-hustle-by-ear" && cp -p -- "$f" "$f.new" && vdf_options write "$f" "${plan_values[$i]}" > "$f.new" \
            && [ "$(vdf_options read "$f.new")" = "${plan_values[$i]}" ]; then mv -f -- "$f.new" "$f" || ok=1
        else rm -f -- "$f.new"; ok=1; fi
    done
    return $ok
}

# Changes the launch options, closing and opening Steam when needed. Steam writes its own copy over the file when it closes.
set_options() { # with_ours|without_ours
    local was=0 result=0
    plan_options "$1"
    if [ ${#plan_files[@]} -gt 0 ]; then
        if steam_running; then
            was=1
            close_steam || return 1
            plan_options "$1"
        fi
        write_options || result=1
        if [ $was = 1 ]; then open_steam; fi
    fi
    if [ "$plan_seen" = 0 ] || [ "$plan_bad" = 1 ]; then result=1; fi
    return $result
}

# ---------- what it does ----------

game_running() { pgrep -u "$(id -u)" -f "^[^ ]*[A-Z]:.*$GAME\.exe" >/dev/null 2>&1; }

wait_for_game() {
    while game_running; do
        [ "$ui" != plain ] || fail "The game is running. Close it and open $again again."
        ask "The game is running. Close it, then continue." "Continue" || exit 1
    done
}

do_install() {
    local start line text steam_note=""
    if steam_running; then steam_note=$'\n\nSteam is open. It may close and open again by itself.'; fi
    if [ -z "$chosen" ]; then
        ask "This installs $NAME $VERSION, the screen reader mod for $GAME, and sets the game up in Steam.$steam_note"$'\n\nGame folder:\n'"$dir"$'\n\nInstall now?' "Install" || exit 1
    fi
    wait_for_game
    busy_start "Installing. This can take a minute."
    start=$(LC_ALL=C grep -a -n -x -m 1 '__FILES__' "$file" | cut -d: -f1)
    [ -n "$start" ] || fail "This file is damaged. Download it again."
    # Unpack somewhere else first, so a damaged download changes nothing in the game.
    tail -n "+$((start + 1))" "$file" | tar -xzf - -C "$tmp" 2>/dev/null || fail "This file is damaged. Download it again."
    [ -f "$tmp/BepInEx/plugins/HustleByEar/HustleByEar.dll" ] && [ -f "$tmp/linux-launch.sh" ] || fail "This file is damaged. Download it again."
    mkdir -p "${launcher%/*}" && mv -f -- "$tmp/linux-launch.sh" "$launcher" && chmod 755 "$launcher" || fail "The launcher could not be saved to $launcher"
    cp -R "$tmp/." "$dir/" || fail "The files could not be copied to $dir"
    touch "$mod/HustleByEar.dll"
    rm -rf -- "${dir:?}/BepInEx/plugins/ScamAccess" # the older mod would speak at the same time
    find_linda
    if set_options with_ours; then
        busy_end
        if [ -n "$linda" ]; then text="$NAME $VERSION is installed, and Steam is set up."$'\n\nStart LINDA, then start the game from Steam.'
        else text="$NAME $VERSION is installed, but LINDA was not found on this PC. The game has no speech without it."$'\n\n'"Get LINDA from $LINDA_URL, then open $again again so it can connect the two."; fi
        if [ "$(steam_kind)" != normal ]; then text+=$'\n\nYour Steam is a Flatpak or Snap, which keeps programs apart. If the game stays silent, use the normal Steam package.'; fi
        text+=$'\n\nIn the game, F1 says the keys and F5 opens the full guide.\n\nNo speech? Open '"$again"$' again and choose Check.'
    else
        busy_end
        line=$(with_ours "") || line=
        text="$NAME $VERSION is installed, but the launch options could not be set in Steam. Please do that once yourself."$'\n\n'"In the Steam library, open Properties of $GAME. Put this line in Launch Options:"$'\n\n'"$line"
        if copy_text "$line"; then text+=$'\n\nThe line is copied, so you can paste it there.'; fi
    fi
    tell "$text"
}

copy_text() {
    if [ -n "${WAYLAND_DISPLAY:-}" ] && have wl-copy; then printf '%s' "$1" | wl-copy >/dev/null 2>&1
    elif [ -n "${DISPLAY:-}" ] && have xclip; then printf '%s' "$1" | xclip -selection clipboard >/dev/null 2>&1
    elif [ -n "${DISPLAY:-}" ] && have xsel; then printf '%s' "$1" | xsel --clipboard --input >/dev/null 2>&1
    else return 1; fi
}

do_check() {
    local log="$dir/BepInEx/LogOutput.log" line result code=1
    find_linda
    plan_options with_ours
    if [ ! -f "$mod/HustleByEar.dll" ]; then result="The mod is not installed. Open $again and choose Install."
    elif [ "$(steam_kind)" = normal ] && [ ! -x "$launcher" ]; then result="The program that starts the game is missing. Open $again again and choose Update or repair."
    elif [ -z "$linda" ]; then result="LINDA was not found on this PC. Get it from $LINDA_URL, then open $again again and choose Update or repair."
    elif [ ${#plan_files[@]} -gt 0 ] || [ "$plan_seen" = 0 ] || [ "$plan_bad" = 1 ]; then result="The launch options in Steam are missing or different. Open $again again and choose Update or repair."
    elif [ ! -f "$log" ] || [ "$mod/HustleByEar.dll" -nt "$log" ]; then result="Everything is set up, but the game has not loaded the mod since then. Start LINDA, start the game, close it, then check again."
    else
        line=$(grep -a 'NVDA controller loaded' "$log" | tail -n 1 | tr -d '\r')
        case $line in
            *"loaded: True, NVDA running: True"*) result="Everything works. The mod loaded and reached the screen reader."; code=0 ;;
            *"loaded: True"*) result="The mod loaded but did not reach LINDA. Start LINDA before the game and check again." ;;
            "") result="The mod loader started but the mod did not. Open $again again and choose Update or repair." ;;
            *) result="The mod loaded but its speech file did not. Open $again again and choose Update or repair." ;;
        esac
    fi
    tell "$result"
    return $code
}

do_remove() {
    ask "This removes $NAME and its launch options in Steam. Your game saves stay."$'\n\nRemove now?' "Remove" || exit 1
    wait_for_game
    busy_start "Removing. This can take a minute."
    rm -rf -- "${mod:?}" || fail "The mod could not be removed from $mod"
    find_linda
    if [ -x "$launcher" ]; then "$launcher" --restore; fi
    # Without the launch options gone, Steam still needs the launcher to start the game.
    if set_options without_ours; then rm -rf -- "${launcher%/*}"; busy_end; tell "$NAME is removed."
    else busy_end; tell "$NAME is removed. Please clear the game's Launch Options in Steam yourself."; fi
}

action=
case "${1:-}" in
    install|check|remove) action=$1 ;;
    -h|--help|help) usage; exit 0 ;;
esac
pick_ui "$@"
chosen=$action
[ -z "$action" ] || shift
dir=${1:-} steam_root="" linda=""
dir=${dir%/}
if [ -n "$dir" ] && [ ! -f "$dir/$GAME.exe" ]; then fail "That folder does not contain $GAME.exe: $dir"; fi
find_game
[ -n "$dir" ] || fail "$GAME was not found. Install it in Steam first, then open $again again."
mod="$dir/BepInEx/plugins/HustleByEar"
if [ -z "$action" ]; then
    action=install
    if [ -f "$mod/HustleByEar.dll" ]; then action=$(menu) || exit 1; chosen=menu; fi
fi
"do_$action"
exit
__FILES__
