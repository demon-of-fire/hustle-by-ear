#!/usr/bin/env bash
# Tests Hustle-by-Ear-Linux.tar.gz on Linux with a made-up Steam folder, a stand-in for Steam and real windows.
# Needs a display: xvfb-run. With HBE_NO_WINDOWS=1 it stops before the windows. GitHub runs it, see .github/workflows/linux.yml
set -u
cd "$(dirname "$0")" || exit 1
H=$(mktemp -d) || exit 1
export HOME="$H/home" PATH="$H/bin:$PATH"
export GTK_USE_PORTAL=0 NO_AT_BRIDGE=1 GTK_A11Y=none # this machine has no desktop services to wait for
out="$H/out"; shots="${SHOTS:-$H/shots}"
mkdir -p "$HOME" "$H/bin" "$H/unpacked" "$shots"
tar -xzf Hustle-by-Ear-Linux.tar.gz -C "$H/unpacked"
P="$H/unpacked/Hustle-by-Ear"
bad=0 round=0
ok() { echo "ok   $1"; }
no() { echo "FAIL $1"; bad=1; }
is() { if [ "$2" = "$3" ]; then ok "$1"; else no "$1"; printf '  wanted: %s\n  got:    %s\n' "$3" "$2"; fi; }
has() { if grep -qF -- "$2" "$out"; then ok "$1"; else no "$1"; sed 's/^/  /' "$out"; fi; }

# Stand-in for Steam: runs until told to shut down, then writes its own settings over the file as Steam does.
cat > "$H/bin/steam" <<'X'
#!/bin/bash
if [ "${1:-}" = -shutdown ]; then touch "$HOME/steam.stop"; exit; fi
mv -f "$HOME/steam.stop" "$HOME/steam.old" 2>/dev/null; echo start >> "$HOME/steam.log"
f="$HOME/.local/share/Steam/userdata/123/config/localconfig.vdf"; mine=$(cat "$f")
while [ ! -e "$HOME/steam.stop" ]; do sleep 0.1; done
sleep 1; printf '%s\n' "$mine" > "$f"
X
printf '#!/bin/sh\necho "linda $*" >> "$HOME/linda.log"\n' > "$H/linda"
chmod +x "$H/bin/steam" "$H/linda"

new_steam() { # launch options line for the game, or nothing. Every call gets its own home folder.
    touch "$HOME/steam.stop"; while pgrep -x steam >/dev/null; do sleep 0.1; done
    round=$((round + 1)); export HOME="$H/home$round"
    steam="$HOME/.local/share/Steam"; lib="$HOME/My Games/Lib"; game="$lib/steamapps/common/Scam With Your Friends"
    conf="$steam/userdata/123/config/localconfig.vdf"; log="$game/BepInEx/LogOutput.log"
    mkdir -p "$steam/steamapps" "$(dirname "$conf")" "$game/BepInEx/plugins/ScamAccess"
    touch "$game/Scam With Your Friends.exe"
    printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' "$steam" "$lib" > "$steam/steamapps/libraryfolders.vdf"
    {
        printf '"UserLocalConfigStore"\n{\n\t"friends"\n\t{\n\t\t"PersonaName"\t\t"a \\"b\\" } {"\n\t\t"4954910"\t\t"no"\n\t}\n\t"Software"\n\t{\n\t\t"Valve"\n\t\t{\n\t\t\t"Steam"\n\t\t\t{\n\t\t\t\t"apps"\n\t\t\t\t{\n'
        printf '\t\t\t\t\t"10"\n\t\t\t\t\t{\n\t\t\t\t\t\t"LaunchOptions"\t\t"-keep"\n\t\t\t\t\t}\n'
        if [ "${1:-}" != absent ]; then printf '\t\t\t\t\t"4954910"\n\t\t\t\t\t{\n\t\t\t\t\t\t"LastPlayed"\t\t"1"\n%s\t\t\t\t\t}\n' "${1:-}"; fi
        printf '\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n'
    } > "$conf"
    cp "$conf" "$H/before.vdf"
}
value() { awk '/^\t\t\t\t\t"4954910"$/ { a = 1 } a && /LaunchOptions/ { sub(/^[^"]*"LaunchOptions"\t\t/, ""); print; exit } a && /^\t\t\t\t\t}/ { exit }' "$conf"; }
text() { printf "$1" > "$H/in"; shift; timeout 100 script -qec "$(printf '%q ' "$P" "$@")" /dev/null < "$H/in" > "$out" 2>&1; }
window() { # waits for a window, takes a picture, presses the keys
    local id="" name=$1 shot=$2
    for _ in $(seq 1 600); do id=$(xdotool search --onlyvisible --name "$name" 2>/dev/null | tail -1); [ -n "$id" ] && break; sleep 0.1; done
    [ -n "$id" ] || { no "window $name ($shot)"; import -window root "$shots/$shot-missing.png"; return 1; }
    timeout 5 xdotool windowactivate --sync "$id" 2>/dev/null; sleep 1.5; import -window root "$shots/$shot.png"; shift 2; xdotool key --clearmodifiers "$@"
    return 0
}
closed() { for _ in $(seq 1 50); do xdotool search --onlyvisible --name "Hustle by Ear Setup" >/dev/null 2>&1 || return 0; sleep 0.1; done; }
gone() { # the installer must be finished
    for _ in $(seq 1 100); do pgrep -f "bash /tmp/tmp[.][A-Za-z0-9]*( |$)" >/dev/null || return 0; sleep 0.1; done
    no "the installer did not end"; pgrep -af "tmp/tmp[.]|zenity" | cut -c1-200 | sed 's/^/  /'; import -window root "$shots/not-ended-$round.png"; pkill zenity; pkill -f "bash /tmp/tmp[.][A-Za-z0-9]*( |$)"
}
plain='WINEDLLOVERRIDES=\"winhttp=n,b\"'
launcher() { printf '\\"%s/.local/share/hustle-by-ear/linux-launch.sh\\"' "$HOME"; }

