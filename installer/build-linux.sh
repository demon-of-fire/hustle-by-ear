#!/usr/bin/env bash
# Builds the Linux installer in two steps, because the files come from a Windows PC and the program from Linux.
#   build-linux.sh           on Windows, after build-installers.ps1: makes Hustle-by-Ear-Linux.sh
#   build-linux.sh program   on Linux: makes Hustle-by-Ear-Linux.tar.gz from that file. GitHub does this, see .github/workflows/linux.yml
set -eu
cd "$(dirname "$0")"
script="Hustle-by-Ear-Linux.sh"
if [ "${1:-}" = program ]; then
    work=$(mktemp -d)
    musl-gcc -static -no-pie -Os -s -Wall -Werror -o "$work/start" linux-start.c
    { cat "$work/start"; printf '\n__SCRIPT__\n'; cat "$script"; } > "$work/Hustle-by-Ear"
    chmod 755 "$work/Hustle-by-Ear"
    tar -C "$work" --owner=0 --group=0 -czf Hustle-by-Ear-Linux.tar.gz Hustle-by-Ear
    rm -rf "${work:?}"
    echo "Built Hustle-by-Ear-Linux.tar.gz"
    exit
fi
stage="$(cygpath -u "$TEMP")/HustleByEarBuild/plain/stage"
version=$(sed -n 's/.*Version = "\([0-9.]*\)".*/\1/p' ../Updater.cs)
{ tr -d '\r' < linux-install.sh | sed "s/@VERSION@/$version/"; tar -C "$stage" --owner=0 --group=0 --mode=u+rwX,go+rX -czf - .; } > "$script"
echo "Built $script (version $version)"
