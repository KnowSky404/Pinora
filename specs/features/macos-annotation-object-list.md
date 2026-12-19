# macOS annotation object removal

The editor's Marks list shows frontmost first, including overlapping marks.
Rows show the layer ordinal and localized kind. Numbered steps also show
the same series and number as the canvas, for example “2. Numbered step B3”
or “2. 步骤编号 B3”. Plain steps use the number alone after the kind.
Rows never include user text or step captions. Actions use the committed
UUID even when the ordinal changes or a deleted number is reused.
The list uses the existing 512-mark document limit.
An explicit removal at idle removes exactly that current UUID; stale IDs
are no-ops and never retarget by index. Undo/redo restores order and style.
Cancel closes the list. There is no default key that removes or exports,
no global Delete command, and no output, movement, redaction or canvas
hit-testing in this slice.

Portable fixtures cover exact overlapping ID, stale ID, order, undo/redo,
and drawing-time rejection. Native UI follow-up should check keyboard/
VoiceOver, narrow editor layout, selection/cancel and editor invalidation.

The existing mark chooser also supports **Duplicate Shape or Polyline** for a selected rectangle, ellipse, line, arrow or committed polyline. A new frontmost editable mark uses the original style, translated by up to eight physical pixels per axis; placement tries forward then backward without stretching. If no whole-pixel offset fits or the mark is unsupported, nothing changes. The copy is one undoable edit. No clipboard, export, or automatic commit outside the editor.

A polyline copy uses a fresh ID and the same ordered vertices and stroke style.
Use all vertices to find a single whole-pixel translation per axis, up to eight
pixels forward or, if that cannot fit one pixel, backward. Keep a blocked axis
fixed. If both axes are blocked, the mark limit is reached, the ID is stale or
a draft is active, leave the document, draft and redo history intact.

The mark list offers explicit **Move Forward One Layer** and **Move Backward One Layer** actions. One action swaps the selected mark with one neighbor in back-to-front render order, preserving the complete mark and its identity. At either boundary the unavailable direction is a no-op. Each successful move is one undo/redo edit. The dialog requires an explicit mark and action; no selection or action means no change, and no image is captured or saved.

The chooser offers four explicit move directions, translating a selected rectangle, ellipse, line, arrow, polyline, text label or numbered step by exactly eight source pixels as one undoable mark replacement. Identity, style and stacking order remain unchanged. If the translated geometry would leave the image, or the mark is unsupported, the edit is a no-op. No capture, export or keyboard shortcut is added.

For text, move only the anchor. Preserve the exact label, size and color.
The anchor must stay inside the image, excluding the right and bottom edges.
Glyphs may still clip at the image boundary. A rejected move preserves redo
and any active drawing draft.

For a numbered step, move its center and keep its caption, number and series.
The center must remain inside the image, excluding the right and bottom edges.
The marker and caption follow the existing clipping and placement rules.
Moving a step does not advance any series. A rejected move preserves redo.

For a committed polyline, move all vertices together in their original order.
Vertices may land exactly on a canvas edge. If any vertex would cross an edge,
reject the whole move and preserve redo. An unfinished path stays untouched.