is "opens as a program" "$(file -b --mime-type "$P")" application/x-executable
if [ -x "$P" ]; then ok "unpacked as a program"; else no "unpacked as a program"; fi
"$P" --help > "$out" 2>&1; has "help" "Open this file to install"

text '\n'; has "no game" "was not found. Install it in Steam first"
new_steam; text '\n'
if [ -x /usr/local/bin/linda ] || [ -x /usr/bin/linda ]; then echo "skip installed without LINDA: this PC has it"; else has "installed without LINDA" "LINDA was not found on this PC"; fi
is "options without LINDA" "$(value)" "\"$plain $(launcher) %command%\""
if [ -f "$game/BepInEx/plugins/HustleByEar/HustleByEar.dll" ] && [ -f "$game/winhttp.dll" ] && [ ! -e "$game/BepInEx/plugins/ScamAccess" ]; then ok "files"; else no "files"; fi

cp "$H/linda" "$H/bin/linda"
text '1\n'; has "update with LINDA" "Start LINDA, then start the game"; has "says what to open for a check" "Open this file again and choose Check"
is "options with LINDA" "$(value)" "\"$plain $(launcher) %command%\""
is "nothing else changed" "$(diff "$H/before.vdf" "$conf" | grep -c '^[<>]')" 1
text '2\n'; has "check before the first start" "has not loaded the mod since then"
printf '[Info] NVDA controller loaded: True, NVDA running: True\r\n' > "$log"; touch -d '+1 minute' "$log"; text '2\n'; has "check works" "Everything works"
printf '[Info] NVDA controller loaded: True, NVDA running: False\r\n' > "$log"; touch -d '+1 minute' "$log"; text '2\n'; has "check without LINDA running" "did not reach LINDA"
text '3\n\n'; has "remove" "is removed."; is "options empty again" "$(value)" '""'
if [ ! -e "$HOME/.local/share/hustle-by-ear" ]; then ok "launcher gone"; else no "launcher gone"; fi
if [ ! -e "$game/BepInEx/plugins/HustleByEar" ]; then ok "mod folder gone"; else no "mod folder gone"; fi

