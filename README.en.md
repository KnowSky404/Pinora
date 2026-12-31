# Pinora

[简体中文](README.md) · [Guide in Chinese](docs/usage.md)

This branch develops **Pinora Preview**. The current candidate, `0.10.0-alpha.11`, is unreleased and awaits Windows 11 testing. [What changed](docs/windows-changes.md) · [Download Pinora 0.9.0 for Windows](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) · [Stable release guide](https://github.com/KnowSky404/Pinora/wiki) · [Checksums](https://github.com/KnowSky404/Pinora/wiki/Windows-090)

Capture a region, mark it up, or pin an image to your desktop for reference. Scrolling capture, text recognition and barcode scanning work locally. Save as PNG, JPEG or lossless WebP. Remote OCR, online translation and uploads require your confirmation. Remote OCR sends the entire image in the recognition window, even if you selected only a few words.

> **Still using 0.9.0?** When replaying an image with `Page Up`, `Ctrl+Q` can save the current selection or the entire previous image if you haven’t made a selection. Press `Esc` to leave history first. In a color or export field, `Esc` can discard all annotations. Click the toolbar to leave the field. Avoid Redo while an effect is pending. Applying an effect clears the redo history. Check the output before sharing. On a pin, **Copy source text** includes covered words. Right-click and choose **Copy displayed pixels** or **Copy visible region** to copy the image.

## Take your first screenshot

1. Open **Pinora Preview** from the Start menu. Double-click its tray icon to open Settings. Selecting **Open Pinora Preview** at the end of setup opens Settings directly.
2. Choose **Start capture** at the top of **Shortcuts** or use the default shortcut `Ctrl+Shift+9`. Both include visible parts of Settings. To hide Settings and keep your draft, right-click the Preview tray icon and choose **Capture region**. Drag to select a region, then adjust the edges or corners. Press `Esc` to cancel selection.
3. Press `C` to copy, `E` to annotate, `S` to save, `P` to pin or `O` to read text locally. On the annotation canvas, use `Ctrl+C` to copy or `Ctrl+S` to save. Use **Redact** to cover sensitive details with solid black. Check the exported image before sharing.

![The selected region shows its pixel size, the Enter and E shortcuts and the capture toolbar](docs/images/preview-selection-en.png)

*Default Preview selection over a synthetic image. The size and key hints stay out of the captured image.*

### Running both editions

Pinora and Pinora Preview have separate settings and default data folders. They use the same default capture shortcut. The shortcut for pinning clipboard contents is off by default. If both editions are running, the shortcut may trigger the other one. Hover over the tray icon to check the active shortcut. If it’s taken, double-click the Preview tray icon, choose a different shortcut in Settings and save. Tray capture is still available. Closing Settings leaves Pinora running. Exit from the tray menu.

[Full guide in Chinese](docs/usage.md)

| First supported platform | Build target | Candidate packages |
| --- | --- | --- |
| Serviced Windows 11 x64 editions starting with 24H2 / build 26100 | .NET 10 SDK, WPF, Windows SDK API target 10.0.26100.0 | Self-contained `win-x64` installer and ZIP, plus a lightweight installer for machines with the x64 .NET 10 Desktop Runtime |

See the [verification record](docs/verification.md), [development guide](docs/development.md), [architecture](docs/architecture.md), [roadmap](docs/roadmap.md), and [distribution contract](docs/distribution.md). Historical Tauri packages remain available in [GitHub Releases](https://github.com/KnowSky404/Pinora/releases). See the [legacy baseline](docs/migration/legacy.md) for source recovery and data compatibility.

Licensed under the [GNU Affero General Public License v3.0 only](LICENSE).
