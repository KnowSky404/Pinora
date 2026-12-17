# Pinora for macOS (local development)

This independent native target requires macOS 14+ and a Swift 6 toolchain. It is not part of any Windows release, nor is its bundle version a public release number.

```sh
cd apps/macos
swift test
./scripts/stage-local-app.sh
```

The staging command builds an ad-hoc-signed development bundle in an isolated directory and prints its path; it does not open the app or use an Apple Developer certificate. Under a managed runner which rejects SwiftPM's nested sandbox, pass `--disable-sandbox` to either command for this local dependency-free package. The outer managed sandbox still applies. Do not add that flag to global settings.

When doing interactive acceptance on a non-sensitive desktop, launch the same staged bundle throughout the test. Use Pinora's menu bar button → **Capture Region…**. If needed, add that local bundle in **System Settings → Privacy & Security → Screen & System Audio Recording**, then quit and reopen it. Drag inside the display to select, press Escape to cancel, and use **Copy PNG**, **Save PNG…** or **Discard**. The still is local and temporary; the app does not auto-save, keep history, or upload. The archive is neither notarized nor a supported public download.

See [the milestone spec](../../specs/features/macos-capture-foundation.md) for pending real-device and parity checks.