new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"gamemoderun %command% -x \\"a b\\""\n'; text '\n'
is "keeps the user's options" "$(value)" "\"$plain gamemoderun $(launcher) %command% -x \\\"a b\\\"\""
text '3\n\n'; is "gives them back" "$(value)" '"gamemoderun %command% -x \"a b\""'
new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"-windowed"\n'; text '\n'; is "keeps plain options" "$(value)" "\"$plain $(launcher) %command% -windowed\""
new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"WINEDLLOVERRIDES=dxgi=n %command%"\n'; text '\n'; has "other overrides are left to the user" "could not be set in Steam"
if cmp -s "$conf" "$H/before.vdf"; then ok "settings untouched"; else no "settings untouched"; fi
new_steam absent; text '\n'; is "game not in the settings yet" "$(value)" "\"$plain $(launcher) %command%\""
new_steam; printf '"UserLocalConfigStore"\n{\n' > "$conf"; text '\n'; has "broken settings file" "Put this line in Launch Options"; is "broken file untouched" "$(wc -l < "$conf")" 2
new_steam; text 'n\n'; if [ ! -e "$game/winhttp.dll" ]; then ok "answering no changes nothing"; else no "answering no changes nothing"; fi
head -c 300000 "$P" > "$H/cut"; chmod +x "$H/cut"; P2=$P; P="$H/cut"; text '\n'; P=$P2; has "damaged download" "This file is damaged"
if [ ! -e "$game/winhttp.dll" ]; then ok "damaged download changes nothing"; else no "damaged download changes nothing"; fi

new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"WINEDLLOVERRIDES=\\"winhttp=n,b\\" /usr/bin/linda --wine-exec %command%"\n'; text '\n'
is "replaces the options of 3.3.0" "$(value)" "\"$plain $(launcher) %command%\""

# The launcher, with a stand-in for KDE that keeps shortcuts in a file: F1 is mute, F4 is only F4, Alt F1 is something else
start="$HOME/.local/share/hustle-by-ear/linux-launch.sh" keys="$HOME/keys.json" saved="$HOME/.local/state/hustle-by-ear/fkeys.json"
cat > "$H/bin/busctl" <<'X'
#!/usr/bin/env python3
import json, os, sys
f = os.environ["HOME"] + "/keys.json"; k = json.load(open(f)); a = sys.argv[sys.argv.index("org.kde.KGlobalAccel") + 1:]
method, args = a[0], a[3:]
if method == "getGlobalShortcutsByKey":
    print(json.dumps({"data": [[[n, "t", g, "gt", "default", "d", v, v] for g, n, v in k if int(args[0]) in v]]})); sys.exit()
n = int(args[0]); group, name = args[1:3]; row = [r for r in k if r[0] == group and r[1] == name][0]
if method == "shortcut": print(json.dumps({"data": [row[2]]}))
if method == "setForeignShortcut": row[2] = [int(x) for x in args[n + 2:]]; assert len(row[2]) == int(args[n + 1]); json.dump(k, open(f, "w"))
X
chmod +x "$H/bin/busctl"
all='[["kmix", "mute", [16777329, 16777264]], ["dim.desktop", "_launch", [16777267]], ["kwin", "menu", [150994992]]]'
none='[["kmix", "mute", [16777329]], ["dim.desktop", "_launch", []], ["kwin", "menu", [150994992]]]'
printf '%s' "$all" > "$keys"; printf '#!/bin/sh\nshift; exec "$@"\n' > "$H/bin/linda"
LD_LIBRARY_PATH=/steam/libs "$start" sh -c 'cp "$HOME/keys.json" "$HOME/during.json"; echo "$LD_LIBRARY_PATH|$1|$HBE_LAUNCHER" > "$HOME/game.txt"; exit 7' _ "a b"; is "the game's exit code" $? 7
is "F keys are free during the game" "$(cat "$HOME/during.json")" "$none"
is "the game gets Steam's libraries and its words" "$(cat "$HOME/game.txt")" "/steam/libs|a b|1"
for _ in $(seq 1 60); do [ -e "$saved" ] || break; sleep 0.1; done
is "F keys are back after the game" "$(cat "$keys")" "$all"
"$start" sleep 60 & sleep 2; kill -9 $!; for _ in $(seq 1 60); do [ -e "$saved" ] || break; sleep 0.1; done
is "F keys are back after a crash" "$(cat "$keys")" "$all"
# Steam's reaper adopts everything started below it and waits for all of it.
cat > "$H/reaper" <<'X'
#!/usr/bin/env python3
import ctypes, os, subprocess, sys
ctypes.CDLL(None).prctl(36, 1, 0, 0, 0)
subprocess.Popen(sys.argv[1:])
try:
    while True: os.wait()
