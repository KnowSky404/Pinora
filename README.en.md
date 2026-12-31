# Pinora

[简体中文](README.md) · [Wiki](https://github.com/KnowSky404/Pinora/wiki) · [User guide (Chinese)](docs/usage.md)

Pinora is a local-first, native Windows screenshot tool. Adjust a capture region, stitch scrolling screenshots, add annotations, or pin an image above other windows for reference. Recognize text and barcodes locally and export PNG, JPEG, or lossless WebP.

> [!IMPORTANT]
> **Check the output before sharing images from 0.9.0.** The [0.9.1 fixes](docs/windows-changes.md) are unreleased and await Windows 11 testing.
>
> - **Annotations** · Use **Redact** to cover sensitive details. Pressing `Esc` in a color or export field can discard all annotations. Select a tool with the mouse. Paste the result locally or reopen the saved file to check the redactions.
> - **Pins** · **Copy source text** includes covered words. Right-click the pin and choose **Copy displayed pixels** or **Copy visible region**. You can also close the menu, press `Ctrl+C` on the pin and release `C` first.
> - **History** · `Ctrl+Q` can save a whole previous capture. Press `Esc` to leave history.

## Download for Windows

[Pinora 0.9.0 for Windows](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) is a **stable release** for in-service editions of **Windows 11 x64**, starting with 24H2 (build 26100).

| Package | Download | Requirements |
| --- | --- | --- |
| Self-contained installer (recommended) | [Pinora-0.9.0-windows-x64-setup.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup.exe) | Runtime included |
| Lightweight installer | [Pinora-0.9.0-windows-x64-setup-lite.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup-lite.exe) | Install the [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) first |
| Self-contained portable ZIP | [Pinora-0.9.0-windows-x64-portable.zip](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-portable.zip) | Runtime included. Extract all files and run `Pinora.exe`. |

**The installers and app are unsigned.** Windows may show an unknown publisher warning. Before running the file, compare its hash with the matching entry in [SHA256SUMS](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/SHA256SUMS). If the hashes differ, do not run it. For the recommended installer, run this command in PowerShell from the download folder.

```powershell
Get-FileHash -Algorithm SHA256 .\Pinora-0.9.0-windows-x64-setup.exe
```

## Upgrade

- On `0.8.0-pre.13` or `0.9.0-rc.14`, open **About** from the tray menu and select **Check for updates**, or use the links above. Download and install updates manually. Stable builds only offer newer stable releases.
- Save your work and exit from the tray. Use the same installer type and keep the original installation folder. Uninstall the self-contained edition before switching to the lightweight installer. See [Installation and upgrades (Chinese)](https://github.com/KnowSky404/Pinora/wiki/Installation).
- Extract portable updates to a new folder. Portable and installed copies share capture preferences. If you also use Pinora Preview, keep the installation folders separate and avoid nesting them.

## Quick start

1. Launch Pinora and choose **Capture region** from the tray or press the default shortcut `Ctrl+Shift+9`.
2. Drag to select a region and drag its edges or corners to resize it. Press `C` to copy, `E` to annotate, `S` to save, `O` to recognize text, or `P` to pin the image. Press `Esc` to cancel the capture.
3. Double-click the tray icon to open settings. Closing settings leaves the app running. Exit from the tray menu.

## Privacy

Capture and processing run locally by default. Recent images and automatic encrypted storage are off by default. You can save encrypted snapshots locally. Remote services require your explicit choice and confirmation. Remote OCR sends the **entire image**, even if you select only a few words. Remote translation sends all the input text. MicroBin uploads the full PNG shown in the preview.

## Documentation and older versions

- [Feature matrix](docs/migration/matrix.md) · [Known differences](docs/migration/windows-local.md) · [Verification record](docs/verification.md)
- [Older releases and Tauri packages](https://github.com/KnowSky404/Pinora/releases) · [Legacy data and recovery](docs/migration/legacy.md)
- [Development and builds](docs/development.md) · [Architecture](docs/architecture.md) · [Roadmap](docs/roadmap.md) · [Native migration baseline and audits](docs/migration/baseline.md)
- [Windows distribution](docs/distribution.md) · [Branches and release steps](docs/windows-branches.md) · [Version policy](docs/windows-release-policy.md) · [Changelog by branch](docs/windows-changes.md)

Licensed under the [GNU Affero General Public License v3.0 only](LICENSE).
