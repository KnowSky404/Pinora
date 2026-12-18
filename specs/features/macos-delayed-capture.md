# macOS delayed region capture

## Scope

MP-01 slice. Windows persists a 0–30 second delay for screenshot requests.
macOS exposes one-shot menu presets of 3, 5, 10 and 30 seconds instead. The
normal menu command and shortcut still capture immediately; across-display
capture remains a separate immediate action. No settings, new permission or
automatic retake. At expiry the regular selection workflow uses the display
under the pointer at that time, not where the menu item was originally chosen.

## Functional requirements and design

- FR1: Explicitly arm one bounded delay, show remaining seconds and offer Cancel.
- FR2: Never execute a canceled, replaced or stale intent.
- FR3: Keep existing immediate and cross-display entry points and selection/export boundaries.
- DP1: Session-only status-menu command and countdown presentation.
- DP2: Monotonic deadline, current intent identity and display/session invalidation.
- DP3: Reuse the existing immediate region dispatch only after consuming the intent.

| | DP1 | DP2 | DP3 |
|---|---|---|---|
| FR1 | X | 0 | 0 |
| FR2 | X | X | 0 |
| FR3 | 0 | X | X |

DP1 supplies explicit intent and cancellation; DP2 authorizes dispatch, not
the other way around. Nothing is persisted or copied by the timer. A new
capture command supersedes the timer; display changes, workspace sleep/session
resignation, quitting and explicit cancellation discard it. Suppress dispatch
if the menu is still being tracked at expiry or the monotonic deadline was
missed by more than 750 ms. Delay-cancel applies while the countdown is active;
the normal selection cancellation applies once dispatch starts.

## Acceptance

- DA1: Bounded presets and rounded-up countdown; no dispatch before the deadline.
- DA2: Monotonic grace bound, open menu or changed display suppresses stale dispatch.
- DA3: With a synthetic desktop, check only one pending timer, cancel/rearm,
  countdown visibility, immediate shortcut supersession, sleep and session
  changes; confirm no capture after cancellation. Then verify the selected
  region and all output actions are unchanged. Native UI needs separate validation.

## Capture Region menu default delay

The **Default Delay for Capture Region Menu** setting applies to **Capture Region…** only and can be set to any whole second from 0 to 30. **Immediately** clears the local preference; missing and malformed preferences do not delay. One-shot menu presets use their explicit delay, never the sum of two delays. The shortcut, Magnifier and Across Displays retain their existing immediate behavior. Changing the preference does not arm a capture or alter a pending countdown.

| Requirement | Validated local preference | Entry-scoped scheduling |
|---|---|---|
| Select and retain a valid default | X | 0 |
| Use it only for regular menu capture, never stack | X | X |

Native check: restart/reset, set without capture, ordinary menu countdown, cancellation, one-shot override, unaffected alternate entry points, discard after display/sleep/session/termination changes. Use synthetic content only; portable tests do not prove AppKit menu routing or preference persistence.
