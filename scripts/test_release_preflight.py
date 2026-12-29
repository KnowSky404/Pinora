"""Positive and negative tests for Windows release inputs."""

import unittest

from release_preflight import branch_tag, candidate_attempt, release_version


class ReleasePreflightTests(unittest.TestCase):
    def test_scopes_precedence_to_native_windows_and_combines_history_pages(self):
        release_version(
            "1.1.0-alpha.10", "windows-preview-v1.1.0-alpha.10",
            [[{"name": "v99.0.0"}, {"name": "macos-v99.0.0"}, {"name": "legacy-not-semver"}],
             [{"name": "windows-v1.1.0-alpha.9"}]],
            [[{"tag_name": "windows-v1.0.0-native.999"}], [{"tag_name": "windows-preview-v1.1.0-alpha.2"}]],
        )

    def test_wrong_tag_shape_or_source_version_fails(self):
        for tag in ("v1.1.0", "windows-v1.1.0+build", "windows-v1.1.1", "windows-v01.1.0"):
            with self.subTest(tag=tag), self.assertRaisesRegex(ValueError, "Expected release tag"):
                release_version("1.1.0", tag, [[]], [[]])

    def test_existing_and_non_increasing_versions_fail(self):
        for tags, releases, message in (
            ([[{"name": "windows-preview-v1.1.0-alpha.2"}]], [[]], "already exists"),
            ([[]], [[{"tag_name": "windows-preview-v1.1.0-alpha.2", "draft": True}]], "already exists"),
            ([[{"name": "windows-v1.1.0-alpha.2+old"}]], [[]], "must outrank"),
            ([[{"name": "windows-v1.1.0-alpha.10"}]], [[]], "must outrank"),
            ([[]], [[{"tag_name": "windows-v1.1.0"}]], "must outrank"),
            ([[{"name": "windows-v0.8.0-pre.01"}]], [[]], "Malformed Windows release history"),
        ):
            with self.subTest(tags=tags, releases=releases), self.assertRaisesRegex(ValueError, message):
                release_version("1.1.0-alpha.2", "windows-preview-v1.1.0-alpha.2", tags, releases)

    def test_missing_history_or_new_legacy_suffix_fails(self):
        for bad in (None, {}, [], [{"name": "windows-v1.0.0"}], [[{"tag_name": "windows-v1.0.0"}]]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                release_version("1.1.0", "windows-v1.1.0", bad, [[]])
        for suffix in ("native.10", "pre.14"):
            with self.subTest(suffix=suffix), self.assertRaisesRegex(ValueError, "Use alpha.N"):
                release_version(f"1.1.0-{suffix}", f"windows-v1.1.0-{suffix}", [[]], [[]])

    def test_alpha_must_outrank_historical_pre(self):
        tags = [[{"name": "windows-v0.8.0-pre.13"}]]
        with self.assertRaisesRegex(ValueError, "must outrank"):
            release_version("0.8.0-alpha.1", "windows-preview-v0.8.0-alpha.1", tags, [[]])
        release_version("0.8.1-alpha.1", "windows-preview-v0.8.1-alpha.1", tags, [[]])

    def test_parallel_preview_does_not_block_maintenance(self):
        drafts = [[{"tag_name": "windows-preview-v0.10.0-alpha.1", "draft": True}]]
        for version in ("0.9.0-rc.2", "0.9.0", "0.9.1"):
            release_version(version, branch_tag("main", version), [[{"name": "windows-v0.9.0-rc.1"}]], drafts)
        for tag in ("windows-preview-v0.10.0", "windows-preview-v0.10.0-rc.1", "windows-preview-vbad"):
            with self.assertRaises(ValueError):
                release_version("0.9.0", "windows-v0.9.0", [[{"name": tag}]], [[]])
        with self.assertRaises(ValueError):
            release_version("0.10.0-alpha.1", "windows-v0.10.0-alpha.1", [[]], [[]])

    def test_branch_and_stage(self):
        self.assertEqual("windows-preview-v0.10.0-beta.1", branch_tag("develop", "0.10.0-beta.1"))
        self.assertEqual("windows-v0.10.0-rc.1", branch_tag("release/0.10", "0.10.0-rc.1"))
        for branch, version in (("main", "0.10.0-alpha.1"), ("develop", "0.9.0-rc.1"),
                                ("develop", "0.10.0-alpha.0"), ("develop", "0.10.0-beta.0"),
                                ("main", "0.9.0-rc.0"), ("develop", "0.9.0"), ("release/0.9", "0.10.0-rc.1"),
                                ("release/0.9", "0.9.0"), ("feature/dev", "0.9.0")):
            with self.assertRaises(ValueError):
                branch_tag(branch, version)

    def test_candidate_attempt_is_bound_to_completed_ci_and_exact_main(self):
        source = "a" * 40
        ci = {"id": 123, "status": "completed", "conclusion": "success", "head_branch": "main",
              "head_sha": source, "path": ".github/workflows/ci.yml", "event": "push", "run_attempt": 2}
        self.assertEqual(candidate_attempt(ci, source, "123"), 2)
        preview = ci | {"head_branch": "develop"}
        self.assertEqual(2, candidate_attempt(preview, source, "123", "develop"))
        with self.assertRaises(ValueError):
            candidate_attempt(ci, source, "123", "develop")
        with self.assertRaises(ValueError):
            candidate_attempt(preview, source, "123", "main")
        with self.assertRaises(ValueError):
            candidate_attempt(ci | {"head_branch": "topic"}, source, "123", "topic")
        self.assertEqual(candidate_attempt(ci | {"event": "workflow_dispatch"}, source, "123"), 2)
        for field, wrong in (
            ("id", 321), ("status", "in_progress"), ("conclusion", "failure"), ("head_branch", "topic"),
            ("head_sha", "b" * 40), ("path", ".github/workflows/release.yml"), ("event", "pull_request"),
            ("run_attempt", 0), ("run_attempt", True), ("run_attempt", 2.5),
        ):
            with self.subTest(field=field, wrong=wrong), self.assertRaises(ValueError):
                candidate_attempt(ci | {field: wrong}, source, "123")
        with self.assertRaisesRegex(ValueError, "exact integrated main SHA"):
            candidate_attempt(ci, "c" * 40, "123")
