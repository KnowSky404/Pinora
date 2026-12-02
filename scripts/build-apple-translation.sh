#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "$0")/.."

sdk_version() {
  xcrun --sdk macosx --show-sdk-version 2>/dev/null || true
}

sdk=$(sdk_version)
if [[ ! ${sdk%%.*} =~ ^[0-9]+$ ]] || (( ${sdk%%.*} < 26 )); then
  for toolchain in /Applications/Xcode_26*.app/Contents/Developer; do
    [[ -d $toolchain ]] || continue
    export DEVELOPER_DIR=$toolchain
    sdk=$(sdk_version)
    [[ ${sdk%%.*} =~ ^[0-9]+$ ]] && (( ${sdk%%.*} >= 26 )) && break
  done
fi
if [[ ! ${sdk%%.*} =~ ^[0-9]+$ ]] || (( ${sdk%%.*} < 26 )); then
  printf 'Apple translation requires an Xcode toolchain with the macOS 26 SDK.\n' >&2
  exit 1
fi

case "${TAURI_ENV_TARGET_TRIPLE:-}" in
  aarch64-apple-darwin) architecture=arm64 ;;
  x86_64-apple-darwin) architecture=x86_64 ;;
  *) architecture=$(uname -m) ;;
esac

output=src-tauri/binaries
mkdir -p -- "$output"
scratch=$(mktemp -d "$output/.apple-translation.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
xcrun --sdk macosx swiftc -O -parse-as-library \
  -target "$architecture-apple-macos26.0" \
  -sdk "$(xcrun --sdk macosx --show-sdk-path)" \
  src-tauri/apple-translation.swift -o "$scratch/pinora-apple-translation"
mv -f -- "$scratch/pinora-apple-translation" "$output/pinora-apple-translation"
