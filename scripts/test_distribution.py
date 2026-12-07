"""Offline contract tests for the package files and GitHub Release transitions."""

import hashlib
import json
import os
import plistlib
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

import distribution

# Fake only GitHub I/O; run the production shell gates, jq, and checksums unchanged.
FAKE_GH = """#!/usr/bin/env python3
import hashlib, json, os, sys
from pathlib import Path

path = Path(os.environ["MOCK_GH"])
state = json.loads(path.read_text())
release = state["release"]
args = sys.argv[1:]
out = None
if args[0] == "api":
    url = next(arg for arg in args if arg.startswith("repos/"))
    if "/commits/" in url:
        print(state["source"])
    elif "/actions/runs/" in url:
        out = {"artifacts": state["artifacts"]} if "/artifacts?" in url else state["run"]
    elif "?per_page" in url:
        out = [release] if release else []
    elif "/assets/" in url and "DELETE" in args:
        release["assets"] = [asset for asset in release["assets"] if asset["id"] != int(url.split("/")[-1])]
        state["writes"].append("delete starter")
    elif "PATCH" in args:
        release["draft"] = False
        state["writes"].append("publish")
        out = release
    elif ".draft" in args:
        out = release["draft"]
    else:
        out = release
elif args[:2] == ["release", "create"]:
    state["release"] = dict(id=1, tag_name=args[2], draft=True, prerelease="--prerelease" in args,
        assets=[], body=Path(args[args.index("--notes-file") + 1]).read_text(), html_url="example")
    state["writes"].append("create")
elif args[:2] == ["release", "upload"]:
    for filename in args[3:]:
        file = Path(filename)
        release["assets"].append(dict(id=len(release["assets"]) + 100, name=file.name,
            state="uploaded", size=file.stat().st_size, digest="sha256:" + hashlib.sha256(file.read_bytes()).hexdigest()))
        state["writes"].append("upload " + file.name)
else:
    raise SystemExit("Unexpected gh arguments")
path.write_text(json.dumps(state))
if out is not None:
    print(json.dumps(out))
"""


class DistributionTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="pinora distribution ")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_platform_selection_and_historical_artifacts(self):
        stable = distribution.package_plan("0.6.4")
        self.assertEqual([file for group in stable for file in group["files"]], [
            "Pinora-0.6.4-windows-x64-setup.exe",
            "Pinora-0.6.4-windows-x64-portable.zip",
            "Pinora-0.6.4-macos-arm64.dmg",
        ])
        self.assertEqual(len(distribution.package_plan("0.6.4-pre.3")), 1)
        self.assertEqual(len(distribution.package_plan("0.6.4-pre.5")), 2)
        legacy = distribution.package_plan("0.6.4-pre.4", legacy=True)
        self.assertEqual(legacy[0]["artifact"], "Pinora-0.6.4-pre.4-windows-x64-setup")
        self.assertEqual(legacy[0]["files"], ["Pinora-0.6.4-pre.4-windows-x64-setup.exe"])
        with self.assertRaises(ValueError):
            distribution.package_plan("0.6.4/../0.6.5")

    def test_zip_matches_built_binary_and_allowlisted_resources(self):
        executable = self.root / "pinora.exe"
        executable.write_bytes(b"fixture.exe")
        archive = self.root / "portable.zip"
        extracted = self.root / "extracted"
        distribution.make_portable(executable, archive, extracted)
        self.assertEqual(executable.read_bytes(), (extracted / "pinora.exe").read_bytes())
        expected = {"pinora.exe", "LICENSE", "COPYRIGHT",
                    "licenses/image-webp-MIT.txt",
                    "licenses/rxing-APACHE-2.0.txt",
                    "licenses/xcap-APACHE-2.0.txt", "licenses/LICENSE-tauri-nsis"}
        with zipfile.ZipFile(archive) as package:
            self.assertEqual(set(package.namelist()), expected)
        executable.write_bytes(b"other executable")
        with self.assertRaisesRegex(ValueError, "differs"):
            distribution.verify_portable(archive, distribution.portable_payload(executable),
                                         self.root / "mismatched")
        with zipfile.ZipFile(archive, "a") as package:
            package.writestr("../unexpected", b"unshipped file")
        with self.assertRaisesRegex(ValueError, "unexpected"):
            distribution.verify_portable(archive, distribution.portable_payload(executable),
                                         self.root / "unexpected")

    def stage(self, matrix):
        artifacts = self.root / "artifacts"
        assets = self.root / "assets"
        artifacts.mkdir()
        for row in matrix:
            group = artifacts if len(matrix) == 1 else artifacts / row["artifact"]
            group.mkdir(exist_ok=True)
            for name in row["files"]:
                (group / name).write_text(f"fixture: {name}", encoding="ascii")
        distribution.verify_assets(matrix, artifacts, assets, prepare=True)
        return artifacts, assets

    def test_compare_full_and_single_artifact_shapes_and_reject_tampering(self):
        matrix = distribution.package_plan("0.6.4")
        artifacts, assets = self.stage(matrix)
        distribution.verify_assets(matrix, artifacts, assets, prepare=False)
        manifest = assets / distribution.CHECKSUMS
        original = manifest.read_bytes()
        self.assertEqual(len(original.splitlines()), 3)
        manifest.write_bytes(original.splitlines(keepends=True)[0])
        with self.assertRaisesRegex(ValueError, "SHA256SUMS differs"):
            distribution.verify_assets(matrix, artifacts, assets, prepare=False)
        manifest.write_bytes(original)
        portable = matrix[0]["portable"]
        (assets / portable).write_bytes(b"replaced")
        with self.assertRaisesRegex(ValueError, "Release asset differs"):
            distribution.verify_assets(matrix, artifacts, assets, prepare=False)
        (artifacts / matrix[0]["artifact"] / portable).unlink()
        with self.assertRaisesRegex(ValueError, "Unexpected files"):
            distribution.verify_assets(matrix, artifacts, assets, prepare=False)

    def test_windows_only_with_flat_artifact(self):
        matrix = distribution.package_plan("0.6.4-pre.4", legacy=True)
        artifacts, assets = self.stage(matrix)
        distribution.verify_assets(matrix, artifacts, assets, prepare=False)

    def test_windows_setup_only_prerelease_expects_one_installer(self):
        matrix = distribution.package_plan("0.7.1-pre.2")
        self.assertEqual(len(matrix), 1)
        self.assertEqual(matrix[0]["bundle"], "nsis")
        self.assertEqual(matrix[0]["portable"], "")
        self.assertEqual(matrix[0]["files"], ["Pinora-0.7.1-pre.2-windows-x64-setup.exe"])
        self.assertEqual(len(distribution.package_plan("0.7.1-pre.3")), 2)
        artifacts, assets = self.stage(matrix)
        distribution.verify_assets(matrix, artifacts, assets, prepare=False)
        (artifacts / "Pinora-0.7.1-pre.2-windows-x64-portable.zip").touch()
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            distribution.verify_assets(matrix, artifacts, assets, prepare=False)

    @unittest.skipIf(os.name == "nt", "DMG fixture uses a POSIX symlink")
    def test_mac_metadata_and_bundle_resources(self):
        (self.root / "Applications").symlink_to("/Applications")
        contents = self.root / "Pinora.app/Contents"
        (contents / "Resources").mkdir(parents=True)
        for source, relative in distribution.resources().items():
            path = contents / "Resources" / relative
            path.parent.mkdir(exist_ok=True)
            shutil.copyfile(distribution.TAURI / source, path)
        info = {
            "CFBundleDisplayName": "Pinora",
            "CFBundleIdentifier": "com.knowsky404.pinora",
            "CFBundlePackageType": "APPL",
            "CFBundleShortVersionString": "0.6.4",
            "CFBundleVersion": "0.6.4",
            "CFBundleExecutable": "pinora",
            "LSMinimumSystemVersion": "12.3",
            "NSScreenCaptureUsageDescription": "fixture",
        }
        plist = contents / "Info.plist"
        plist.write_bytes(plistlib.dumps(info))
        self.assertEqual(distribution.check_app(self.root, "0.6.4-pre.5"),
                         contents / "MacOS/pinora")
        info["LSMinimumSystemVersion"] = "13.0"
        plist.write_bytes(plistlib.dumps(info))
        with self.assertRaisesRegex(ValueError, "LSMinimumSystemVersion"):
            distribution.check_app(self.root, "0.6.4-pre.5")

    @unittest.skipUnless(sys.platform.startswith("linux"), "Uses Ubuntu release commands")
    def test_draft_retry_digest_provenance_and_published_protection(self):
        matrix = distribution.package_plan("0.6.4")
        _, assets = self.stage(matrix)
        mock = self.root / "gh"
        mock.write_text(FAKE_GH, encoding="utf-8")
        mock.chmod(0o755)
        state_file = self.root / "gh.json"
        source = "a" * 40
        state = {
            "source": source,
            "run": {"conclusion": "success", "event": "push", "head_branch": "v0.6.4",
                    "head_sha": source, "head_repository": {"full_name": "test/Pinora"},
                    "path": ".github/workflows/release.yml@refs/tags/v0.6.4"},
            "release": None,
            "artifacts": [{"name": row["artifact"], "expired": False, "size_in_bytes": 1,
                           "digest": "sha256:" + hashlib.sha256(b"fixture").hexdigest()}
                          for row in matrix],
            "writes": [],
        }
        state_file.write_text(json.dumps(state), encoding="utf-8")
        env = dict(os.environ, MOCK_GH=str(state_file), GH_REPO="test/Pinora",
                   PATH=f"{self.root}:{os.environ['PATH']}", GITHUB_RUN_ID="42",
                   RUNNER_TEMP=str(self.root), GITHUB_OUTPUT=str(self.root / "output"),
                   GITHUB_SERVER_URL="https://github.com", MATRIX=json.dumps(matrix))
        package_names = [file for row in matrix for file in row["files"]]

        def run(mode, success=True):
            result = subprocess.run(
                ["bash", str(distribution.ROOT / "scripts/github-release.sh"), mode,
                 "v0.6.4", source, json.dumps(package_names), str(assets)],
                env=env, capture_output=True, text=True, check=False,
            )
            self.assertEqual(result.returncode == 0, success, result.stderr)
            return json.loads(state_file.read_text(encoding="utf-8"))

        state = run("artifacts")
        removed = state["artifacts"].pop()
        state_file.write_text(json.dumps(state), encoding="utf-8")
        run("artifacts", success=False)
        state["artifacts"].append(removed)
        state_file.write_text(json.dumps(state), encoding="utf-8")
        state = run("draft")
        self.assertEqual(len(state["release"]["assets"]), 4)
        portable = next(asset for asset in state["release"]["assets"] if asset["name"].endswith(".zip"))
        portable.update(size=0, state="starter", digest=None)
        state["writes"] = []
        state_file.write_text(json.dumps(state), encoding="utf-8")
        run("inspect", success=True)  # completeness by name, followed by the file and digest gates
        run("publish", success=False)
        state = run("draft")
        self.assertEqual(state["writes"], ["delete starter", f"upload {portable['name']}"])
        state["release"]["assets"].pop()
        state_file.write_text(json.dumps(state), encoding="utf-8")
        run("inspect", success=False)
        state = run("draft")
        run("inspect")
        state["release"]["assets"][0]["digest"] = "sha256:change"
        state_file.write_text(json.dumps(state), encoding="utf-8")
        run("publish", success=False)
        state["release"]["assets"][0]["digest"] = "sha256:" + distribution.sha256(
            assets / state["release"]["assets"][0]["name"])
        state_file.write_text(json.dumps(state), encoding="utf-8")
        run("inspect")
        state = run("publish")
        self.assertFalse(state["release"]["draft"])
        self.assertEqual(state["writes"][-1], "publish")
        self.assertEqual(run("draft", success=False)["writes"], state["writes"])


if __name__ == "__main__":
    unittest.main()
