# Pinora for macOS (local development)

This independent native target requires macOS 14+ and a Swift 6 toolchain. It is not part of any Windows release, nor is its bundle version a public release number.

```sh
cd apps/macos
swift test
./scripts/stage-local-app.sh
```

The staging command builds an ad-hoc-signed development bundle in an isolated directory and prints its path; it does not open the app or use an Apple Developer certificate. Under a managed runner which rejects SwiftPM's nested sandbox, pass `--disable-sandbox` to either command for this local dependency-free package. The outer managed sandbox still applies. Do not add that flag to global settings.

When doing interactive acceptance on a non-sensitive desktop, launch the same staged bundle throughout the test. Use Pinora's menu bar button → **Capture Region…**. If needed, select **Request Permission…** and grant access for that bundle in **System Settings → Privacy & Security → Screen & System Audio Recording**, then quit and reopen it. If Pinora is not listed after requesting permission, add the staged bundle manually in the same settings pane. Drag inside the display to select, press Escape to cancel, and use the icon toolbar to copy, save, or cancel. Hover for labels. Before exporting, drag inside the box to move it, drag a corner to resize it, or drag outside to select a replacement (invalid drags keep the previous region). With the selection focused, arrow keys move it one captured pixel at a time; Tab navigates the toolbar. If the display layout changes, the capture is discarded; an already-open export dialog may remain visible but cannot export that image. The still is local and temporary; the app does not auto-save, keep history, or upload. The bundle is neither notarized nor a supported public download.

See the [capture foundation](../../specs/features/macos-capture-foundation.md) and [Windows parity plan](../../specs/features/macos-windows-parity.md) for implementation and device-acceptance status.

## Optional capture shortcut

From Pinora's menu, choose **Capture Shortcut** and select one of the listed Control–Command chords. The default is **Off**. A successful choice is kept in Pinora's own preferences and restored when the app opens. Choose **Off** to release it. If macOS rejects a replacement, an already-working chord is retained; if restoration fails, menu capture is still available and the reason appears in the shortcut submenu. If macOS cannot release an old chord, that chord can no longer capture in Pinora; use **Retry Shortcut Cleanup** or quit Pinora. The shortcut runs the same permission and active-session checks as the menu command.

Pinora registers only the chosen chord instead of monitoring the keyboard. This feature does not request Accessibility or Input Monitoring access. Global delivery and system-shortcut conflicts still need interactive testing.
