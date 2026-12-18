"""Positive and negative tests for Windows release inputs."""

import unittest

from release_preflight import candidate_attempt, release_version


class ReleasePreflightTests(unittest.TestCase):
    def test_scopes_precedence_to_native_windows_and_combines_history_pages(self):
        release_version(
            "1.1.0-pre.10", "windows-v1.1.0-pre.10",
            [[{"name": "v99.0.0"}, {"name": "macos-v99.0.0"}, {"name": "legacy-not-semver"}],
             [{"name": "windows-v1.1.0-pre.9"}]],
            [[{"tag_name": "windows-v1.0.0-native.999"}], [{"tag_name": "windows-v1.1.0-pre.2"}]],
        )

    def test_wrong_tag_shape_or_source_version_fails(self):
        for tag in ("v1.1.0", "windows-v1.1.0+build", "windows-v1.1.1", "windows-v01.1.0"):
            with self.subTest(tag=tag), self.assertRaisesRegex(ValueError, "Expected release tag"):
                release_version("1.1.0", tag, [[]], [[]])

    def test_existing_and_non_increasing_versions_fail(self):
        for tags, releases, message in (
            ([[{"name": "windows-v1.1.0-pre.2"}]], [[]], "already exists"),
            ([[]], [[{"tag_name": "windows-v1.1.0-pre.2", "draft": True}]], "already exists"),
            ([[{"name": "windows-v1.1.0-pre.2+old"}]], [[]], "must outrank"),
            ([[{"name": "windows-v1.1.0-pre.10"}]], [[]], "must outrank"),
            ([[]], [[{"tag_name": "windows-v1.1.0"}]], "must outrank"),
            ([[{"name": "windows-v0.8.0-pre.01"}]], [[]], "Malformed Windows release history"),
        ):
            with self.subTest(tags=tags, releases=releases), self.assertRaisesRegex(ValueError, message):
                release_version("1.1.0-pre.2", "windows-v1.1.0-pre.2", tags, releases)

    def test_missing_history_or_new_legacy_suffix_fails(self):
        for bad in (None, {}, [], [{"name": "windows-v1.0.0"}], [[{"tag_name": "windows-v1.0.0"}]]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                release_version("1.1.0", "windows-v1.1.0", bad, [[]])
        with self.assertRaisesRegex(ValueError, "Use pre.N"):
            release_version("1.1.0-native.10", "windows-v1.1.0-native.10", [[]], [[]])

    def test_evaluation_and_full_release_share_one_immutable_version_sequence(self):
        version = "0.8.0-pre.14"
        full, lite = f"windows-v{version}", f"windows-eval-v{version}"
        release_version(version, lite, [[{"name": "windows-v0.8.0-pre.13"}]], [[]], evaluation=True)
        with self.assertRaisesRegex(ValueError, "must outrank"):
            release_version(version, full, [[]], [[{"tag_name": lite, "draft": True}]])
        with self.assertRaisesRegex(ValueError, "must outrank"):
            release_version(version, lite, [[{"name": full}]], [[]], evaluation=True)
        with self.assertRaisesRegex(ValueError, "numeric pre.N"):
            release_version("0.8.0", "windows-eval-v0.8.0", [[]], [[]], evaluation=True)
        with self.assertRaisesRegex(ValueError, "Malformed Windows release history"):
            release_version(version, full, [[{"name": "windows-eval-v0.8.0"}]], [[]])
        with self.assertRaisesRegex(ValueError, "Expected release tag"):
            release_version(version, full, [[]], [[]], evaluation=True)
        release_version("0.8.0", "windows-v0.8.0", [[{"name": lite}]], [[]])

    def test_candidate_attempt_is_bound_to_completed_ci_and_exact_main(self):
        source = "a" * 40
        ci = {"id": 123, "status": "completed", "conclusion": "success", "head_branch": "main",
              "head_sha": source, "path": ".github/workflows/ci.yml", "event": "push", "run_attempt": 2}
        self.assertEqual(candidate_attempt(ci, source, "123"), 2)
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
