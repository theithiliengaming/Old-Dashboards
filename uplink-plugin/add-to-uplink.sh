#!/usr/bin/env bash
# Adds the Dashes plugin to a copy of Co-Driver-App:  bash uplink-plugin/add-to-uplink.sh <folder>
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
uplink="$(cd "$1" && pwd)"
[ -d "$uplink/src/Uplink.Panel" ] || { echo "$uplink isn't a copy of Co-Driver-App"; exit 1; }
git -C "$uplink" apply --ignore-whitespace "$here/uplink-plugin/uplink.patch"
for p in Uplink.Dashes Uplink.Dashes.Views Uplink.Dashes.App; do cp -r "$here/src/$p" "$uplink/src/"; rm -rf "$uplink/src/$p/bin" "$uplink/src/$p/obj"; done
cp -r "$here/uplink-plugin/files/." "$uplink/"
echo "Dashes added to $uplink"
