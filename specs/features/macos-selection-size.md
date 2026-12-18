# macOS single-display selection size

Read-only visual counterpart to the Windows selection size badge. In the
single-display region overlay, display the crop dimensions in physical pixels
while drawing, moving, resizing or nudging a valid rectangle. The badge calls
the exact pixel crop helper shared with toolbar/export selection, so reversed
drag, edge clamping and non-integer display scale do not acquire a separate
conversion policy. Do not modify image/output geometry.

The compact monochrome badge is overlay decoration, not a toolbar control or
a separate input target. Prefer above the selection, then below, then inside
with at least eight points of inset to keep corner handles clear. Stay in the
overlay bounds and away from a visible toolbar. Hide rather than overlap on
tight geometry. Closing the overlay clears the decoration; nothing is captured
from the decoration itself, saved, logged or sent. The cross-display overlay,
magnifier, exact-coordinate editing and Windows are unchanged.

## Acceptance

- SB1: Portable tests cover bounds, right/top edges, toolbar contention, full
  screen and an invalid or too small available region.
- SB2: A synthetic native screen at 1× and Retina scale verifies displayed
  numbers match resulting PNG dimensions, including reverse drag, tiny
  selection, border clamp, move/resize and keyboard nudging.
- SB3: During interaction and after selection, badge does not intercept input,
  obscure corner handles or overlap the icon toolbar. Cancel closes it, and
  copy/save are unchanged. SB2/SB3 require separate native UI validation.
