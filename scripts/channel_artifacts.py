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
from release_preflight import RUN_ID, SHA256, branch_tag, candidate_attempt
from release_version import precedence


LIMIT = 512 * 1024 * 1024
CHANNELS = ("main", "develop")


def parse(value):
    require(isinstance(value, str), "Missing channel input")
    run_id, _, digest = value.partition(":")
    require(RUN_ID.fullmatch(run_id) and SHA256.fullmatch(digest),
            "Expected a run ID and the independent SHA256SUMS digest")
    return run_id, digest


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


class Repository:
    def __init__(self, name):
        self.name = name

    def get(self, path):
        return json.loads(subprocess.check_output(["gh", "api", f"repos/{self.name}/{path}"]))

    def download(self, asset_id, destination):
        with destination.open("xb") as stream:
            subprocess.run(["gh", "api", f"repos/{self.name}/actions/artifacts/{asset_id}/zip"],
                           check=True, stdout=stream)


def selections(inputs):
    previous = ["previous_" + branch for branch in CHANNELS]
    require(bool(inputs.get(previous[0])) == bool(inputs.get(previous[1])), "Provide both older builds or neither")
    keys = list(CHANNELS) + (previous if inputs.get(previous[0]) else [])
    return {key: parse(inputs.get(key)) for key in keys}


def heads(repo):
    return {branch: repo.get(f"git/ref/heads/{branch}")["object"]["sha"] for branch in CHANNELS}


def recheck(repo, refs, workflow_id, selected):
    require(refs == heads(repo), "A branch changed during preparation")
    for key, item in selected.items():
        branch = key.removeprefix("previous_")
        run = repo.get(f"actions/runs/{item['run']}")
        attempt = candidate(run, str(item["run"]), repo.name, branch, refs[branch], workflow_id, key != branch)
        require(attempt == item["attempt"] and run["head_sha"] == item["commit"],
                "Candidate rerun during preparation")


def prepare(root, repo, commit, inputs):
    pairs = selections(inputs)
    refs = heads(repo)
    require(refs["main"] == commit, "Dispatch the current main revision")
    workflow_id = repo.get("actions/workflows/ci.yml")["id"]
    ci = "contents/.github/workflows/ci.yml?ref="
    expected_ci = repo.get(ci + commit)["sha"]
    _, expected_runtime = dist.settings()
    selected = {}
    root.mkdir()
    for key, (run_id, manifest) in pairs.items():
        branch = key.removeprefix("previous_")
        earlier = key != branch
        head = refs[branch]
        path = f"actions/runs/{run_id}"
        run = repo.get(path)
        attempt = candidate(run, run_id, repo.name, branch, head, workflow_id, earlier)
        source = run["head_sha"]
        if earlier:
            comparison = repo.get(f"compare/{source}...{head}?per_page=1")
            require(comparison["status"] == "ahead" and comparison["merge_base_commit"]["sha"] == source,
                    "Upgrade baseline must be an ancestor of its channel")
        require(repo.get(ci + source)["sha"] == expected_ci, "Candidate CI differs from main")
        props = repo.get(f"contents/apps/windows/Directory.Build.props?ref={source}")
        require(props.get("encoding") == "base64", "Missing Windows version metadata")
        version_file = root / (key + ".props")
        version_file.write_bytes(base64.b64decode(props["content"]))
        version, runtime = dist.settings(version_file)
        branch_tag(branch, version)
        require(runtime == expected_runtime, "Candidate runtime differs from main")
        if earlier:
            require(precedence(version) < precedence(selected[branch]["version"]), "Expected an older version")

        page = repo.get(f"{path}/artifacts?per_page=100")
        require(page["total_count"] == len(page["artifacts"]), "Incomplete artifact inventory")
        item = artifact(page["artifacts"], run, attempt)
        archive = root / (key + ".zip")
        repo.download(item["id"], archive)
        require(archive.stat().st_size == item["size_in_bytes"] and "sha256:" + dist.sha256(archive) == item["digest"],
                "Archive differs from GitHub")
        directory = root / key
        directory.mkdir()
        extract(archive, directory, version, manifest)
        dist.verify(directory, version, runtime, source)
        setup, lite, _ = dist.names(version)
        selected[key] = dict(version=version, commit=source, run=run["id"], attempt=attempt,
                             artifact=item["id"], manifest=manifest, setup=dist.sha256(directory / setup),
                             lite=dist.sha256(directory / lite))
        print(key, json.dumps(selected[key]))

    recheck(repo, refs, workflow_id, selected)
    (root / "selected.json").write_text(json.dumps(selected), encoding="utf-8")


if __name__ == "__main__":
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_bytes())
    prepare(Path(os.environ["RUNNER_TEMP"]) / "pinora-channel-pair",
            Repository(os.environ["GITHUB_REPOSITORY"]), os.environ["GITHUB_SHA"], event["inputs"])
