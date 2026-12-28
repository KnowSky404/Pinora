# Windows capture toolbar

> 当前 Windows 操作栏默认值、层级归属、排序和输入交互见 [UX-R1](windows-flexible-toolbar.md)。本页保留历史设计与回归要求。

Phase 1 covers the toolbar that appears after selecting a region with the Windows tray capture command or configurable capture hotkey. It also governs the label and anchored popups used by this toolbar. See the [region capture contract](region-capture.md) for selection and pixel output.

## Placement

- Keep capture and selection coordinates in physical pixels. Intersect the selection with each overlay's physical display bounds, subtract that display's origin, then divide by its per-axis DPI scale. Position capture controls in the resulting monitor-local DIPs. The dimensions label reports the full selection's physical pixel size, including for a cross-monitor selection.
- Draw the label on each intersecting overlay. Keep the interactive toolbar on the overlay selected by the capture session's existing endpoint policy. Obey the left or right alignment preference. Prefer the existing below-selection toolbar anchor, then above, then a position clamped to the overlay. Place the dimensions label around the same selection while reserving the toolbar rectangle. If the selection uses the whole display, an in-selection position is acceptable. The top-edge case must leave the label and toolbar separate even when both prefer the space below the selection.
- Place open capture menus relative to the toolbar control that opened them. Use the same monitor-local bounds and reserve the toolbar and label rectangles. Prefer a free position beside or above/below the toolbar when the usual position would collide. Windows may further constrain the menu to the monitor working area.
- Keep order and placement stable as selection details and magnifier state change. Choose the expanded or compact toolbar from monitor width rather than selection width. In compact mode, keep the primary and output controls visible, wrap as needed, and move secondary commands into More.

## Controls

- Keep Pin, Save and Copy together in that order. Copy always copies. Annotate always enters inline annotation. Use distinct icons. Highlight the initial action and put its Enter hint in its tooltip and accessible help. The preference controls whether Enter initially copies or opens annotation. After Tab moves focus, Enter activates the focused control as before.
- Keep OCR and the magnifier toggle directly reachable. In wide mode, show secondary controls directly. In compact mode, More contains the existing Quick Save, code scan, scrolling capture, upload review, precise region and magnifier options, plus replay when available. Preserve the loupe-disabled preference and keep magnifier controls out of the tab order when unavailable.
- Use a fixed-width magnifier button with a visible checkmark when active. Include the on/off state in the tooltip and accessible name. Keep magnifier setting values visible. Preserve M and existing sampling shortcuts. Preserve capture cancellation with Escape, while an open menu or exact-region editor gets its existing local Escape behavior first.
- Use icons for the toolbar and More commands. Give each command an English and Simplified Chinese tooltip on hover and keyboard focus, an accessible name and help text, readable focus and state indicators in high contrast, and a stable language-independent AutomationId. Keep normal Tab order aligned with the visual order.
- Route every action to the existing capture, edit, or output dispatch. Keep pixels, shortcuts, live/replay constraints and existing I/O boundaries. Use existing WPF styling and dependencies.

## Later annotation work

First separate `MarkTool` from command mapping. Use explicit annotation command descriptors for labels, icons, shortcuts and ordering, and map drawing commands to `MarkTool` only when applying the drawing mode. Model non-drawing commands independently. Then give annotation stable shared output controls with the same Pin, Save and Copy order and group the tool palette by purpose. Bring annotation and capture output controls together only after verifying keyboard routing, commit/cancel behavior, and raw versus annotated output through both paths.

## Verification

- On Linux, test DIP placement with negative origins at 100%, 150% and 200%, including top-edge collision, right and bottom clamping, and full-display selections. Run the pinned SDK's locked Windows-target build separately.
- In Windows WPF tests, enter through the selection overlay/session, exercise wide and narrow layouts, verify visible controls and AutomationIds, dispatch direct and overflow actions, and cover Enter, Escape, Tab and magnifier state without changing selection pixels.
- On Windows 11, launch from the tray and the configured hotkey, exercise both Enter preferences, and verify keyboard navigation, high contrast, mixed-DPI displays, capture output and focus restoration. Record hosted Windows and real Windows 11 results separately. See the [device checklist](../../docs/verification.md).
