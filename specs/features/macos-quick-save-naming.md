# MP-03: Portable quick-save candidate names

Base: `f049e3382c40aa53489af64d47189dedf76a57f9`. C1/R1 slice of [macOS behavioral parity](macos-windows-parity.md). This slice owns a Foundation-only filename planner and synthetic tests; it does not serialize images, make directories, publish files, or integrate a capture command.

| Functional requirement | DP1: deterministic template render | DP2: portable stem validation | DP3: distinct retry suffix and fixed extension |
| --- | --- | --- | --- |
| FR1: Render the Windows template vocabulary at an explicit local timestamp | X | 0 | 0 |
| FR2: Reject path components, invalid lengths, control characters and device names | X | X | 0 |
| FR3: Produce unique ordered names for bounded retries | X | X | X |

Matches the Windows native fixture vectors for date fields and `$$` and `$seq$`, the historical 24-hour `hh`, 1–1,000 sequences, 480-byte templates and 240-byte stems (before the automatic suffix). The caller must hold the timestamp, local timezone and format fixed across retries. A later publisher must claim a candidate atomically without replacing an existing file, regardless of capitalization or normalization semantics of the destination volume; a name check cannot enforce that guarantee.

Use the caller's captured time and Foundation's Gregorian calendar instead of a date formatter for the limited vocabulary. Preserve portable device-name checks so names can round-trip to Windows. Use format-fixed extensions to avoid accepting another path component from callers.

Acceptance: compare synthetic Windows template and failure vectors, verify a rollover in a non-UTC timezone, and enumerate all retry names. Run `swift test --package-path apps/macos --filter QuickSaveNameTests` on macOS. The isolated Swift package can also exercise these Foundation-only sources on Linux; that does not validate app integration, collisions on disk, or macOS system behavior.
