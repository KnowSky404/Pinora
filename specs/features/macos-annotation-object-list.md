# macOS annotation object removal

The editor's Marks list shows frontmost first, including overlapping marks.
Rows identify actual committed UUIDs and display only localized kind and
ordinal (no label contents). It uses the existing 512-mark document limit.
An explicit removal at idle removes exactly that current UUID; stale IDs
are no-ops and never retarget by index. Undo/redo restores order and style.
Cancel closes the list. There is no default key that removes or exports,
no global Delete command, and no output, movement, redaction or canvas
hit-testing in this slice.

Portable fixtures cover exact overlapping ID, stale ID, order, undo/redo,
and drawing-time rejection. Native UI follow-up should check keyboard/
VoiceOver, narrow editor layout, selection/cancel and editor invalidation.
