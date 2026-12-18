"""Verify an integrated Windows CI candidate and stage its Lite-only evaluation assets."""

import argparse
import shutil
import zipfile
from pathlib import Path

import distribution as dist
from release_preflight import SHA256, read_json, release_version


def prepare_lite(directory, staging, version, runtime, source, tag, tags, releases, candidate_sha256):
    dist.require(dist.COMMIT.fullmatch(source), "Expected a full integrated source commit SHA")
    dist.require(SHA256.fullmatch(candidate_sha256), "Expected the recorded candidate SHA256SUMS digest")
    release_version(version, tag, tags, releases, evaluation=True)
    dist.verify(directory, version, runtime, source)
    dist.require(dist.sha256(directory / dist.CHECKSUMS) == candidate_sha256,
                 "SHA256SUMS digest differs from the reviewed candidate")
    _, lite, _ = dist.names(version)
    verified_hash = dist.sha256(directory / lite)
    staging.mkdir(mode=0o700)
    try:
        with (directory / lite).open("rb") as original, (staging / lite).open("xb") as copy:
            shutil.copyfileobj(original, copy)
        dist.require(dist.sha256(staging / lite) == verified_hash, "Staged Lite digest differs from the verified candidate")
        (staging / dist.CHECKSUMS).write_bytes(dist.checksum_bytes(staging, (lite,)))
    except (OSError, ValueError):
        shutil.rmtree(staging)
        raise
    return verified_hash


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("staging", type=Path)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--tags", type=Path, required=True)
    parser.add_argument("--releases", type=Path, required=True)
    parser.add_argument("--candidate-checksums-sha256", required=True)
    args = parser.parse_args()
    try:
        version, runtime = dist.settings()
        print(prepare_lite(args.directory, args.staging, version, runtime, args.commit, args.tag,
                           read_json(args.tags), read_json(args.releases), args.candidate_checksums_sha256))
    except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
