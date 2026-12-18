# MP-06: local text recognition

| Functional requirement | DP1: explicit bounded selection | DP2: cancellable Vision worker | DP3: local read-only result |
| --- | --- | --- | --- |
| FR1. Analyze only the selected PNG on demand | X | 0 | 0 |
| FR2. Reject oversized input and suppress stale or cancelled results | X | X | 0 |
| FR3. Display text without exporting until asked | X | X | X |

Explicit **Recognize Text** works on the selected or annotated raster. Decode only a single PNG image of up to 16 million pixels. Use Apple Vision off the main actor and request supported English and Simplified Chinese in UI-language order. If neither is supported, use Vision's default. Cancellation can discard a synchronous Vision call's result without interrupting it immediately. Output is capped at 512 lines and 64 KiB. Results are read-only and nonselectable; only Copy All writes to the clipboard after checking the capture again, and it has no default shortcut. No provider, upload, file persistence, automatic copy, QR/barcode recognition or scrolling capture is introduced.
