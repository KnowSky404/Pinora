# Pinora

[简体中文](README.md) · [Wiki](https://github.com/KnowSky404/Pinora/wiki) · [User guide (Chinese)](docs/usage.md)

Pinora is a local-first, native Windows screenshot tool. Adjust a capture region, stitch scrolling screenshots, add annotations, or pin an image above other windows for reference. Recognize text and barcodes locally and export PNG, JPEG, or lossless WebP.

## Download for Windows

[0.9.0-rc.14](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) is a **release candidate (prerelease)**. It supports in-service editions of **Windows 11 x64 starting with 24H2 (build 26100)**.

| Package | Download | Requirements |
| --- | --- | --- |
| Self-contained installer (recommended) | [Pinora-0.9.0-rc.14-windows-x64-setup.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-setup.exe) | Runtime included |
| Lightweight installer | [Pinora-0.9.0-rc.14-windows-x64-setup-lite.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-setup-lite.exe) | Install the [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) first |
| Self-contained portable ZIP | [Pinora-0.9.0-rc.14-windows-x64-portable.zip](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-portable.zip) | Runtime included. Extract all files and run `Pinora.exe`. |

**The installers and app are unsigned.** Windows may show an unknown publisher warning. Before running the file, use PowerShell in the download folder to compare its hash with the corresponding entry in [SHA256SUMS](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/SHA256SUMS). If the hashes differ, do not run it. For the recommended installer, use this command.

```powershell
Get-FileHash -Algorithm SHA256 .\Pinora-0.9.0-rc.14-windows-x64-setup.exe
```

## Upgrade

- Older PRE builds cannot detect RC updates. Choose the matching package manually from the RC.14 downloads above.
- Save your work, exit from the tray, and choose the original installation folder in the same type of installer. Uninstall the self-contained edition before switching to the lightweight installer. Extract portable updates to a new folder. Portable and installed copies share capture preferences.
- RC.14 fixes a problem opening recent images with some system calendars. Dates now use the Gregorian calendar and local time for both display and search.

## Quick start

1. Launch Pinora and choose **Capture region** from the tray or press the default shortcut `Ctrl+Shift+9`.
2. Drag to select a region and drag its edges or corners to resize it. Press `C` to copy, `E` to annotate, `S` to save, `O` to recognize text, or `P` to pin the image. Press `Esc` to cancel the capture.
3. Double-click the tray icon to open settings. Closing settings leaves the app running. Exit from the tray menu.

## Privacy

Capture and processing run locally by default. The recent images list and automatic encrypted storage are off by default. You can also save encrypted snapshots locally. Remote OCR, remote translation, and MicroBin uploads require your explicit choice and confirmation. Remote OCR sends the **entire image** in the recognition window, even when you select only a few words. Remote translation sends all the text in the input field. Uploads send the full PNG shown in the preview.

## Documentation and older versions

- [Feature matrix](docs/migration/matrix.md) · [Known differences](docs/migration/windows-local.md) · [Verification record](docs/verification.md)
- [Older releases and Tauri packages](https://github.com/KnowSky404/Pinora/releases) · [Legacy data and recovery](docs/migration/legacy.md)
- [Development and builds](docs/development.md) · [Architecture](docs/architecture.md) · [Roadmap](docs/roadmap.md) · [Native migration baseline and audits](docs/migration/baseline.md)
- [Windows distribution](docs/distribution.md) · [Branches and release steps](docs/windows-branches.md) · [Version policy](docs/windows-release-policy.md) · [Changelog by branch](docs/windows-changes.md)

Licensed under the [GNU Affero General Public License v3.0 only](LICENSE).
