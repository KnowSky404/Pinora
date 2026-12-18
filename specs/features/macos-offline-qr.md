# MP-06: offline QR text payloads

| Functional requirement | DP1: explicit selected image | DP2: bounded QR-only detector | DP3: inert guarded output |
| --- | --- | --- | --- |
| FR1. Scan only on user command | X | 0 | 0 |
| FR2. Detect QR and discard cancelled or stale results | X | X | 0 |
| FR3. Display literal text and copy only on explicit action | X | X | X |

Scan QR Code reads the current selected or annotated image on this Mac. The shared 16-million-pixel guard and cancel/epoch checks apply. The Vision request accepts only QR, not other barcodes. Results preserve payload text bytes, deduplicate, and limit display to 32 distinct payloads, 4,096 UTF-8 bytes per payload, and 16 KiB total. QR payloads are untrusted text: URLs are neither active links nor fetched or opened, and no payload is persisted. Binary-only results are not shown. Native Vision recognition is separate from portable result-policy fixtures.
