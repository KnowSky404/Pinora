"""Strict SemVer and Windows source-version tests."""

import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import distribution as dist
from release_version import precedence, windows_version


class SemVerTests(unittest.TestCase):
    def test_canonical_order_and_exact_ascii_comparison(self):
        ordered = [
            "0.9.0", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta",
            "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0",
            "1.2.0", "1.10.0",
        ]
        self.assertEqual(sorted(reversed(ordered), key=precedence), ordered)
        self.assertLess(precedence("1.0.0-A"), precedence("1.0.0-a"))
        self.assertLess(precedence("1.0.0-rc.2"), precedence("1.0.0-rc.10"))

    def test_valid_identifiers_and_metadata(self):
        for version in ("0.0.0", "1.0.0-0", "1.0.0-01a.-", "1.0.0+-", "1.0.0-0+001.Win"):
            with self.subTest(version=version):
                precedence(version)
        self.assertEqual(precedence("1.0.0+001"), precedence("1.0.0"))
        self.assertEqual(precedence("1.0.0-1+alpha"), precedence("1.0.0-1+beta"))

    def test_no_coercion_of_invalid_versions(self):
        for version in (
            None, "", "1", "1.0", "1.0.0.0", "v1.0.0", "windows-v1.0.0", " 1.0.0", "1.0.0\n",
            "01.0.0", "1.01.0", "1.0.00", "1.0.0-01", "1.0.0-pre.01", "1.0.0-alpha.01", "1.0.0-",
            "1.0.0+", "1.0.0-r..2", "1.0.0+build.", "1.0.0+foo+bar", "1.0.0-RC_1",
            "1.0.0-２", "1.０.0",
        ):
            with self.subTest(version=version), self.assertRaises(ValueError):
                precedence(version)

    def test_arbitrary_length_numbers_use_decimal_order(self):
        small = "9" * 5000
        big = "1" + "0" * 5000
        self.assertLess(precedence(f"1.0.0-rc.{small}"), precedence(f"1.0.0-rc.{big}"))
        self.assertLess(precedence(f"{small}.0.0"), precedence(f"{big}.0.0"))

    def test_windows_release_subset_preserves_app_updater_and_artifact_names(self):
        for version in ("1.0.0", "1.0.0-alpha.1", "1.0.0-beta.10", "1.0.0-rc.1", "1.0.0-pre.2147483647", "0.8.0-native.9"):
            self.assertEqual(windows_version(version), version)
        for version in ("1.0.0+build.1", "1.0.0-Beta.1", "1.0.0-alpha", "1.0.0-beta.2147483648", "1.0.0-pre.2147483648"):
            with self.subTest(version=version), self.assertRaisesRegex(ValueError, "Windows"):
                windows_version(version)

    def test_windows_core_fits_assembly_metadata(self):
        version = "65534.65534.65534-pre.2147483647"
        self.assertEqual(windows_version(version), version)
        for version in ("65535.1.2", "1.65535.2", "1.2.65535-pre.1", f"{'9' * 5000}.0.0"):
            with self.subTest(version=version), self.assertRaisesRegex(ValueError, "65534"):
                windows_version(version)

    def test_packaging_version_source_is_unique_and_strict(self):
        with tempfile.TemporaryDirectory() as directory:
            props = Path(directory) / "Directory.Build.props"
            for text in ("<PinoraVersion>1.0.0-pre.01</PinoraVersion>",
                         "<PinoraVersion>1.0.0 </PinoraVersion>",
                         "<PinoraVersion>1.0.0</PinoraVersion><PinoraVersion>2.0.0</PinoraVersion>"):
                with self.subTest(text=text), patch.object(dist, "PROPS", props):
                    props.write_text(f"<Project><PropertyGroup>{text}<PinoraRuntimeVersion>10.0.16</PinoraRuntimeVersion>"
                                     "</PropertyGroup></Project>", encoding="utf-8")
                    with self.assertRaises(ValueError):
                        dist.settings()
