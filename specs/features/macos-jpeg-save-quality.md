# MP-03: per-save JPEG quality

The existing Save panel exposes a labeled 1–100 JPEG quality slider only while
JPEG is selected. The initial value is 90 for each new panel; PNG remains the
default format and does not consume JPEG quality. Windows persists a quality
preference; this is intentionally a per-save choice. File suffix and Cocoa's
replacement confirmation continue to depend only on the selected format/path.

| | DP1: JPEG-only native control | DP2: immutable validated save options | DP3: existing guarded encoding/publication |
|---|---|---|---|
| FR1: choose integer JPEG quality with value visible | X | 0 | 0 |
| FR2: explicit save snapshots quality; cancellation/no JPEG discard | X | X | 0 |
| FR3: only JPEG compression changes; output gates remain | 0 | X | X |

PNG, Copy, Quick Save, filename rules, JPEG alpha/matte treatment and physical
dimensions are unchanged. Cancel discards the entire confirmation. Revision
and current-intent checks still surround encoding/publication. No new files,
settings writes, permissions or security behaviors outside the existing
explicit Save operation.

Portable acceptance covers default, boundaries, invalid rejection, PNG
ignore behavior, unchanged suffix validation and exact 0.01–1.00 scaling.
Apple-only follow-up: verify control visibility and value using keyboard and
VoiceOver, Cancel no write, and local synthetic PNG→JPEG encoding at differing
qualities without dimensions or matte regressions.
