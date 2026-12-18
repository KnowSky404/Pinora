# MP-05: pin the selected capture to the desktop

| Functional requirement | DP1: explicit Pin on current selection | DP2: bounded local image and floating panel | DP3: deterministic lifetime |
| --- | --- | --- | --- |
| FR1. Pin only the user-selected captured pixels | X | 0 | 0 |
| FR2. Keep a bounded memory-only preview above other windows | X | X | 0 |
| FR3. Never retain pins after close or app exit | X | X | X |

Single-display, across-display, and annotated results can be pinned only by explicitly choosing **Pin Screenshot**. No pasteboard, file, external input, or network is involved. A fresh capture or editor session is not needed after creating a pin. PNG identity, one frame, and pixel dimensions are checked before decode; the capture layout is checked again before opening the panel. Up to 12 pins and 24 million source pixels may be retained; closing a pin frees the budget. The initial panel fits the visible area; a small source still gets a usable window. Windows-style native-size exact mapping, import, click-through, pin groups, and pin persistence are not in this batch.

Synthetic tests cover capacity and fit on negative-origin displays. The macOS panel implementation still needs native build and desktop acceptance before claiming window-manager behavior.
