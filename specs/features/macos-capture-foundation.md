# Native macOS capture foundation (revision 1)

Base: `5eeb2f9df45a64ecb36fb1e80af818591dc644f1`. C3 (cross-platform expansion), R2 (sensitive capture and user-controlled output). Windows behavior, CI, packages, and release gates are unchanged. macOS 14 is the candidate minimum; only the development OS is available for this build.

Integration lead coordinates one implementation owner for `apps/macos` and this spec; separate reviewer has no write rights. Implement in `feat/macos-native-foundation` in the isolated Mac checkout. Contract: the platform adapter produces one frozen display image; coordinates passed from selection UI to core are display-local points from the top left, converted to integral pixels in the captured image. Output is only the cropped PNG, never the frozen display image. No dependencies, background capture, history, logging, or network.

| ID | Acceptance |
| --- | --- |
| MAC-01 | A menu bar capture command targets the display currently under the pointer. No capture at launch or without consent. Unavailable permission gives explicit instructions and cannot fall back to another capture source. |
| MAC-02 | Drag in any direction to crop one frozen display. Escape, invalid geometry, a changed display configuration, or cancellation cannot export. The crop includes touched pixels, clipped to actual image dimensions. |
| MAC-03 | Only explicit Copy or Save exports PNG; Save uses the system picker and cancellation leaves no file. A failed operation is reported without exposing screenshot or path. |
| MAC-04 | SwiftPM builds and runs synthetic mapping/PNG tests; local app bundle staging needs no credentials. No command in this verification opens the app, prompts for Screen Recording, reads a real screenshot or touches the clipboard. |

Local synthetic tests establish coordinate/encoding behavior only. MAC-01/02/03 require interactive Owner verification in a controlled desktop session, including granted and denied permission, cancellation, Retina output, paste and save. Coverage of mixed-DPI/multi-monitor placement and transitions, HDR, hotkeys, toolbar and magnifier, annotation, pinning, OCR, preferences, startup, and signed/notarized distribution is deferred. Stable release waits for the separately agreed macOS parity gate and Owner approval; do not replace any Windows prerelease asset.
