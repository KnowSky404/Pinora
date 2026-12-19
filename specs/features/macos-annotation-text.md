# macOS plain-text annotation

MP-04 plain-text slice. Choose Text, enter a single line, choose Place Text, then
click the image. Return only ends field editing; it does not insert a label,
apply changes or output. Do not arm while the field still has marked IME text.
Editing again, a tool change or viewport change invalidates the armed value.
One successful image click consumes it. Clicks outside the image do not place.
The canvas removes its Undo/Redo key equivalents during label field editing
and guards its action callbacks while the field editor owns first responder,
so text undo stays in the system text field.

| | DP1: separate typed/armed/placed states | DP2: bounded plain-label document value | DP3: existing undo and clipped renderer |
|---|---|---|---|
| FR1: explicit committed input and placement | X | 0 | 0 |
| FR2: retain allowed Unicode without interpretation or unbounded content | X | X | 0 |
| FR3: preview and Apply draw the same clipped label; cancel never outputs | 0 | X | X |

Limits: 160 grapheme clusters and 512 UTF-8 bytes, no line breaks, controls,
bidi controls, or whitespace-only/format-only labels. Preserve meaningful
spaces, CJK, emoji joiners and combining marks; text is literal, never markup
or a link action. Use the selected size and color with local CoreText
fallback and top-left upright rendering with existing image clipping. Existing
Apply, undo/redo, canvas limits, output and cancellation remain.

Portable tests cover policy, Unicode and coordinates, no-op invalid placement,
and one reversible document entry. Native acceptance remains for field Return,
IME composition, field-only Cmd+Z/Shift+Cmd+Z, canvas undo after focus transfer,
keyboard/VoiceOver and visual/raster rendering.


## Edit an existing mark

Choose Marks → select a text mark → Edit Existing Text, then explicitly choose
Save Text. Return in the text field does not save. Existing single-line
validation applies before dismissal; invalid input stays in the dialog. Finish
any IME composition before saving. Cancel, unchanged
or invalid text, non-text marks, and stale snapshots do not touch undo/redo.
A successful replacement is one undoable action and retains the mark identity,
anchor, style, and layer. The list never shows the raw text; the explicit
edit dialog is prefilled. This does not save/copy/export the image, add rich
text, or move the mark.

With Text selected, the size menu displays the actual 16–76 image-pixel label
sizes. A newly placed mark snapshots its size; editing its text retains the
size. The text scale follows Windows' 12 + 4 × stroke-width mapping.

**Duplicate Text Label** adds a separate mark above existing marks. It keeps
the exact text, size, color and opacity, and moves the anchor by 8 image pixels
on each axis with room (prefer right and down). If neither axis has room,
nothing changes. The anchor remains inside; glyphs can still clip at edges.
The new mark can be undone independently. This does not use the clipboard.

## Resize an existing label

Select Text and choose a size, then open Marks, select a text label and
apply **Set Text Size to … px**. The action shows the target image-pixel
size using the same 16–76 px scale as placement. Only the selected label's
size changes. Its text, anchor, identity, layer, color, opacity and pattern
remain intact. Existing clipping applies. Undo and redo each take one edit.
A missing or non-text selection, invalid or unchanged size, or active drawing
leaves the document and redo history unchanged.

## Recolor an existing label

Choose a palette color, select a text label in Marks, then use **Apply Current
Color to Text**. Only the selected label's RGB channels change. Preserve its
identity, layer, exact text, anchor, opacity, size and pattern. Undo and redo
each take one edit. An unchanged color, stale selection, non-text mark or
active draft leaves history intact. The separate shape action still excludes text.
