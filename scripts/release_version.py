"""SemVer precedence and the version subset supported by Windows packaging."""

import re

TAG_PREFIX = "windows-v"
NUMBER = r"(?:0|[1-9][0-9]*)"
CORE = rf"{NUMBER}\.{NUMBER}\.{NUMBER}"
IDENTIFIERS = r"[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*"
SEMVER = re.compile(rf"({CORE})(?:-({IDENTIFIERS}))?(?:\+{IDENTIFIERS})?")
WINDOWS = re.compile(rf"({CORE})(?:-(?:alpha|beta|rc|native|pre)\.({NUMBER}))?")


def numeric_key(digits):
    # Canonical decimal strings compare numerically by length, then by digits.
    return len(digits), digits


def precedence(version):
    match = SEMVER.fullmatch(version) if isinstance(version, str) else None
    if match is None:
        raise ValueError(f"Invalid SemVer version: {version!r}")
    core, suffix = match.groups()
    prerelease = []
    for item in suffix.split(".") if suffix else ():
        if item.isdigit():
            if len(item) > 1 and item.startswith("0"):
                raise ValueError(f"Invalid SemVer numeric prerelease identifier: {item!r}")
            prerelease.append((0, numeric_key(item)))
        else:
            prerelease.append((1, item))
    # A version without a prerelease suffix wins over any prerelease of the same core.
    # Build metadata is intentionally excluded from the comparison.
    return tuple(map(numeric_key, core.split("."))), suffix is None, tuple(prerelease)


def windows_version(version):
    precedence(version)
    match = WINDOWS.fullmatch(version)
    if match is None:
        raise ValueError("Windows packaging supports stable, alpha.N, beta.N, rc.N and historical pre.N/native.N versions without build metadata")
    core, iteration = match.groups()
    # The .NET assembly version reserves 65535; the installer accepts the same core fields.
    if any(numeric_key(part) > numeric_key("65534") for part in core.split(".")):
        raise ValueError("Windows assembly version components must be at most 65534")
    if iteration is not None and numeric_key(iteration) > numeric_key("2147483647"):
        raise ValueError("Windows updater requires a prerelease number that fits Int32")
    return version
