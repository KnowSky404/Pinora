#!/usr/bin/env bash
set -euo pipefail

classify() {
  local path docs=0 frontend=0 core=0 unknown=0
  while IFS= read -r -d '' path; do
    case "$path" in
      docs/workflow.md|docs/development.md|docs/risks-and-acceptance.md)
        unknown=1 ;;
      README.md|README.en.md|docs/*.md)
        docs=1 ;;
      src/*.ts|src/*.tsx|src/*.css)
        frontend=1 ;;
      crates/pinora-core/src/*.rs)
        core=1 ;;
      *)
        unknown=1 ;;
    esac
  done

  if (( unknown || (core && (frontend || docs)) )); then
    printf '%s\n' all
  elif (( frontend )); then
    printf '%s\n' frontend
  elif (( core )); then
    printf '%s\n' core
  elif (( docs )); then
    printf '%s\n' docs
  else
    printf '%s\n' all
  fi
}

if [[ $# -ne 2 || ! $1 =~ ^[0-9a-f]{40}$ || ! $2 =~ ^[0-9a-f]{40}$ ]]; then
  printf '%s\n' all
  exit 0
fi

# Treat renames as a deletion plus an addition so neither path can hide impact.
if scope=$(git --no-pager diff --no-ext-diff --no-renames --name-only -z "$1" "$2" -- | classify); then
  printf '%s\n' "$scope"
else
  printf '%s\n' all
fi
