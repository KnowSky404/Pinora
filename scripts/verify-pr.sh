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

git clone --quiet --shared --no-checkout --template= \
  -c core.autocrlf=false -c core.eol=lf -c "core.hooksPath=$scratch/no-hooks" \
  -- "$PWD" "$scratch/checkout"
cd -- "$scratch/checkout"
git checkout --quiet --detach "$head"
check_checkout
ignored=$(git ls-files --others --ignored --exclude-standard)
if [[ -n $ignored ]]; then
  printf 'Verification checkout contains ignored inputs before checks.\n' >&2
  exit 1
fi
if [[ $(git rev-parse 'HEAD^{tree}') != "$tree" ]]; then
  printf 'The verification checkout does not match the selected tree.\n' >&2
  exit 1
fi

printf 'Base: %s\nHEAD: %s\nTree: %s\nScope: %s\n' \
  "$base" "$head" "$tree" "$scope"

# Checks run trusted task code. Keep ambient credentials out of these processes.
mkdir -- "$scratch/tmp"
check_env=("PATH=$PATH" "TMPDIR=$scratch/tmp" "TMP=$scratch/tmp" "TEMP=$scratch/tmp" GIT_NO_REPLACE_OBJECTS=1)
for key in HOME USERPROFILE SYSTEMROOT SystemRoot WINDIR COMSPEC APPDATA LOCALAPPDATA \
  LANG LC_ALL BUN_INSTALL_CACHE_DIR CARGO_HOME CARGO_TARGET_DIR CARGO_NET_OFFLINE RUSTUP_HOME; do
  if [[ ${!key+x} ]]; then
    check_env+=("$key=${!key}")
  fi
done
run_check() {
  env -i "${check_env[@]}" "$@"
}

if [[ $scope != core ]]; then
  bun_version=$(run_check bun --version)
  printf 'Bun: %s\n' "$bun_version"
  if [[ $bun_version != "$(cat .bun-version)" ]]; then
    printf 'Use the Bun version pinned in .bun-version.\n' >&2
    exit 1
  fi
  run_check bun install --frozen-lockfile
  run_check bun run format:check
fi
if [[ $scope == frontend || $scope == all ]]; then
  run_check bun run lint
  run_check bun run test
  run_check bun run build
fi
if [[ $scope == core || $scope == all ]]; then
  rust_toolchain=$(sed -n 's/^channel = "\([^"]*\)"$/\1/p' rust-toolchain.toml)
  if [[ ! $rust_toolchain =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    printf 'Pin an exact Rust version in rust-toolchain.toml.\n' >&2
    exit 1
  fi
  run_check rustc +"$rust_toolchain" --version
  run_check cargo +"$rust_toolchain" fmt --all -- --check
  run_check cargo +"$rust_toolchain" clippy -p pinora-core --locked --all-targets -- -D warnings
  run_check cargo +"$rust_toolchain" test -p pinora-core --locked
fi
if [[ $scope == all ]]; then
  run_check bash scripts/test-pr-check-scope.sh
  run_check python3 -B scripts/test_distribution.py
  run_check python3 -B scripts/test_desktop_contract.py
fi

check_checkout
printf 'Local verification passed for %s.\n' "$head"
