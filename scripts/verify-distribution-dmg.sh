#!/usr/bin/env bash
set -euo pipefail

dmg=$1
version=$2
directory=$(mktemp -d "${TMPDIR:-/tmp}/pinora-dmg.XXXXXXXX")
mount="$directory/mount"
mkdir "$mount"
attached=false
cleanup() {
  if $attached; then
    hdiutil detach "$mount" || hdiutil detach -force "$mount" || return
  fi
  if [[ -d "$mount" ]]; then rmdir "$mount"; fi
  rmdir "$directory"
}
trap cleanup EXIT
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)

hdiutil verify "$dmg"
hdiutil attach -readonly -nobrowse -mountpoint "$mount" "$dmg"
attached=true
app_exe=$(python3 "$script_dir/distribution.py" app "$mount" "$version")
minimum=$(python3 -c 'import json, sys; print(json.load(open(sys.argv[1]))["bundle"]["macOS"]["minimumSystemVersion"])' \
  "$script_dir/../src-tauri/tauri.conf.json")
# The optional system Translation helper only runs on macOS 26+.
helper="$(dirname -- "$app_exe")/pinora-apple-translation"
verify_executable() {
  local binary=$1 minos=$2
  test -x "$binary"
  test "$(lipo -archs "$binary")" = arm64
  xcrun vtool -show-build "$binary" |
    awk -v min="$minos" '$1 == "minos" && ($2 == min || $2 == min ".0") { found = 1 } END { exit !found }'
}
verify_executable "$app_exe" "$minimum"
verify_executable "$helper" 26.0