except ChildProcessError: pass
X
chmod +x "$H/reaper"; timeout -k 1 10 "$start" "$H/reaper" sleep 1; is "ends together with Steam's reaper" $? 0
for _ in $(seq 1 60); do [ -e "$saved" ] || break; sleep 0.1; done; is "F keys are back after the reaper" "$(cat "$keys")" "$all"
# Proton stays open while LINDA's bridge runs, so the launcher has to end the bridge after the game. Another game keeps its own.
cat > "$H/proton" <<'X'
#!/bin/bash
(exec -a "start.exe /exec /x/linda_wine_bridge64.exe --system" sleep 60) &
(exec -a 'S:\common\Scam With Your Friends\Scam With Your Friends.exe' sleep 3) &
wait
X
chmod +x "$H/proton"; (exec -a "start.exe /exec /other/linda_wine_bridge64.exe --system" sleep 60) & other=$!
timeout -k 1 20 "$start" "$H/proton"; is "ends when the game ends, with LINDA's bridge open" $? 0
if kill -0 $other 2>/dev/null; then ok "another game's bridge stays"; else no "another game's bridge stays"; fi; kill $other
for _ in $(seq 1 60); do [ -e "$saved" ] || break; sleep 0.1; done; is "F keys are back after the bridge" "$(cat "$keys")" "$all"
printf '#!/bin/sh\nexit 1\n' > "$H/bin/busctl"; "$start" true 2>/dev/null; is "starts without KDE" $? 0
rm "$H/bin/busctl"; cp "$H/linda" "$H/bin/linda"
[ -n "${HBE_NO_WINDOWS:-}" ] && exit $bad

# With windows, and with Steam open
new_steam; (setsid steam >/dev/null 2>&1 &); while ! pgrep -x steam >/dev/null; do sleep 0.1; done
(cd "$HOME" && setsid "$P" </dev/null >"$H/gui.txt" 2>&1 &)
window "Hustle by Ear Setup" 1-install Return && closed
for _ in $(seq 1 300); do [ "$(grep -c start "$HOME/steam.log")" = 2 ] && break; sleep 0.1; done
closed; window "Hustle by Ear Setup" 2-done Return; gone
is "windows: options" "$(value)" "\"$plain $(launcher) %command%\""
is "windows: Steam closed and opened again" "$(grep -c start "$HOME/steam.log")" 2
(cd "$HOME" && setsid "$P" </dev/null >>"$H/gui.txt" 2>&1 &)
window "Hustle by Ear Setup" 3-menu Escape; gone

# From file managers: select the file and press Enter, or double click it in Files (GNOME)
for fm in "caja --no-desktop" nautilus thunar nemo pcmanfm; do
    command -v "${fm%% *}" >/dev/null || continue
    new_steam
    folder="$H/unpacked"; [ "$fm" = nautilus ] && folder="--select $P"
    # shellcheck disable=SC2086
    (cd "$HOME" && setsid $fm $folder </dev/null >/dev/null 2>&1 &)
    if window "unpacked" "fm-${fm%% *}" Right; then
        sleep 1; xdotool key Home; sleep 0.5; import -window root "$shots/fm-${fm%% *}-chosen.png"; if [ "$fm" = nautilus ]; then xdotool mousemove 478 300 click --repeat 2 --delay 120 1; else xdotool key Return; fi
        # PCManFM asks first
        if [ "$fm" = pcmanfm ]; then window "Execute File" fm-pcmanfm-asks Return; fi
        if window "Hustle by Ear Setup" "fm-${fm%% *}-opened" Escape; then ok "${fm%% *}: opens the installer"; fi
    fi
    gone; pkill -x "${fm%% *}"; sleep 0.5
done
exit $bad
