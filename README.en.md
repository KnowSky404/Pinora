# Pinora

This branch develops **Pinora Preview**, which installs and updates separately. The [Windows 0.9.0-rc.14 prerelease](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) and [Wiki](https://github.com/KnowSky404/Pinora/wiki) cover the main Pinora channel. Users of earlier PRE builds need to download the RC manually and verify its SHA-256 before running it.

Pinora is a local-first desktop tool for screenshots, image annotation, and pinned images. Development has moved to an independent Windows native app. The Windows candidate supports adjustable regions, annotations, clipboard copy, PNG/JPEG export, topmost pins and local Windows OCR.

Choose **Capture region** from the tray or press `Ctrl+Shift+9`. Drag to select an area and choose **Copy**, **Edit**, **Save**, **OCR**, or **Pin**. Press Esc to cancel. Exit from the tray.

| First supported platform | Build target | Candidate packages |
| --- | --- | --- |
| Serviced Windows 11 x64 editions starting with 24H2 / build 26100 | .NET 10 SDK, WPF, Windows SDK API target 10.0.26100.0 | Self-contained `win-x64` installer and ZIP, plus a lightweight installer for machines with the x64 .NET 10 Desktop Runtime |

See the [verification record](docs/verification.md), [development guide](docs/development.md), [architecture](docs/architecture.md), [roadmap](docs/roadmap.md), and [distribution contract](docs/distribution.md). Historical Tauri packages remain available in [GitHub Releases](https://github.com/KnowSky404/Pinora/releases). See the [legacy baseline](docs/migration/legacy.md) for source recovery and data compatibility.

Licensed under the [GNU Affero General Public License v3.0 only](LICENSE).
