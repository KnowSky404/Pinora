"""Stage only verified Windows channel pairs for a disposable DEV runner."""

import base64
import json
import os
import re
import shutil
import subprocess
import zipfile
from pathlib import Path

import distribution as dist
from distribution import require
from release_preflight import branch_tag, candidate_attempt
from release_version import precedence


LIMIT = 512 * 1024 * 1024
CHANNELS = ("main", "develop")


def parse(value):
    require(isinstance(value, str) and re.fullmatch(r"[1-9][0-9]*:[0-9a-f]{64}", value),
            "Expected a run ID and the independent SHA256SUMS digest")
    return tuple(value.split(":"))


def candidate(run, run_id, repo, branch, head, workflow_id, previous=False):
    require(isinstance(run, dict) and run.get("workflow_id") == workflow_id
            and run.get("name") == "Windows Native CI"
            and all(isinstance(run.get(key), dict) and run[key].get("full_name") == repo
                    for key in ("repository", "head_repository")), "Unexpected CI source")
    source = run.get("head_sha")
    require(isinstance(source, str) and isinstance(head, str) and dist.COMMIT.fullmatch(head),
            "Invalid channel commit")
    if previous:
        require(source != head and run.get("event") == "push", "Expected an earlier integrated push")
    else:
        require(source == head, "Current CI run must match the channel head")
    return candidate_attempt(run, source, run_id, branch)


def artifact(entries, run, attempt):
    require(isinstance(entries, list) and all(isinstance(entry, dict) for entry in entries),
            "Invalid artifact list")
    matches = [item for item in entries if item.get("name") == f"pinora-windows-x64-{attempt}"]
    require(len(matches) == 1, "Expected exactly one complete Windows archive")
    item = matches[0]
    origin = item.get("workflow_run")
    require(item.get("expired") is False and type(item.get("id")) is int and item["id"] > 0
            and type(item.get("size_in_bytes")) is int and 0 < item["size_in_bytes"] <= LIMIT
            and isinstance(item.get("digest"), str) and re.fullmatch(r"sha256:[0-9a-f]{64}", item["digest"])
            and isinstance(origin, dict) and origin.get("id") == run["id"]
            and origin.get("head_sha") == run["head_sha"], "Invalid, expired or mismatched archive")
    return item


def extract(archive, directory, version, manifest):
    expected = {*dist.names(version), dist.CHECKSUMS}
    with zipfile.ZipFile(archive) as bundle:
        require(len(bundle.infolist()) == len(expected) and set(bundle.namelist()) == expected
                and sum(info.file_size for info in bundle.infolist()) <= LIMIT, "Invalid archive contents")
        with bundle.open(dist.CHECKSUMS) as stream:
            require(dist.digest(stream) == manifest, "Independent manifest digest mismatch")
        for name in expected:
            with bundle.open(name) as source, (directory / name).open("xb") as target:
                shutil.copyfileobj(source, target)
