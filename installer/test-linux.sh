#!/usr/bin/env bash
# Tests Hustle-by-Ear-Linux.tar.gz on Linux with a made-up Steam folder, a stand-in for Steam and real windows.
# Needs a display: xvfb-run. GitHub runs it, see .github/workflows/linux.yml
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
wrap="$H/bin/linda --wine-exec"

is "opens as a program" "$(file -b --mime-type "$P")" application/x-executable
if [ -x "$P" ]; then ok "unpacked as a program"; else no "unpacked as a program"; fi
"$P" --help > "$out" 2>&1; has "help" "Open this file to install"

text '\n'; has "no game" "was not found. Install it in Steam first"
new_steam; text '\n'
has "installed without LINDA" "LINDA was not found on this PC"
is "options without LINDA" "$(value)" "\"$plain %command%\""
if [ -f "$game/BepInEx/plugins/HustleByEar/HustleByEar.dll" ] && [ -f "$game/winhttp.dll" ] && [ ! -e "$game/BepInEx/plugins/ScamAccess" ]; then ok "files"; else no "files"; fi

cp "$H/linda" "$H/bin/linda"
text '1\n'; has "update with LINDA" "Start LINDA, then start the game"
is "options with LINDA" "$(value)" "\"$plain $wrap %command%\""
is "nothing else changed" "$(diff "$H/before.vdf" "$conf" | grep -c '^[<>]')" 1
text '2\n'; has "check before the first start" "has not loaded the mod since then"
printf '[Info] NVDA controller loaded: True, NVDA running: True\r\n' > "$log"; touch -d '+1 minute' "$log"; text '2\n'; has "check works" "Everything works"
printf '[Info] NVDA controller loaded: True, NVDA running: False\r\n' > "$log"; touch -d '+1 minute' "$log"; text '2\n'; has "check without LINDA running" "did not reach LINDA"
text '3\n\n'; has "remove" "is removed."; is "options empty again" "$(value)" '""'
if [ ! -e "$game/BepInEx/plugins/HustleByEar" ]; then ok "mod folder gone"; else no "mod folder gone"; fi

new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"gamemoderun %command% -x \\"a b\\""\n'; text '\n'
is "keeps the user's options" "$(value)" "\"$plain gamemoderun $wrap %command% -x \\\"a b\\\"\""
text '3\n\n'; is "gives them back" "$(value)" '"gamemoderun %command% -x \"a b\""'
new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"-windowed"\n'; text '\n'; is "keeps plain options" "$(value)" "\"$plain $wrap %command% -windowed\""
new_steam $'\t\t\t\t\t\t"LaunchOptions"\t\t"WINEDLLOVERRIDES=dxgi=n %command%"\n'; text '\n'; has "other overrides are left to the user" "could not be set in Steam"
if cmp -s "$conf" "$H/before.vdf"; then ok "settings untouched"; else no "settings untouched"; fi
new_steam absent; text '\n'; is "game not in the settings yet" "$(value)" "\"$plain $wrap %command%\""
new_steam; printf '"UserLocalConfigStore"\n{\n' > "$conf"; text '\n'; has "broken settings file" "Put this line in Launch Options"; is "broken file untouched" "$(wc -l < "$conf")" 2
new_steam; text 'n\n'; if [ ! -e "$game/winhttp.dll" ]; then ok "answering no changes nothing"; else no "answering no changes nothing"; fi
head -c 300000 "$P" > "$H/cut"; chmod +x "$H/cut"; P2=$P; P="$H/cut"; text '\n'; P=$P2; has "damaged download" "This file is damaged"
if [ ! -e "$game/winhttp.dll" ]; then ok "damaged download changes nothing"; else no "damaged download changes nothing"; fi

# With windows, and with Steam open
new_steam; (setsid steam >/dev/null 2>&1 &); while ! pgrep -x steam >/dev/null; do sleep 0.1; done
(cd "$HOME" && setsid "$P" </dev/null >"$H/gui.txt" 2>&1 &)
window "Hustle by Ear Setup" 1-install Return && closed
for _ in $(seq 1 300); do [ "$(grep -c start "$HOME/steam.log")" = 2 ] && break; sleep 0.1; done
closed; window "Hustle by Ear Setup" 2-done Return; gone
is "windows: options" "$(value)" "\"$plain $wrap %command%\""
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
