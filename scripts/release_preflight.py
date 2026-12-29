"""Read-only checks for the Windows Native draft workflow and local release review."""

import argparse
import json
import re
import zipfile
from pathlib import Path

import distribution as dist
from release_version import TAG_PREFIX, precedence, windows_version

RUN_ID = re.compile(r"[1-9][0-9]*")
SHA256 = re.compile(r"[0-9a-f]{64}")


PREVIEW_PREFIX = "windows-preview-v"


def tag_for(version):
    windows_version(version)
    stage = version.partition("-")[2].partition(".")[0]
    dist.require(stage in ("", "alpha", "beta", "rc"), "Use alpha.N, beta.N or rc.N for a new Windows prerelease")
    dist.require(not version.endswith(("-alpha.0", "-beta.0", "-rc.0")), "Candidate numbering starts at 1")
    return (PREVIEW_PREFIX if stage in ("alpha", "beta") else TAG_PREFIX) + version


def branch_tag(branch, version):
    tag = tag_for(version)
    if branch == "main":
        valid = tag.startswith(TAG_PREFIX)
    elif branch == "develop":
        valid = tag.startswith(PREVIEW_PREFIX)
    else:
        line = ".".join(version.split(".")[:2])
        valid = branch == "release/" + line and "-rc." in version
    dist.require(valid, f"Wrong Windows version stage for {branch}")
    return tag


def candidate_attempt(run, source, run_id, branch="main"):
    dist.require(branch in ("main", "develop"), "Unapproved candidate branch")
    dist.require(dist.COMMIT.fullmatch(source), "Expected a full integrated source commit SHA")
    dist.require(RUN_ID.fullmatch(run_id), "Expected a positive candidate run ID")
    dist.require(
        isinstance(run, dict)
        and str(run.get("id")) == run_id
        and run.get("status") == "completed"
        and run.get("conclusion") == "success"
        and run.get("head_branch") == branch
        and run.get("head_sha") == source
        and run.get("path") == ".github/workflows/ci.yml"
        and run.get("event") in ("push", "workflow_dispatch"),
        f"Candidate must be a successful Windows Native CI run on the exact integrated {branch} SHA",
    )
    attempt = run.get("run_attempt")
    dist.require(type(attempt) is int and attempt > 0, "Invalid candidate run attempt")
    return attempt


def history_names(pages, field):
    dist.require(isinstance(pages, list) and pages, "Expected paginated GitHub history")
    for page in pages:
        dist.require(isinstance(page, list), "Invalid GitHub history page")
        for item in page:
            dist.require(isinstance(item, dict) and isinstance(item.get(field), str)
                         and item[field], f"Missing {field} in GitHub history")
            yield item[field]


def release_version(version, tag, tags, releases):
    expected = tag_for(version)
    dist.require(tag == expected, f"Expected release tag {expected}")
    preview = tag.startswith(PREVIEW_PREFIX)
    history = set(history_names(tags, "name")) | set(history_names(releases, "tag_name"))
    dist.require(tag not in history, f"Windows release version already exists: {tag}")
    greatest = None
    for old_tag in sorted(history):
        if not old_tag.startswith((TAG_PREFIX, PREVIEW_PREFIX)):
            continue
        try:
            old_preview = old_tag.startswith(PREVIEW_PREFIX)
            old_version = old_tag[len(PREVIEW_PREFIX if old_preview else TAG_PREFIX):]
            key = precedence(old_version)
            if old_preview:
                if tag_for(old_version) != old_tag:
                    raise ValueError("Unexpected preview stage")
                # Newer experimental builds must not block an RC or stable patch.
                if not preview:
                    continue
        except ValueError as error:
            raise ValueError(f"Malformed Windows release history entry: {old_tag!r}") from error
        if greatest is None or key > greatest[0]:
            greatest = (key, old_tag)
    if greatest is not None:
        dist.require(precedence(version) > greatest[0], f"Candidate must outrank {greatest[1]} on the Windows release line")


def verify_release(directory, version, runtime, source, tag, tags, releases, checksums_sha256):
    dist.require(dist.COMMIT.fullmatch(source), "Expected a full integrated source commit SHA")
    dist.require(SHA256.fullmatch(checksums_sha256), "Expected the recorded SHA256SUMS digest in lowercase hex")
    release_version(version, tag, tags, releases)
    dist.verify(directory, version, runtime, source)
    dist.require(dist.sha256(directory / dist.CHECKSUMS) == checksums_sha256,
                 "SHA256SUMS digest differs from the device acceptance record")


def read_json(path):
    return json.loads(path.read_bytes())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    attempt = commands.add_parser("candidate-attempt")
    attempt.add_argument("run", type=Path)
    attempt.add_argument("--commit", required=True)
    attempt.add_argument("--run-id", required=True)
    attempt.add_argument("--branch", choices=("main", "develop"), default="main")
    check = commands.add_parser("branch-tag")
    check.add_argument("branch")
    check.add_argument("--props", type=Path)
    verify = commands.add_parser("verify")
    verify.add_argument("--props", type=Path)
    verify.add_argument("--branch", choices=("main", "develop"), default="main")
    verify.add_argument("directory", type=Path)
    verify.add_argument("--commit", required=True)
    verify.add_argument("--tag", required=True)
    verify.add_argument("--tags", type=Path, required=True)
    verify.add_argument("--releases", type=Path, required=True)
    verify.add_argument("--checksums-sha256", required=True)
    args = parser.parse_args()
    try:
        if args.command == "candidate-attempt":
            print(candidate_attempt(read_json(args.run), args.commit, args.run_id, args.branch))
            return
        version, runtime = dist.settings(args.props)
        if args.props is not None:
            main_version, main_runtime = dist.settings()
            dist.require(args.branch == "develop" and precedence(version) > precedence(main_version),
                         "Preview must be newer than main")
            dist.require(runtime == main_runtime, "Preview runtime must match the verified main contract")
        tag = branch_tag(args.branch, version)
        if args.command == "branch-tag":
            print(tag)
        else:
            verify_release(args.directory, version, runtime, args.commit, args.tag,
                           read_json(args.tags), read_json(args.releases), args.checksums_sha256)
    except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
