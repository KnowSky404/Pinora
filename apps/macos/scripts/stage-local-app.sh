#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")/.."
swift build "$@"
bin_path="$(swift build "$@" --show-bin-path)"
mkdir -p .build/local
staging="$(mktemp -d "$PWD/.build/local/stage.XXXXXXXX")"
app="$staging/Pinora.app"
mkdir -p "$app/Contents/MacOS"
install -m 755 "$bin_path/Pinora" "$app/Contents/MacOS/Pinora"
install -m 644 Info.plist "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist" >/dev/null
codesign --force --sign - "$app"
codesign --verify --strict "$app"
printf '%s\n' "$app"
