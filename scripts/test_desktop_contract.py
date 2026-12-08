"""Verify the local WebView and portable Rust core boundaries."""

import json
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TAURI = ROOT / "src-tauri"


class DesktopContractTests(unittest.TestCase):
    def test_webview_resources_and_connections_are_local(self):
        for path in TAURI.glob("tauri*.conf.json"):
            with self.subTest(path=path.name):
                security = json.loads(path.read_text(encoding="utf-8")).get("app", {}).get("security", {})
                self.assertNotIn("dangerousDisableAssetCspModification", security)
                self.assertNotIn("devCsp", security)
                if path.name != "tauri.conf.json" and "csp" not in security:
                    continue
                csp = {fields[0]: set(fields[1:])
                       for directive in security["csp"].split(";")
                       if (fields := directive.split())}
                self.assertEqual(csp["default-src"], {"'self'"})
                self.assertEqual(csp["script-src"], {"'self'"})
                self.assertLessEqual(csp["style-src"], {"'self'", "'unsafe-inline'"})
                self.assertLessEqual(csp["img-src"], {"'self'", "data:"})
                self.assertLessEqual(csp["connect-src"], {"ipc:", "http://ipc.localhost"})
                for directive in ("object-src", "base-uri", "frame-src"):
                    self.assertEqual(csp[directive], {"'none'"})

    def test_native_permissions_are_scoped_to_local_windows(self):
        main_only = {
            "allow-capture-region", "allow-save-settings", "allow-remote-ocr-settings",
            "allow-image-host-settings", "allow-translation-settings",
        }
        for path in TAURI.glob("capabilities/*.json"):
            with self.subTest(path=path.name):
                document = json.loads(path.read_text(encoding="utf-8"))
                capabilities = document if isinstance(document, list) else document.get("capabilities", [document])
                for capability in capabilities:
                    self.assertFalse(capability.get("remote"))
                    for permission in capability["permissions"]:
                        identifier = permission if isinstance(permission, str) else permission["identifier"]
                        self.assertNotIn(identifier.partition(":")[0], {"fs", "http", "shell"})
                        if identifier in main_only:
                            self.assertEqual(capability["windows"], ["main"])
                            self.assertFalse(capability.get("webviews"))
                        if identifier.startswith("allow-selection-"):
                            self.assertEqual(capability["windows"], ["selection"])
                            self.assertFalse(capability.get("webviews"))

    def test_portable_core_cannot_depend_on_desktop_shell(self):
        manifest = tomllib.loads((ROOT / "crates/pinora-core/Cargo.toml").read_text(encoding="utf-8"))
        for table in [manifest, *manifest.get("target", {}).values()]:
            for section in ("dependencies", "dev-dependencies", "build-dependencies"):
                for name, dependency in table.get(section, {}).items():
                    package = dependency.get("package", name) if isinstance(dependency, dict) else name
                    self.assertNotRegex(package, r"^(tauri(?:-|$)|pinora$)")


if __name__ == "__main__":
    unittest.main()
