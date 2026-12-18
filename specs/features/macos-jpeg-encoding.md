# MP-03: Native JPEG raster encoding

Base: `f049e3382c40aa53489af64d47189dedf76a57f9`. This is a C1/R1 slice of [macOS behavioral parity](macos-windows-parity.md). It owns a standalone encoder and synthetic tests; capture geometry, clipboard, save/quick save, PNG, WebP, metadata import, and the editor remain unchanged.

- **FR1:** Validate JPEG quality (1–100, default 90) and bounded pixel dimensions before encoding.
- **FR2:** Encode one JPEG at the supplied raster's original size with transparency matted over white.
- **FR3:** Return finalized bytes only; never write a file or attach source metadata.
- **DP1:** Integer quality mapping and JPEG dimension/pixel checks.
- **DP2:** ImageIO JPEG destination with its documented default white matte.
- **DP3:** In-memory, single-image finalization; accept only an already-selected `CGImage`, not a source container.

| Requirement | DP1 | DP2 | DP3 |
| --- | --- | --- | --- |
| FR1 | X | 0 | 0 |
| FR2 | X | X | 0 |
| FR3 | 0 | X | X |

Validate before generating output. Prefer the system encoder's white matte over an extra full-frame buffer or encoder dependency. Quality and the 48-million-pixel budget follow the Windows native reference; a legal Windows JPEG need not be byte-identical to Apple ImageIO output.

Acceptance: synthetic decode tests check JPEG identity, one frame, original dimensions, opaque and translucent bands, default/invalid quality, and overflow-safe dimension guards. Run `swift test --package-path apps/macos --filter CaptureJPEGTests` on macOS; wiring save commands and device acceptance are separate.

## Explicit PNG and JPEG save

| Functional requirement | DP1: explicit format in Save panel | DP2: selected-raster codec | DP3: validated user destination |
| --- | --- | --- | --- |
| FR1. Choose PNG or JPEG without changing quick copy | X | 0 | 0 |
| FR2. Preserve the selected native pixels and documented format policy | X | X | 0 |
| FR3. Save only after the user confirms a destination and current session | X | X | X |

The existing icon-only Save control and across-display Save option open a native panel with PNG selected by default. PNG is byte-for-byte the captured PNG; JPEG transcodes that already-cropped PNG at quality 90, with the ImageIO white matte and original dimensions. Copy remains PNG. No files are written on cancel or JPEG conversion failure. The system panel remains the authority for explicit replacement confirmation; no automatic filename or quick-save path is introduced. Reject a returned destination with an extension that does not match the selected codec; do not rewrite the URL after AppKit authorizes it. Check the layout epoch again after the panel and after off-main JPEG encoding. WebP, quality preferences and quick-save UI are separate work.
