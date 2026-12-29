"""Synthetic CI metadata and inert archives. No network or executable payloads."""

import hashlib
import tempfile
import unittest
import warnings
import zipfile
from pathlib import Path
from unittest.mock import Mock

import channel_artifacts as channels
import distribution as dist


class ChannelInputs(unittest.TestCase):
    repo = "owner/Pinora"
    head = "a" * 40
    digest = "ab01" * 16
    ci_run = {
        "id": 42, "run_attempt": 3, "workflow_id": 77, "name": "Windows Native CI",
        "path": ".github/workflows/ci.yml", "status": "completed", "conclusion": "success",
        "repository": {"full_name": repo}, "head_repository": {"full_name": repo},
        "event": "push", "head_branch": "main", "head_sha": head,
    }

    def test_only_canonical_run_and_manifest_pairs(self):
        valid = f"42:{self.digest}"
        self.assertEqual(channels.parse(valid), ("42", self.digest))
        for value in (None, "", "42", self.digest, "0:" + self.digest, "0" + valid, "+" + valid,
                      "４２:" + self.digest, valid.upper(), valid[:-1], valid + "0", valid + "\n",
                      "https://example.invalid/" + valid, valid + ":extra"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                channels.parse(value)

    def test_upgrade_inputs_require_two_complete_channels(self):
        current = {"main": "42:" + self.digest, "develop": "43:" + self.digest}
        self.assertEqual(set(channels.selections(current)), {"main", "develop"})
        older = {"previous_main": "22:" + self.digest, "previous_develop": "23:" + self.digest}
        self.assertEqual(set(channels.selections(current | older)), set(current | older))
        for key in current | older:
            incomplete = current | older
            del incomplete[key]
            with self.subTest(key=key), self.assertRaises(ValueError):
                channels.selections(incomplete)

    def test_changed_head_and_rerun_stop_before_the_install_step(self):
        refs = {"main": self.head, "develop": "b" * 40}
        responses = {"git/ref/heads/" + b: {"object": {"sha": sha}} for b, sha in refs.items()}
        responses["actions/runs/42"] = self.ci_run
        repo = Mock()
        repo.name = self.repo
        repo.get.side_effect = responses.__getitem__
        selected = {"main": {"run": 42, "attempt": 3, "commit": self.head}}
        channels.recheck(repo, refs, 77, selected)
        responses["actions/runs/42"] = self.ci_run | {"run_attempt": 4}
        with self.assertRaisesRegex(ValueError, "rerun"):
            channels.recheck(repo, refs, 77, selected)
        responses["actions/runs/42"] = self.ci_run
        responses["git/ref/heads/develop"]["object"]["sha"] = "c" * 40
        with self.assertRaisesRegex(ValueError, "branch changed"):
            channels.recheck(repo, refs, 77, selected)

    def check_run(self, previous=False, branch="main", **changes):
        return channels.candidate(self.ci_run | changes, "42", self.repo, branch, self.head, 77, previous=previous)

    def test_current_run_requires_the_integrated_head_and_trusted_ci(self):
        self.assertEqual(self.check_run(), 3)
        self.assertEqual(self.check_run(branch="develop", head_branch="develop", event="workflow_dispatch"), 3)
        for field, value in (
            ("id", 43), ("run_attempt", 0), ("run_attempt", True), ("workflow_id", 78), ("name", "Other CI"),
            ("path", ".github/workflows/release.yml"), ("repository", {"full_name": "fork/Pinora"}),
            ("head_repository", {"full_name": "fork/Pinora"}), ("head_repository", None),
            ("status", "in_progress"), ("conclusion", "failure"), ("event", "pull_request"),
            ("head_sha", "b" * 40), ("head_branch", "develop"),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                self.check_run(**{field: value})

    def test_previous_run_requires_a_distinct_commit_and_same_branch_push(self):
        other = "b" * 40
        self.assertEqual(self.check_run(previous=True, head_sha=other), 3)
        for changes in ({}, {"head_sha": "short"}, {"head_sha": other, "event": "workflow_dispatch"},
                        {"head_sha": other, "head_branch": "develop"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                self.check_run(previous=True, **changes)

    def test_exactly_one_valid_full_package_for_this_attempt(self):
        package = {
            "name": "pinora-windows-x64-3", "id": 91, "expired": False,
            "size_in_bytes": 512 * 1024 * 1024, "digest": "sha256:" + self.digest,
            "workflow_run": {"id": 42, "head_sha": self.head},
        }
        others = [package | {"name": f"pinora-windows-x64-{suffix}"} for suffix in ("lite-3", "2")]
        self.assertEqual(channels.artifact(others + [package], self.ci_run, 3), package)
        for entries in (None, [None], others, [package, package | {"id": 92}]):
            with self.subTest(entries=entries), self.assertRaises(ValueError):
                channels.artifact(entries, self.ci_run, 3)
        for field, value in (
            ("id", 0), ("id", True), ("expired", True), ("expired", None),
            ("size_in_bytes", 0), ("size_in_bytes", package["size_in_bytes"] + 1),
            ("digest", self.digest), ("digest", "sha256:" + self.digest.upper()),
            ("workflow_run", None), ("workflow_run", {"id": 43, "head_sha": self.head}),
            ("workflow_run", {"id": 42, "head_sha": "b" * 40}),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                channels.artifact([package | {field: value}], self.ci_run, 3)


class ChannelArchive(unittest.TestCase):
    version = "0.10.0-alpha.7"
    names = [*dist.names(version), dist.CHECKSUMS]
    manifest = hashlib.sha256(dist.CHECKSUMS.encode()).hexdigest()

    def extract(self, names, digest):
        with tempfile.TemporaryDirectory() as root:
            archive = Path(root) / "package.zip"
            destination = Path(root) / "candidate"
            destination.mkdir()
            with zipfile.ZipFile(archive, "w") as bundle, warnings.catch_warnings():
                warnings.filterwarnings("ignore", "Duplicate name:", UserWarning)
                for name in names:
                    bundle.writestr(name, name.encode())
            try:
                channels.extract(archive, destination, self.version, digest)
            except ValueError:
                self.assertEqual(list(destination.iterdir()), [])
                raise
            finally:
                self.assertFalse((Path(root) / "outside").exists())
            return {p.name: p.read_bytes() for p in destination.iterdir()}

    def test_exact_flat_set_and_independently_pinned_manifest(self):
        self.assertEqual(self.extract(self.names, self.manifest), {n: n.encode() for n in self.names})
        with self.assertRaises(ValueError):
            self.extract(self.names, "f" * 64)

    def test_missing_duplicate_extra_and_nested_members_are_rejected(self):
        for names in (self.names[:-1], self.names[1:], self.names + [dist.CHECKSUMS],
                      self.names + ["extra"], self.names + ["../outside"],
                      ["nested/" + n for n in self.names]):
            with self.subTest(names=names), self.assertRaises(ValueError):
                self.extract(names, self.manifest)
