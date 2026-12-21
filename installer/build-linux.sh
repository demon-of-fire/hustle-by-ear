#!/usr/bin/env bash
# Builds the Linux installer in two steps, because the files come from a Windows PC and the program from Linux.
#   build-linux.sh           on Windows, after build-installers.ps1: makes Hustle-by-Ear-Linux.sh
#   build-linux.sh files X   makes Hustle-by-Ear-Linux.sh from folder X, which has the files that go in the game folder
#   build-linux.sh program   on Linux: puts the current Linux scripts into that file, then makes Hustle-by-Ear-Linux.tar.gz
#                            and Hustle-by-Ear-Linux.deb from it. GitHub does this, see .github/workflows/linux.yml
#   build-linux.sh deb       the same without the tar.gz, for a PC without musl-gcc
set -eu
cd "$(dirname "$0")"
script="Hustle-by-Ear-Linux.sh"
version=$(sed -n 's/.*Version = "\([0-9.]*\)".*/\1/p' ../Updater.cs)

pack() { # folder with the game files: writes the script with those files at its end
    { tr -d '\r' < linux-install.sh | sed "s/@VERSION@/$version/"; tar --owner=0 --group=0 --mode=u+rwX,go+rX -czf - -C "$1" . -C "$launch" linux-launch.sh; } > "$script.new"
    mv -f "$script.new" "$script"
    echo "Built $script (version $version)"
}

work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
launch="$work/launch"
mkdir "$launch"
tr -d '\r' < linux-launch.sh > "$launch/linux-launch.sh"
if [ "${1:-}" = files ]; then
    pack "$2"
    exit
fi
if [ $# = 0 ]; then
    pack "$(cygpath -u "$TEMP")/HustleByEarBuild/plain/stage"
    exit
fi

mkdir "$work/files"
start=$(LC_ALL=C grep -a -n -x -m 1 '__FILES__' "$script" | cut -d: -f1)
tail -n "+$((start + 1))" "$script" | tar -xzf - -C "$work/files"
rm -f "$work/files/linux-launch.sh"
pack "$work/files"

# The package puts Hustle by Ear Setup in the app menu. The game is in the user's own Steam folder, so Setup installs the mod there.
# Setup also starts by itself after the package is installed, for the person at the screen, so one click is enough.
deb="$work/deb"
install -D -m 644 "$script" "$deb/usr/share/hustle-by-ear/setup.sh"
install -D -m 644 hustle-by-ear.desktop "$deb/usr/share/applications/hustle-by-ear.desktop"
install -d "$deb/usr/bin" "$deb/DEBIAN"
printf '#!/bin/sh\nHBE_PACKAGE=1 exec bash /usr/share/hustle-by-ear/setup.sh "$@"\n' > "$deb/usr/bin/hustle-by-ear"
chmod 755 "$deb/usr/bin/hustle-by-ear"
cat > "$deb/DEBIAN/control" <<TEXT
Package: hustle-by-ear
Version: $version
Architecture: all
Maintainer: demon of fire <266537849+demon-of-fire@users.noreply.github.com>
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: bash, python3, procps, systemd
Recommends: zenity | kdialog
Section: contrib/games
Priority: optional
Homepage: https://github.com/demon-of-fire/hustle-by-ear
Description: Screen reader mod for Scam With Your Friends
 Installs the mod in your Steam copy of the game right away. Open
 "Hustle by Ear Setup" in the app menu to check, repair or remove it.
 The mod speaks through the LINDA screen reader.
TEXT
cat > "$deb/DEBIAN/postinst" <<'TEXT'
#!/bin/sh
set -e
[ "$1" = configure ] || exit 0
echo "To install, check or remove the mod later, open Hustle by Ear Setup from the app menu."
seat=$(loginctl show-seat seat0 -p ActiveSession --value 2>/dev/null) || seat=
[ -n "$seat" ] || exit 0
user=$(loginctl show-session "$seat" -p Name --value 2>/dev/null) || user=
class=$(loginctl show-session "$seat" -p Class --value 2>/dev/null) || class=
if [ -n "$user" ] && [ "$user" != root ] && [ "$class" = user ]; then
    # KillMode: Setup may open Steam again, and Steam has to stay open when Setup ends.
    systemd-run --quiet --property=KillMode=process --user --machine="$user@.host" --collect /usr/bin/hustle-by-ear install || echo "Setup could not start by itself. Open Hustle by Ear Setup from the app menu."
fi
TEXT
cat > "$deb/DEBIAN/prerm" <<'TEXT'
#!/bin/sh
set -e
if [ "$1" = remove ]; then echo "The mod stays in the game folder. To remove it there too, run hustle-by-ear remove before you remove this package."; fi
TEXT
chmod 755 "$deb/DEBIAN/postinst" "$deb/DEBIAN/prerm"
chmod -R go-w "$deb"
dpkg-deb --root-owner-group -Zxz --build "$deb" Hustle-by-Ear-Linux.deb
if [ "$1" = deb ]; then exit; fi

musl-gcc -static -no-pie -Os -s -Wall -Werror -o "$work/start" linux-start.c
{ cat "$work/start"; printf '\n__SCRIPT__\n'; cat "$script"; } > "$work/Hustle-by-Ear"
chmod 755 "$work/Hustle-by-Ear"
tar -C "$work" --owner=0 --group=0 -czf Hustle-by-Ear-Linux.tar.gz Hustle-by-Ear
echo "Built Hustle-by-Ear-Linux.tar.gz"
