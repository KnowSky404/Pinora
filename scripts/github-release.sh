#!/usr/bin/env bash
set -euo pipefail

# Called by release.yml after planning assets from the tagged source.
mode=$1
tag=$2
source_sha=$3
package_assets=$4
stage=${5:-}
source_line="Source: $GITHUB_SERVER_URL/$GH_REPO/tree/$source_sha"
prerelease=false
if [[ "$tag" == *-* ]]; then prerelease=true; fi
expected=$(jq -ce '. + ["SHA256SUMS"] | sort' <<< "$package_assets")
file_list=$(jq -er '.[]' <<< "$expected")
mapfile -t files <<< "$file_list"

check_tag() {
  test "$(gh api "repos/$GH_REPO/commits/refs/tags/$tag" --jq .sha)" = "$source_sha"
}

find_release() {
  gh api --paginate "repos/$GH_REPO/releases?per_page=100" |
    jq -sc --arg tag "$tag" '[.[][] | select(.tag_name == $tag)]'
}

get_draft() {
  jq -ec --arg tag "$tag" --arg source "$source_line" --argjson pre "$prerelease" '
    select(length == 1) | .[0] |
    select(.draft and .tag_name == $tag and .prerelease == $pre) |
    select((.body | split("\n") | index($source)) != null)
  '
}

build_id() {
  jq -er '[.body | split("\n")[] | capture("^Build run: (?<id>[0-9]+)$").id] |
    select(length == 1) | .[0]'
}

check_asset_set() {
  local draft=$1 complete=$2
  jq -e --argjson expected "$expected" --argjson complete "$complete" '
    ([.assets[].name] | sort) as $names |
    ($names == ($names | unique)) and (($names - $expected) == []) and
    (if $complete then $names == $expected else true end)
  ' <<< "$draft" >/dev/null
}

check_asset() {
  local file=$1 asset=$2 digest size
  digest="sha256:$(sha256sum -- "$stage/$file" | cut -d ' ' -f 1)"
  size=$(stat -c %s -- "$stage/$file")
  jq -e --arg digest "$digest" --argjson size "$size" '
    .state == "uploaded" and .digest == $digest and .size == $size
  ' <<< "$asset" >/dev/null
}

verify_uploaded() {
  local draft=$1 file asset
  check_asset_set "$draft" true
  for file in "${files[@]}"; do
    asset=$(jq -ec --arg file "$file" '.assets[] | select(.name == $file)' <<< "$draft")
    check_asset "$file" "$asset"
  done
}

check_artifact_set() {
  local run=$1 expected_artifacts
  expected_artifacts=$(jq -ce '[.[].artifact] | sort' <<< "$MATRIX")
  gh api --paginate "repos/$GH_REPO/actions/runs/$run/artifacts?per_page=100" |
    jq -se --argjson expected "$expected_artifacts" '
      [.[].artifacts[]] as $artifacts |
      ([$artifacts[].name] | sort) == $expected and
      all($artifacts[];
        .expired == false and .size_in_bytes > 0 and (.digest | test("^sha256:[0-9a-f]{64}$")))
    ' >/dev/null
}

check_tag
case "$mode" in
  artifacts)
    check_artifact_set "$GITHUB_RUN_ID"
    ;;
  draft)
    matches=$(find_release)
    if [[ "$(jq length <<< "$matches")" == 0 ]]; then
      printf '%s\nBuild run: %s\n\nThe desktop packages in this release do not have publisher signatures. macOS packages are not notarized.\n' \
        "$source_line" "$GITHUB_RUN_ID" > "$RUNNER_TEMP/release-notes.md"
      options=()
      if $prerelease; then options+=(--prerelease); fi
      gh release create "$tag" --verify-tag --draft --title "Pinora $tag" \
        --notes-file "$RUNNER_TEMP/release-notes.md" "${options[@]}"
      matches=$(find_release)
    fi
    draft=$(get_draft <<< "$matches")
    test "$(build_id <<< "$draft")" = "$GITHUB_RUN_ID"
    check_asset_set "$draft" false
    release_id=$(jq -er .id <<< "$draft")
    pending=()
    starters=()
    for file in "${files[@]}"; do
      asset=$(jq -c --arg file "$file" '.assets[] | select(.name == $file)' <<< "$draft")
      if [[ -z "$asset" ]]; then
        pending+=("$stage/$file")
      elif jq -e '.state == "starter" and .size == 0' <<< "$asset" >/dev/null; then
        starters+=("$(jq -er .id <<< "$asset")")
        pending+=("$stage/$file")
      else
        check_asset "$file" "$asset"
      fi
    done
    if (( ${#pending[@]} )); then
      test "$(gh api "repos/$GH_REPO/releases/$release_id" --jq .draft)" = true
      check_tag
      for asset_id in "${starters[@]}"; do
        gh api --method DELETE "repos/$GH_REPO/releases/assets/$asset_id"
      done
      gh release upload "$tag" "${pending[@]}"
    fi
    live=$(gh api "repos/$GH_REPO/releases/$release_id" | jq -sc . | get_draft)
    test "$(build_id <<< "$live")" = "$GITHUB_RUN_ID"
    verify_uploaded "$live"
    ;;
  inspect)
    draft=$(find_release | get_draft)
    check_asset_set "$draft" true
    build_run=$(build_id <<< "$draft")
    gh api "repos/$GH_REPO/actions/runs/$build_run" |
      jq -e --arg repo "$GH_REPO" --arg tag "$tag" --arg sha "$source_sha" '
        .conclusion == "success" and .event == "push" and
        .head_branch == $tag and .head_sha == $sha and
        .head_repository.full_name == $repo and
        (.path | split("@")[0]) == ".github/workflows/release.yml"
      ' >/dev/null
    check_artifact_set "$build_run"
    printf '%s\n' "$draft" > "$RUNNER_TEMP/pinora-release-draft.json"
    printf 'build_run=%s\n' "$build_run" >> "$GITHUB_OUTPUT"
    ;;
  publish)
    draft=$(cat "$RUNNER_TEMP/pinora-release-draft.json")
    verify_uploaded "$draft"
    release_id=$(jq -er .id <<< "$draft")
    check_tag
    live=$(gh api "repos/$GH_REPO/releases/$release_id")
    snapshot='{tag_name, draft, prerelease, body, assets: ([.assets[] | {id,name,digest,state,size}] | sort_by(.name))}'
    test "$(jq -c "$snapshot" <<< "$live")" = "$(jq -c "$snapshot" <<< "$draft")"
    gh api --method PATCH "repos/$GH_REPO/releases/$release_id" \
      -f "tag_name=$tag" -F "prerelease=$prerelease" -F draft=false |
      jq -er --arg tag "$tag" --argjson pre "$prerelease" '
        select(.tag_name == $tag and .draft == false and .prerelease == $pre) | .html_url
      '
    ;;
  *)
    exit 2
    ;;
esac
