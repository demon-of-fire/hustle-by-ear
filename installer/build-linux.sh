#!/usr/bin/env bash
# Builds Hustle-by-Ear-Linux.sh from the files build-installers.ps1 collected. Run that script first.
set -eu
cd "$(dirname "$0")"
stage="$(cygpath -u "$TEMP")/HustleByEarBuild/plain/stage"
version=$(sed -n 's/.*Version = "\([0-9.]*\)".*/\1/p' ../Updater.cs)
out="Hustle-by-Ear-Linux.sh"
{ tr -d '\r' < linux-install.sh | sed "s/@VERSION@/$version/"; tar -C "$stage" --owner=0 --group=0 --mode=u+rwX,go+rX -czf - .; } > "$out"
echo "Built $out (version $version)"
