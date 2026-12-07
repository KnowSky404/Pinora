"""Build and verify the file contract used by the desktop release workflow."""

import argparse
import hashlib
import json
import plistlib
import re
import shutil
import stat
import zipfile
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
TAURI = ROOT / "src-tauri"
CHECKSUMS = "SHA256SUMS"
VERSION = r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?"
WINDOWS_ONLY = {"0.6.4-pre.3", "0.6.4-pre.4"}
WINDOWS_SETUP_ONLY = {"0.7.1-pre.2"}


def package_plan(version, legacy=False):
    require(re.fullmatch(VERSION, version), "Invalid package version")
    prefix = f"Pinora-{version}"
    setup = f"{prefix}-windows-x64-setup"
    setup_only = version in WINDOWS_SETUP_ONLY
    windows = {
        "runner": "windows-2025",
        "target": "x86_64-pc-windows-msvc",
        "bundle": "nsis",
        "extension": "exe",
        "filename": f"{setup}.exe",
        "artifact": setup if legacy else f"{prefix}-windows-x64",
        "files": [f"{setup}.exe"],
        "portable": "" if legacy or setup_only else f"{prefix}-windows-x64-portable.zip",
    }
    if windows["portable"]:
        windows["files"].append(windows["portable"])
    targets = [windows]
    if not setup_only and version not in WINDOWS_ONLY:
        mac = f"{prefix}-macos-arm64"
        targets.append({
            "runner": "macos-15",
            "target": "aarch64-apple-darwin",
            "bundle": "dmg",
            "extension": "dmg",
            "filename": f"{mac}.dmg",
            "artifact": mac,
            "files": [f"{mac}.dmg"],
            "portable": "",
        })
    return targets


def require(condition, message):
    if not condition:
        raise ValueError(message)


def config():
    return json.loads((TAURI / "tauri.conf.json").read_text(encoding="utf-8"))


def resources():
    return config()["bundle"]["resources"]


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def file_names(directory, *, directories=False):
    entries = list(directory.iterdir())
    require(all(not path.is_symlink() and
                (path.is_dir() if directories else path.is_file() and path.stat().st_size)
                for path in entries), f"Unexpected directory or file type in {directory}")
    return {path.name for path in entries}


def portable_payload(executable):
    bundle = config()["bundle"]
    windows = json.loads((TAURI / "tauri.windows.conf.json").read_text(encoding="utf-8"))
    windows_bundle = windows.get("bundle", {})
    require(not bundle.get("externalBin") and not windows_bundle.get("externalBin")
            and "resources" not in windows_bundle,
            "Review the portable payload after changing Windows bundle resources or sidecars")
    payload = {"pinora.exe": executable}
    for source, name in resources().items():
        path = PurePosixPath(name)
        require(not path.is_absolute() and path.as_posix() == name and ".." not in path.parts
                and not any(char in name for char in "\\:") and name not in payload,
                f"Invalid portable resource path: {name}")
        payload[name] = TAURI / source
    for name, path in payload.items():
        require(path.is_file() and not path.is_symlink() and path.stat().st_size,
                f"Missing or empty portable input: {name}")
    return payload


def make_portable(executable, archive, extracted):
    payload = portable_payload(executable)
    with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED) as output:
        for name, source in payload.items():
            # Use a fixed ZIP timestamp and explicit permissions.
            info = zipfile.ZipInfo(name)
            info.create_system = 3
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = (stat.S_IFREG | (0o755 if name.endswith(".exe") else 0o644)) << 16
            with source.open("rb") as original, output.open(info, "w") as member:
                shutil.copyfileobj(original, member)
    verify_portable(archive, payload, extracted)


def verify_portable(archive, payload, extracted):
    with zipfile.ZipFile(archive) as package:
        names = package.namelist()
        require(len(names) == len(payload) and set(names) == set(payload),
                "Portable ZIP contains missing, duplicate or unexpected paths")
        extracted.mkdir()
        for name, original in payload.items():
            info = package.getinfo(name)
            require(stat.S_ISREG(info.external_attr >> 16), f"Unexpected ZIP entry type: {name}")
            with package.open(info) as member:
                digest = hashlib.file_digest(member, "sha256").hexdigest()
            require(digest == sha256(original), f"Portable payload differs from build input: {name}")
            # Extract only validated, allowlisted entries for the Windows startup smoke test.
            package.extract(info, extracted)


