#!/usr/bin/env bash
# Steam starts the game through this file. It gives F1 to F12 to the game while the game runs, and connects LINDA.
# On KDE a key that has a shortcut, such as F1 for mute, never reaches a game. Those keys go back when the game ends.
#   linux-launch.sh command...   start the game
#   linux-launch.sh --restore    give the keys back to KDE now
self=$(readlink -f -- "$0")
state="${XDG_STATE_HOME:-$HOME/.local/state}/hustle-by-ear/fkeys.json"
# Steam puts its own libraries in front of every program. Only the game may get them: LINDA and Python can break on them.
steam_env=(HBE_LAUNCHER=1) # tells the mod that the F keys are taken care of
for name in LD_PRELOAD LD_LIBRARY_PATH LD_AUDIT; do
    if [ -n "${!name:-}" ]; then steam_env+=("$name=${!name}"); fi
    unset "$name"
done

fkeys() { # free|restore
    command -v python3 >/dev/null 2>&1 && command -v busctl >/dev/null 2>&1 || return 0
    timeout 20 python3 -I - "$1" "$state" <<'PY'
import json, os, subprocess, sys

F_KEYS = range(0x01000030, 0x0100003C)  # Qt's numbers for F1 to F12 without Shift, Control, Alt or Meta


def call(method, signature, *args):
    r = subprocess.run(
        ["busctl", "--user", "--json=short", "--auto-start=no", "--timeout=3", "call", "org.kde.kglobalaccel", "/kglobalaccel",
         "org.kde.KGlobalAccel", method, signature, "--", *map(str, args)],
        capture_output=True, text=True)
    if r.returncode:
        raise OSError(r.stderr.strip())
    return json.loads(r.stdout)["data"] if r.stdout.strip() else None


def set_keys(action, keys):
    call("setForeignShortcut", "asai", len(action), *action, len(keys), *keys)


def free(path):
    held = {}
    for key in F_KEYS:
        for name, text, group, group_text, _, _, keys, _ in call("getGlobalShortcutsByKey", "i", key)[0]:
            held[(group, name)] = {"action": [group, name, group_text, text], "keys": keys}
    if not held:
        return
    # Written first, so the keys can be given back even when the PC loses power during the game.
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path + ".new", "w") as f:
        json.dump(list(held.values()), f)
    os.replace(path + ".new", path)
    for item in held.values():
        set_keys(item["action"], [k for k in item["keys"] if k not in F_KEYS])


def restore(path):
    try:
        with open(path) as f:
            saved = json.load(f)
    except FileNotFoundError:
        return
    for item in saved:
        now = call("shortcut", "as", len(item["action"]), *item["action"])[0]
        left = [k for k in item["keys"] if k not in F_KEYS]
        if [k for k in now if k] == left:
            set_keys(item["action"], item["keys"])
        else:  # changed during the game: keep that, and add the F keys again
            set_keys(item["action"], [k for k in now if k] + [k for k in item["keys"] if k in F_KEYS and k not in now])
    os.remove(path)


try:
    restore(sys.argv[2])  # left over from a game that did not end normally
    if sys.argv[1] == "free":
        free(sys.argv[2])
except (OSError, ValueError, KeyError, TypeError) as e:
    print("Hustle by Ear, F keys:", e, file=sys.stderr)  # no KDE here, or a KDE that works differently
PY
}

if [ "${1:-}" = --restore ]; then fkeys restore; exit; fi
[ $# -gt 0 ] || exit 2
fkeys free
if [ -f "$state" ]; then
    # Waits for the end of this file, also when it is killed. It must not be started below the game: Steam's reaper waits
    # for everything below it, so the two would wait for each other for ever.
    setsid bash -c 'while kill -0 "$1" 2>/dev/null; do sleep 1; done; exec bash "$2" --restore' _ $$ "$self" >/dev/null 2>&1 </dev/null &
fi

linda=$(command -v linda 2>/dev/null)
for p in "$HOME/.nix-profile/bin" "$HOME/.local/state/nix/profile/bin" "/etc/profiles/per-user/${USER:-nobody}/bin" /run/current-system/sw/bin /nix/var/nix/profiles/default/bin "$HOME/.local/bin" /usr/local/bin /usr/bin; do
    if [ -z "$linda" ] && [ -x "$p/linda" ]; then linda="$p/linda"; fi
done
if [ -n "$linda" ]; then set -- "$linda" --wine-exec env "${steam_env[@]}" "$@"; else set -- env "${steam_env[@]}" "$@"; fi
"$@" <&0 &
game=$!
trap 'kill -TERM "$game" 2>/dev/null' TERM INT HUP

below_game() { # is this process part of this game?
    local p=$1
    while [ "${p:-0}" -gt 1 ]; do
        [ "$p" = "$game" ] && return 0
        p=$(ps -o ppid= -p "$p" | tr -d ' ')
    done
    return 1
}
# Proton stays open until every normal Windows program has ended. LINDA's bridge is started by one that never ends by itself,
# so after the game has been gone for 3 seconds, end that one. Steam then sees that the game is closed.
(
    seen=0 gone=0
    while sleep 1 && kill -0 "$game" 2>/dev/null; do
        if pgrep -u "$(id -u)" -f '^[A-Z]:.*Scam With Your Friends\.exe' >/dev/null; then seen=1 gone=0; continue; fi
        gone=$((gone + seen))
        [ "$gone" -ge 3 ] || continue
        gone=0
        for p in $(pgrep -u "$(id -u)" -f '^start\.exe /exec .*linda_wine_bridge'); do
            if below_game "$p"; then kill "$p"; fi
        done
    done
) >/dev/null 2>&1 </dev/null &
wait "$game"
code=$?
while kill -0 "$game" 2>/dev/null; do wait "$game"; code=$?; done # a signal ends wait early
exit "$code"
