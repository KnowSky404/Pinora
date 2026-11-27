#!/usr/bin/env bash
set -euo pipefail

classifier="$(cd -- "$(dirname -- "$0")" && pwd -P)/pr-check-scope.sh"
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
cd -- "$scratch"
git init --quiet --initial-branch=main
mkdir -p docs src crates/pinora-core/src src-tauri/src .github/workflows

commit_fixture() {
  git add --all
  git -c user.name='Scope test' -c user.email='scope@example.invalid' \
    -c commit.gpgsign=false -c core.hooksPath=/dev/null commit --quiet -m "$1"
}

expect_scope() {
  local expected=$1 base=$2 head=${3:-$(git rev-parse HEAD)} actual
  actual=$(bash "$classifier" "$base" "$head")
  if [[ $actual != "$expected" ]]; then
    printf 'Expected %s, got %s for %s..%s\n' "$expected" "$actual" "$base" "$head" >&2
    exit 1
  fi
}

printf '# Baseline\n' > README.md
commit_fixture baseline
base=$(git rev-parse HEAD)
expect_scope all "$base"

printf '# User guide\n' > docs/guide.md
commit_fixture ordinary-docs
expect_scope docs "$base"
base=$(git rev-parse HEAD)

printf 'button {}\n' > src/toolbar.css
commit_fixture isolated-ui
expect_scope frontend "$base"
base=$(git rev-parse HEAD)

printf 'fn verify() {}\n' > crates/pinora-core/src/window.rs
commit_fixture shared-core
expect_scope core "$base"
base=$(git rev-parse HEAD)

printf 'fn includes_documented_behavior() {}\n' >> crates/pinora-core/src/window.rs
printf '# Updated guide\n' > docs/guide.md
commit_fixture core-and-docs
expect_scope all "$base"
base=$(git rev-parse HEAD)

printf 'export const version = 1;\n' > src/feature.ts
printf 'fn feature() {}\n' > crates/pinora-core/src/feature.rs
commit_fixture mixed-feature
expect_scope all "$base"
base=$(git rev-parse HEAD)

printf 'fn check() {}\n' > src-tauri/src/settings.rs
commit_fixture native-config
expect_scope all "$base"
base=$(git rev-parse HEAD)

git mv -- src-tauri/src/settings.rs docs/renamed.md
commit_fixture sensitive-rename
expect_scope all "$base"
base=$(git rev-parse HEAD)

printf '# Review gates\n' > docs/workflow.md
commit_fixture policy
expect_scope all "$base"
base=$(git rev-parse HEAD)

printf '# Toolchain guard\n' > .github/workflows/pr.yml
commit_fixture workflow
expect_scope all "$base"
expect_scope all unknown
expect_scope all 0000000000000000000000000000000000000000 2>/dev/null

printf 'uncommitted fixture' > src/local.test.ts
if result=$(GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=status.showUntrackedFiles \
  GIT_CONFIG_VALUE_0=no bash "${classifier%/*}/verify-pr.sh" main HEAD 2>&1); then
  printf 'Local verification accepted untracked test inputs.\n' >&2
  exit 1
fi
[[ $result == *"clean task worktree"* ]]

printf 'PR scope checks passed.\n'