def artifact_files(matrix, directory):
    groups = {target["artifact"]: target["files"] for target in matrix}
    # download-artifact extracts a single match directly into the destination.
    if len(groups) != 1:
        require(file_names(directory, directories=True) == groups.keys(), "Unexpected Actions artifact set")
    files = {}
    for name, expected in groups.items():
        group = directory if len(groups) == 1 else directory / name
        require(file_names(group) == set(expected), f"Unexpected files in Actions artifact {name}")
        for filename in expected:
            require(filename not in files, f"Duplicate package filename: {filename}")
            files[filename] = group / filename
    return files


def verify_assets(matrix, directory, release, prepare):
    files = artifact_files(matrix, directory)
    hashes = {name: sha256(path) for name, path in files.items()}
    checksums = "".join(f"{digest}  {name}\n" for name, digest in hashes.items()).encode("ascii")
    if prepare:
        release.mkdir()
        for name, path in files.items():
            shutil.copyfile(path, release / name)
        (release / CHECKSUMS).write_bytes(checksums)
    require(file_names(release) == {*files, CHECKSUMS}, "Unexpected GitHub Release file set")
    require((release / CHECKSUMS).read_bytes() == checksums, "SHA256SUMS differs from the build artifacts")
    for name, digest in hashes.items():
        require(sha256(release / name) == digest, f"Release asset differs from build artifact: {name}")


def check_app(mount, version):
    settings = config()
    bundle = mount / f"{settings['productName']}.app"
    require(bundle.is_dir() and not bundle.is_symlink(), "Pinora.app must be at the DMG root")
    applications = mount / "Applications"
    require(applications.is_symlink() and applications.readlink() == Path("/Applications"),
            "DMG Applications link must point to /Applications")
    contents = bundle / "Contents"
    with (contents / "Info.plist").open("rb") as stream:
        info = plistlib.load(stream)
    expected = {
        "CFBundleDisplayName": settings["productName"],
        "CFBundleIdentifier": settings["identifier"],
        "CFBundlePackageType": "APPL",
        "CFBundleShortVersionString": version.split("-", 1)[0],
        "CFBundleVersion": version.split("-", 1)[0],
        "CFBundleExecutable": settings.get("mainBinaryName", "pinora"),
        "LSMinimumSystemVersion": settings["bundle"]["macOS"]["minimumSystemVersion"],
    }
    for key, value in expected.items():
        require(info.get(key) == value, f"Unexpected {key} in Pinora.app: {info.get(key)!r}")
    require(info.get("NSScreenCaptureUsageDescription"), "Missing screen recording purpose string")
    for source, name in resources().items():
        require(sha256(contents / "Resources" / name) == sha256(TAURI / source),
                f"Incorrect bundle resource: {name}")
    return contents / "MacOS" / expected["CFBundleExecutable"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    plan = commands.add_parser("plan")
    plan.add_argument("version")
    plan.add_argument("--legacy", action="store_true")
    portable = commands.add_parser("portable")
    portable.add_argument("executable", type=Path)
    portable.add_argument("archive", type=Path)
    portable.add_argument("extracted", type=Path)
    assets = commands.add_parser("assets")
    assets.add_argument("matrix", type=json.loads)
    assets.add_argument("artifacts", type=Path)
    assets.add_argument("release", type=Path)
    assets.add_argument("--prepare", action="store_true")
    app = commands.add_parser("app")
    app.add_argument("mount", type=Path)
    app.add_argument("version")
    args = parser.parse_args()
    try:
        match args.command:
            case "plan":
                print(json.dumps(package_plan(args.version, args.legacy), separators=(",", ":")))
            case "portable":
                make_portable(args.executable, args.archive, args.extracted)
            case "assets":
                verify_assets(args.matrix, args.artifacts, args.release, args.prepare)
            case "app":
                print(check_app(args.mount, args.version))
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
