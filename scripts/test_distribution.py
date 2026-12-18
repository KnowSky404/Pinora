"""Contract unit tests; fixture PE headers are synthetic, not runnable files."""

import io
import json
import struct
import tempfile
import unittest
import zipfile
from pathlib import Path

import distribution as dist
from release_preflight import verify_release
from windows_lite_preview import prepare_lite


class CandidateContract(unittest.TestCase):
    version = "3.5.1-pre.2"
    runtime = "10.0.16"
    commit = "a" * 40

    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory()
        self.addCleanup(self.scratch.cleanup)
        root = Path(self.scratch.name)
        self.publish = root / "publish"
        self.assets = root / "assets"
        self.publish.mkdir()
        self.assets.mkdir()
        setup, lite, portable = dist.names(self.version)
        self.setup = self.assets / setup
        self.zip = self.assets / portable
        self.setup.write_bytes(self.pe())
        self.lite = self.assets / lite
        self.lite.write_bytes(self.pe())
        for name in dist.REQUIRED:
            file = self.publish / name
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(self.pe() if name in dist.NATIVE_X64 else b"test fixture\n")

        self.json(dist.BUILD_INFO, {
            "version": self.version, "commit": self.commit, "rid": "win-x64", "runtime": self.runtime,
        })
        self.json("Pinora.runtimeconfig.json", {"runtimeOptions": {"includedFrameworks": [
            {"name": name, "version": self.runtime} for name in sorted(dist.FRAMEWORKS)
        ]}})
        self.json("Pinora.deps.json", {"runtimeTarget": {"name": ".NETCoreApp,Version=v10.0/win-x64"}})

    def json(self, filename, content):
        (self.publish / filename).write_text(json.dumps(content), encoding="utf-8")

    @staticmethod
    def pe(machine=0x8664):
        data = bytearray(96)
        data[:2] = b"MZ"
        struct.pack_into("<I", data, 60, 64)
        data[64:68] = b"PE\0\0"
        struct.pack_into("<H", data, 68, machine)
        struct.pack_into("<H", data, 88, 0x20B)
        return data

    def prepare(self):
        dist.prepare(self.publish, self.assets, self.version, self.runtime, self.commit)

    def check(self):
        dist.verify(self.assets, self.version, self.runtime, self.commit)

    def test_windows_assets_alone_pass_for_previews_and_stables(self):
        for version in ("3.5.1-native.2", "3.5.1"):
            with self.subTest(version=version):
                for path in self.assets.iterdir():
                    path.unlink()
                self.version = version
                setup, lite, _ = dist.names(version)
                (self.assets / setup).write_bytes(self.pe())
                (self.assets / lite).write_bytes(self.pe())
                self.json(dist.BUILD_INFO, {
                    "version": version, "commit": self.commit, "rid": "win-x64", "runtime": self.runtime,
                })
                self.prepare()
                self.check()
                self.assertFalse(any(path.suffix == ".dmg" for path in self.assets.iterdir()))

    def test_lite_evaluation_projects_only_the_verified_lite_and_its_hash(self):
        self.prepare()
        stage = self.assets.parent / "lite-stage"
        manifest_digest = dist.sha256(self.assets / dist.CHECKSUMS)
        args = (self.assets, stage, self.version, self.runtime, self.commit,
                "windows-eval-v" + self.version, [[]], [[]])
        with self.assertRaisesRegex(ValueError, "reviewed candidate"):
            prepare_lite(*args, "0" * 64)
        self.assertFalse(stage.exists())
        lite_hash = prepare_lite(*args, manifest_digest)
        self.assertEqual(dist.sha256(self.lite), lite_hash)
        self.assertEqual({self.lite.name, dist.CHECKSUMS}, {item.name for item in stage.iterdir()})
        self.assertEqual((stage / dist.CHECKSUMS).read_bytes(), f"{lite_hash}  {self.lite.name}\n".encode("ascii"))
        self.assertEqual((stage / self.lite.name).read_bytes(), self.lite.read_bytes())
        with self.assertRaises(FileExistsError):
            prepare_lite(*args, manifest_digest)

    def test_lite_evaluation_does_not_accept_partial_or_mutated_candidate(self):
        self.prepare()
        stage = self.assets.parent / "lite-stage"
        args = (self.assets, stage, self.version, self.runtime, self.commit,
                "windows-eval-v" + self.version, [[]], [[]], dist.sha256(self.assets / dist.CHECKSUMS))
        self.setup.unlink()
        with self.assertRaisesRegex(ValueError, "candidate file set"):
            prepare_lite(*args)
        self.setup.write_bytes(self.pe())
        with self.lite.open("ab") as stream:
            stream.write(b"tampered")
        with self.assertRaisesRegex(ValueError, "SHA256SUMS"):
            prepare_lite(*args)
        self.assertFalse(stage.exists())

    def test_missing_each_windows_asset_rejects_release(self):
        self.prepare()
        for path in (self.setup, self.lite, self.zip, self.assets / dist.CHECKSUMS):
            data = path.read_bytes()
            path.unlink()
            with self.assertRaisesRegex(ValueError, "file set"):
                self.check()
            path.write_bytes(data)

    def test_checksums_detect_modification(self):
        self.prepare()
        with self.setup.open("ab") as stream:
            stream.write(b"extra bytes")
        with self.assertRaisesRegex(ValueError, "SHA256SUMS"):
            self.check()

    def test_non_x64_setup_and_native_dependency_are_rejected(self):
        with self.assertRaisesRegex(ValueError, "x64 PE32"):
            dist.pe_x64(io.BytesIO(self.pe(0x14C)), self.setup.name)
        (self.publish / "hostpolicy.dll").write_bytes(self.pe(0xAA64))
        with self.assertRaisesRegex(ValueError, "x64 PE32.*hostpolicy"):
            self.prepare()

    def test_invalid_lightweight_installer_architecture_is_rejected(self):
        self.lite.write_bytes(self.pe(0x14C))
        with self.assertRaisesRegex(ValueError, "Expected x64 PE32.*setup-lite"):
            self.prepare()

    def test_lightweight_payload_requires_shared_net10_desktop_runtime(self):
        for filename in dist.REQUIRED - dist.APP_FILES:
            (self.publish / filename).unlink()
        self.json(dist.BUILD_INFO, {
            "version": self.version, "commit": self.commit, "rid": "win-x64",
            "runtime": dist.SHARED_RUNTIME_MINIMUM, "deployment": "framework-dependent",
        })
        options = {
            "rollForward": "LatestPatch",
            "frameworks": [{"name": name, "version": dist.SHARED_RUNTIME_MINIMUM}
                           for name in sorted(dist.FRAMEWORKS)],
        }
        self.json("Pinora.runtimeconfig.json", {"runtimeOptions": options})
        dist.verify_lite(self.publish, self.version, self.commit)

        bundled = self.publish / "coreclr.dll"
        bundled.write_bytes(self.pe())
        with self.assertRaisesRegex(ValueError, "includes bundled runtime"):
            dist.verify_lite(self.publish, self.version, self.commit)
        bundled.unlink()
        options["frameworks"] = [{"name": "Microsoft.NETCore.App", "version": "10.0.0"}]
        self.json("Pinora.runtimeconfig.json", {"runtimeOptions": options})
        with self.assertRaisesRegex(ValueError, "shared .NET 10 Desktop Runtime"):
            dist.verify_lite(self.publish, self.version, self.commit)

    def test_missing_windows_desktop_runtime_is_rejected(self):
        self.json("Pinora.runtimeconfig.json", {"runtimeOptions": {"includedFrameworks": []}})
        with self.assertRaisesRegex(ValueError, "runtime packs"):
            self.prepare()

    def test_wrong_source_or_version_does_not_pass(self):
        self.prepare()
        for version, commit in ((self.version, "b" * 40), ("4.0.0", self.commit)):
            with self.assertRaisesRegex(ValueError, "identity"):
                dist.verify_portable(self.zip, version, self.runtime, commit)

    def test_portable_rejects_unsafe_and_case_colliding_entries(self):
        self.prepare()
        with zipfile.ZipFile(self.zip, "a") as archive:
            archive.writestr("pInOrA.exe", b"collision")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.check()
        second = self.assets / "unsafe.zip"
        with zipfile.ZipFile(second, "w") as archive:
            archive.writestr("../Pinora.exe", b"unsafe")
        with self.assertRaisesRegex(ValueError, "Invalid portable member"):
            dist.verify_portable(second, self.version, self.runtime, self.commit)

    def test_portable_rejects_case_insensitive_file_directory_conflicts(self):
        self.prepare()
        with zipfile.ZipFile(self.zip, "a") as archive:
            archive.writestr("pinora.exe/extra.dll", b"conflict")
        with self.assertRaisesRegex(ValueError, "conflicts with a file"):
            self.check()

    def test_release_preflight_binds_the_assets_to_the_recorded_manifest(self):
        self.prepare()
        manifest = self.assets / dist.CHECKSUMS
        recorded = dist.sha256(manifest)
        tag = f"windows-v{self.version}"
        history = [[{"tag_name": "windows-v3.5.1-pre.1"}]]

        def preflight(source, acceptance_digest):
            verify_release(self.assets, self.version, self.runtime, source, tag, [[]], history,
                           acceptance_digest)

        preflight(self.commit, recorded)
        with self.assertRaisesRegex(ValueError, "identity"):
            preflight("b" * 40, recorded)
        with self.assertRaisesRegex(ValueError, "lowercase hex"):
            preflight(self.commit, "not-a-digest")

        # A matching replacement manifest must still fail the original acceptance.
        with self.setup.open("ab") as stream:
            stream.write(b"changed installer")
        manifest.write_bytes(dist.checksum_bytes(self.assets, set(dist.names(self.version))))
        with self.assertRaisesRegex(ValueError, "device acceptance record"):
            preflight(self.commit, recorded)

    def test_publish_bytes_must_match(self):
        self.prepare()
        (self.publish / "Pinora.dll").write_bytes(b"another build")
        with self.assertRaisesRegex(ValueError, "differs from"):
            dist.verify(self.assets, self.version, self.runtime, self.commit, dist.publish_manifest(self.publish))


if __name__ == "__main__":
    unittest.main()
