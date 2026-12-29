"""Validate the standalone Windows Native x64 candidate contract."""

import argparse
import hashlib
import json
import re
import shutil
import stat
import struct
import zipfile
from pathlib import Path, PurePosixPath
from xml.etree import ElementTree

from release_version import windows_version

ROOT = Path(__file__).resolve().parents[1]
PROPS = ROOT / "apps/windows/Directory.Build.props"
CHECKSUMS = "SHA256SUMS"
BUILD_INFO = "build-info.json"
FRAMEWORKS = {"Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"}
SHARED_RUNTIME_MINIMUM = "10.0.0"
NATIVE_X64 = {
    "Pinora.exe", "hostfxr.dll", "hostpolicy.dll", "coreclr.dll",
    "PresentationNative_cor3.dll", "wpfgfx_cor3.dll",
}
APP_FILES = {
    "Pinora.exe", "Pinora.dll", "Pinora.Core.dll", "Pinora.Platform.Windows.dll",
    "Pinora.deps.json", "Pinora.runtimeconfig.json", "LICENSE", "COPYRIGHT", BUILD_INFO,
    "licenses/inno-setup-LICENSE.txt",
}
RUNTIME_FILES = (NATIVE_X64 - {"Pinora.exe"}) | {
    "PresentationFramework.dll", "System.Windows.Forms.dll", "System.Private.CoreLib.dll",
}
REQUIRED = APP_FILES | RUNTIME_FILES | {
    "licenses/netcore-LICENSE.txt", "licenses/netcore-THIRD-PARTY-NOTICES.txt",
    "licenses/windowsdesktop-LICENSE.txt", "licenses/wpf-THIRD-PARTY-NOTICES.txt",
    "licenses/winforms-THIRD-PARTY-NOTICES.txt",
}
COMMIT = re.compile(r"[0-9a-f]{40}")
PATH_COMPONENT = re.compile(r"[A-Za-z0-9_.-]+", re.ASCII)
DEVICE_NAME = re.compile(r"CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]", re.IGNORECASE)
MAX_UNCOMPRESSED = 600 * 1024 * 1024
MAX_PARTS = 4000


def require(condition, message):
    if not condition:
        raise ValueError(message)


def settings(path=None):
    try:
        props = ElementTree.parse(path or PROPS)
    except ElementTree.ParseError as error:
        raise ValueError(f"Invalid Windows version source: {error}") from error
    values = []
    for name in ("PinoraVersion", "PinoraRuntimeVersion"):
        entries = props.findall(f".//{name}")
        require(len(entries) == 1 and entries[0].text, f"Expected exactly one {name} in the Windows version source")
        values.append(entries[0].text)
    version, runtime = values
    return windows_version(version), runtime


def names(version):
    windows_version(version)
    prefix = f"Pinora-{version}-windows-x64"
    return f"{prefix}-setup.exe", f"{prefix}-setup-lite.exe", f"{prefix}-portable.zip"


def digest(stream):
    return hashlib.file_digest(stream, "sha256").hexdigest()


def sha256(path):
    with path.open("rb") as stream:
        return digest(stream)


def pe_x64(stream, name):
    header = stream.read(64)
    require(len(header) == 64 and header[:2] == b"MZ", f"Invalid DOS header: {name}")
    offset = struct.unpack_from("<I", header, 60)[0]
    require(64 <= offset <= 1024 * 1024, f"Invalid PE offset: {name}")
    stream.seek(offset)
    header = stream.read(26)
    require(len(header) == 26 and header[:4] == b"PE\0\0", f"Invalid PE signature: {name}")
    require(header[4:6] == b"\x64\x86" and header[24:26] == b"\x0b\x02", f"Expected x64 PE32+: {name}")


def valid_name(name):
    path = PurePosixPath(name)
    return bool(path.parts) and path.as_posix() == name and all(
        PATH_COMPONENT.fullmatch(part) and part not in {".", ".."} and not part.endswith(".")
        and not DEVICE_NAME.fullmatch(part.split(".")[0])
        for part in path.parts
    )


def publish_manifest(directory):
    require(directory.is_dir() and not directory.is_symlink(), f"Expected a publish directory: {directory}")
    payload = {}
    for file in directory.rglob("*"):
        name = file.relative_to(directory).as_posix()
        require(not file.is_symlink() and valid_name(name), f"Invalid publish path: {name}")
        if file.is_dir():
            continue
        require(file.is_file() and file.stat().st_size > 0, f"Invalid publish file: {name}")
        payload[name] = sha256(file)
    return payload


def verify_installed(publish, installed):
    actual = publish_manifest(installed)
    expected = publish_manifest(publish)
    require(actual.pop("unins000.exe", None), "Installed uninstaller is missing")
    require(actual.pop("unins000.dat", None), "Installed uninstall manifest is missing")
    actual.pop("unins000.msg", None)
    require(expected == actual, "Installed payload differs from the publish directory")


def verify_lite(directory, version, commit):
    files = publish_manifest(directory)
    require(APP_FILES <= files.keys(), f"Missing lightweight files: {sorted(APP_FILES - files.keys())}")
    file_names = {PurePosixPath(name).name.casefold() for name in files}
    bundled_runtime = file_names & {name.casefold() for name in RUNTIME_FILES}
    require(not bundled_runtime, f"The lightweight payload includes bundled runtime files: {sorted(bundled_runtime)}")
    with (directory / "Pinora.exe").open("rb") as stream:
        pe_x64(stream, "Pinora.exe")
    identity = json.loads((directory / BUILD_INFO).read_bytes())
    require(identity == {
        "version": version, "commit": commit, "rid": "win-x64",
        "runtime": SHARED_RUNTIME_MINIMUM, "deployment": "framework-dependent",
    }, "Lightweight build identity differs from the requested version or source")
    config = json.loads((directory / "Pinora.runtimeconfig.json").read_bytes())["runtimeOptions"]
    frameworks = {(item["name"], item["version"]) for item in config.get("frameworks", [])}
    require(frameworks == {(name, SHARED_RUNTIME_MINIMUM) for name in FRAMEWORKS}
            and "includedFrameworks" not in config and config.get("rollForward") == "LatestPatch",
            "The lightweight payload must use a shared .NET 10 Desktop Runtime")
    deps = json.loads((directory / "Pinora.deps.json").read_bytes())
    require(deps["runtimeTarget"]["name"].endswith("/win-x64"), "Unexpected runtime dependency target")


