# macOS About

The status menu opens an offline About dialog with version and build from the running bundle. Missing or malformed values display as Unavailable; debug binaries do not impersonate a staged version. While a capture/countdown is active it does not open; its own modal state prevents a new capture. No data is written, no update request is made, and release metadata is unchanged. Native acceptance: open and dismiss in a staged bundle; confirm the displayed versions against its Info.plist and that About neither arms nor interrupts a capture.
