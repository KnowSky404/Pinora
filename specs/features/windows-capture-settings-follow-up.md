# Windows capture settings follow-up

For the implemented extension to FR3 see [two-level toolbar customization](windows-two-level-toolbar.md).

Baseline: native Windows main and Windows 0.8.0-pre.13. This slice does not change macOS, release workflows, credentials, or network transfer consent.

| Requirement | DP1 command styling and overflow | DP2 screenshot launch source | DP3 bounded toolbar preferences | DP4 service settings launcher |
| --- | --- | --- | --- | --- |
| FR1 Only active modes have persistent selection; the magnifier button opens its settings when activated | X | 0 | 0 | 0 |
| FR2 Screenshot initiated inside Pinora includes the visible settings window | 0 | X | 0 | 0 |
| FR3 Order or hide optional actions without losing command access | X | 0 | X | 0 |
| FR4 Find and manage OCR/upload profiles without sending content | 0 | 0 | 0 | X |

FR3 depends on FR1's command IDs and overflow contract, not their appearance. Separate persisted preferences from rendering; default to the current order when no preference exists, normalize unknown/duplicate IDs, and retain stable IDs and keyboard commands. Do not hide cancellation or the only usable output. Include reset and restore tests, compact and wide layouts, persistence with older config, keyboard and accessibility verification. No legacy action customization was found in the native baseline beyond alignment; inspect an exact legacy profile before promising automatic migration.

FR4 reuses the existing typed profile store: expose settings entry points for remote OCR and MicroBin without requiring a screenshot or attempting a request. Preserve separate Windows credential storage, explicit save/delete confirmations, and per-send preview/confirmation. Do not auto-load or auto-submit an old remote address or token. Verify profile operations with synthetic data and ensure opening/closing settings makes no network requests.

Acceptance for the UI repairs: verify Enter, M, hover labels and accessible names in the Windows interactive test suite; verify no Copy or Edit default fill, no persistent magnifier border, the active magnifier menu is anchored to its icon at both display widths, Esc dismisses the menu while preserving magnification, and selected fill only while magnification is active. A Windows 11 desktop check should verify both the in-window start button and the global hotkey keep visible settings in the snapshot, while tray capture still hides settings. A Linux cross-build does not prove any of those interactions.