def verify_portable(path, version, runtime, commit, expected=None):
    with zipfile.ZipFile(path) as archive:
        members = archive.infolist()
        require(0 < len(members) <= MAX_PARTS, "Invalid portable member count")
        require(sum(member.file_size for member in members) <= MAX_UNCOMPRESSED, "Portable payload exceeds size limit")
        member_names = {member.filename.casefold() for member in members}
        require(len(member_names) == len(members), "Duplicate portable paths")
        files = {}
        for member in members:
            name = member.filename
            mode = (member.external_attr >> 16) & 0xffff
            require(valid_name(name) and not member.is_dir() and member.file_size > 0
                    and stat.S_IFMT(mode) in {0, stat.S_IFREG}, f"Invalid portable member: {name}")
            require(not any(parent.as_posix().casefold() in member_names for parent in PurePosixPath(name).parents),
                    f"Portable path conflicts with a file: {name}")
            with archive.open(member) as stream:
                files[name] = digest(stream)  # Reading to EOF checks the ZIP CRC.

        require(REQUIRED <= files.keys(), f"Missing portable files: {sorted(REQUIRED - files.keys())}")
        if expected is not None:
            require(files == expected, "Portable ZIP differs from the publish directory")

        for name in sorted(NATIVE_X64):
            with archive.open(name) as stream:
                pe_x64(stream, name)

        for name in [BUILD_INFO, "Pinora.runtimeconfig.json", "Pinora.deps.json"]:
            require(archive.getinfo(name).file_size <= 8 * 1024 * 1024, f"Invalid metadata size: {name}")
        require(json.loads(archive.read(BUILD_INFO)) == {
            "version": version, "commit": commit, "rid": "win-x64", "runtime": runtime,
        }, "Portable build identity differs from the requested version, source or runtime")

        config = json.loads(archive.read("Pinora.runtimeconfig.json"))["runtimeOptions"]
        require({(item["name"], item["version"]) for item in config.get("includedFrameworks", [])}
                == {(name, runtime) for name in FRAMEWORKS}, "Expected both self-contained .NET runtime packs")
        deps = json.loads(archive.read("Pinora.deps.json"))
        require(deps["runtimeTarget"]["name"].endswith("/win-x64"), "Unexpected runtime dependency target")


def checksum_bytes(directory, assets):
    return "".join(f"{sha256(directory / name)}  {name}\n" for name in sorted(assets)).encode("ascii")


def verify(directory, version, runtime, commit, expected=None, *, write_checksums=False):
    assets = set(names(version))
    expected_names = assets if write_checksums else assets | {CHECKSUMS}
    require({path.name for path in directory.iterdir()} == expected_names, "Unexpected Windows candidate file set")
    for name in expected_names:
        file = directory / name
        require(file.is_file() and not file.is_symlink() and file.stat().st_size > 0, f"Missing or empty asset: {name}")

    setup, lite, portable = names(version)
    for installer in (setup, lite):
        with (directory / installer).open("rb") as stream:
            pe_x64(stream, installer)
    verify_portable(directory / portable, version, runtime, commit, expected)
    checksums = checksum_bytes(directory, assets)
    if write_checksums:
        with (directory / CHECKSUMS).open("xb") as stream:
            stream.write(checksums)
    else:
        require((directory / CHECKSUMS).read_bytes() == checksums, "SHA256SUMS differs from the Windows candidate")


def prepare(publish, directory, version, runtime, commit):
    payload = publish_manifest(publish)
    _, _, portable = names(version)
    with zipfile.ZipFile(directory / portable, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for name in sorted(payload):
            info = zipfile.ZipInfo(name)
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            with (publish / name).open("rb") as stream, archive.open(info, "w") as member:
                shutil.copyfileobj(stream, member)
    verify(directory, version, runtime, commit, payload, write_checksums=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("version")
    for action in ["prepare", "verify"]:
        command = commands.add_parser(action)
        command.add_argument("directory", type=Path)
        command.add_argument("--commit", required=True)
        command.add_argument("--publish", type=Path, required=action == "prepare")
    lite = commands.add_parser("verify-lite")
    lite.add_argument("directory", type=Path)
    lite.add_argument("--commit", required=True)
    install = commands.add_parser("verify-installed")
    install.add_argument("publish", type=Path)
    install.add_argument("installed", type=Path)
    args = parser.parse_args()
    try:
        if args.command == "verify-installed":
            verify_installed(args.publish, args.installed)
            return
        version, runtime = settings()
        if args.command == "version":
            print(version)
            return
        require(COMMIT.fullmatch(args.commit), "Expected a full source commit SHA")
        if args.command == "prepare":
            prepare(args.publish, args.directory, version, runtime, args.commit)
        elif args.command == "verify-lite":
            verify_lite(args.directory, version, args.commit)
        else:
            expected = publish_manifest(args.publish) if args.publish else None
            verify(args.directory, version, runtime, args.commit, expected)
    except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
