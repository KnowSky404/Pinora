#!/usr/bin/env bash
set -euo pipefail
export GIT_NO_REPLACE_OBJECTS=1

if (( $# < 1 || $# > 2 )); then
  printf 'Usage: bash scripts/verify-pr.sh BASE [HEAD]\n' >&2
  exit 2
fi

cd -- "$(git rev-parse --show-toplevel)"
base=$(git rev-parse --verify --end-of-options "$1^{commit}")
head=$(git rev-parse --verify --end-of-options "${2:-HEAD}^{commit}")
tree=$(git rev-parse "${head}^{tree}")
check_checkout() {
  local checkout status
  checkout=$(git rev-parse --verify HEAD)
  status=$(git status --porcelain=v1 --untracked-files=all)
  if [[ $checkout != "$head" || -n $status ]]; then
    printf 'Verify the requested HEAD in a clean task worktree.\n' >&2
    exit 1
  fi
}

check_checkout
if ! git merge-base --is-ancestor "$base" "$head"; then
  printf 'Update the task branch from the requested base before verifying.\n' >&2
  exit 1
fi

scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
scope=all
if git cat-file -e "$base:scripts/pr-check-scope.sh" 2>/dev/null; then
  git show "$base:scripts/pr-check-scope.sh" >"$scratch/classifier.sh"
  scope=$(bash "$scratch/classifier.sh" "$base" "$head")
fi
case "$scope" in
  docs|frontend|core|all) ;;
  *) printf 'Invalid verification scope: %s\n' "$scope" >&2; exit 1 ;;
esac

git clone --quiet --shared --no-checkout -c core.autocrlf=false -c core.eol=lf \
  -- "$PWD" "$scratch/checkout"
cd -- "$scratch/checkout"
git checkout --quiet --detach "$head"
check_checkout
if [[ $(git rev-parse 'HEAD^{tree}') != "$tree" ]]; then
  printf 'The verification checkout does not match the selected tree.\n' >&2
  exit 1
fi

printf 'Base: %s\nHEAD: %s\nTree: %s\nScope: %s\n' \
  "$base" "$head" "$tree" "$scope"

if [[ $scope != core ]]; then
  bun_version=$(bun --version)
  printf 'Bun: %s\n' "$bun_version"
  if [[ $bun_version != "$(cat .bun-version)" ]]; then
    printf 'Use the Bun version pinned in .bun-version.\n' >&2
    exit 1
  fi
  bun install --frozen-lockfile
  bun run format:check
fi
if [[ $scope == frontend || $scope == all ]]; then
  bun run lint
  bun run test
  bun run build
fi
if [[ $scope == core || $scope == all ]]; then
  rust_toolchain=$(sed -n 's/^channel = "\([^"]*\)"$/\1/p' rust-toolchain.toml)
  if [[ ! $rust_toolchain =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    printf 'Pin an exact Rust version in rust-toolchain.toml.\n' >&2
    exit 1
  fi
  rustc +"$rust_toolchain" --version
  cargo +"$rust_toolchain" fmt --all -- --check
  cargo +"$rust_toolchain" clippy -p pinora-core --locked --all-targets -- -D warnings
  cargo +"$rust_toolchain" test -p pinora-core --locked
fi
if [[ $scope == all ]]; then
  bash scripts/test-pr-check-scope.sh
fi

check_checkout
printf 'Local verification passed for %s.\n' "$head"
