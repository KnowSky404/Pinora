"""Read-only checks for the Windows Native draft workflow and local release review."""

import argparse
import json
import re
import zipfile
from pathlib import Path

import distribution as dist
from release_version import TAG_PREFIX, precedence, windows_version

RUN_ID = re.compile(r"[1-9][0-9]*")
EVALUATION_TAG_PREFIX = "windows-eval-v"
SHA256 = re.compile(r"[0-9a-f]{64}")


def candidate_attempt(run, source, run_id):
    dist.require(dist.COMMIT.fullmatch(source), "Expected a full integrated source commit SHA")
    dist.require(RUN_ID.fullmatch(run_id), "Expected a positive candidate run ID")
    dist.require(
        isinstance(run, dict)
        and str(run.get("id")) == run_id
        and run.get("status") == "completed"
        and run.get("conclusion") == "success"
        and run.get("head_branch") == "main"
        and run.get("head_sha") == source
        and run.get("path") == ".github/workflows/ci.yml"
        and run.get("event") in ("push", "workflow_dispatch"),
        "Candidate must be a successful Windows Native CI run on the exact integrated main SHA",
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


def release_version(version, tag, tags, releases, *, evaluation=False):
    windows_version(version)
    prefix = EVALUATION_TAG_PREFIX if evaluation else TAG_PREFIX
    dist.require(tag == prefix + version, f"Expected release tag {prefix}{version}")
    if evaluation:
        dist.require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-pre\.[0-9]+", version),
                     "Evaluation drafts require a numeric pre.N version")
    # Current previews use pre.N. Historical native.N remains valid for artifact inspection and comparison.
    dist.require("-native." not in version, "Use pre.N for a new Windows prerelease")
    history = set(history_names(tags, "name")) | set(history_names(releases, "tag_name"))
    dist.require(tag not in history, f"Windows release version already exists: {tag}")
    greatest = None
    for old_tag in sorted(history):
        prefix = next((p for p in (TAG_PREFIX, EVALUATION_TAG_PREFIX) if old_tag.startswith(p)), None)
        if prefix is None:
            continue
        try:
            prior = old_tag[len(prefix):]
            if prefix == EVALUATION_TAG_PREFIX:
                windows_version(prior)
                dist.require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-pre\.[0-9]+", prior),
                             "Invalid evaluation version")
            key = precedence(prior)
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
    verify = commands.add_parser("verify")
    verify.add_argument("directory", type=Path)
    verify.add_argument("--commit", required=True)
    verify.add_argument("--tag", required=True)
    verify.add_argument("--tags", type=Path, required=True)
    verify.add_argument("--releases", type=Path, required=True)
    verify.add_argument("--checksums-sha256", required=True)
    args = parser.parse_args()
    try:
        if args.command == "candidate-attempt":
            print(candidate_attempt(read_json(args.run), args.commit, args.run_id))
        else:
            version, runtime = dist.settings()
            verify_release(args.directory, version, runtime, args.commit, args.tag,
                           read_json(args.tags), read_json(args.releases), args.checksums_sha256)
    except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
