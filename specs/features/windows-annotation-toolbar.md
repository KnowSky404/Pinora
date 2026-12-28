# Windows annotation toolbar · Phase 2

> 当前 Windows 操作栏默认值、层级归属、排序和输入交互见 [UX-R1](windows-flexible-toolbar.md)。本页保留历史设计与回归要求。

This phase follows the [capture toolbar redesign](windows-capture-toolbar.md). It covers annotation in the standalone editor, on a capture overlay, and when editing an existing pin.

## Tool identity

- Give each drawing command a stable control keyed by its `MarkTool` and a language-independent AutomationId. The palette declares its presentation order explicitly. A tool keeps its localized name, icon and drawing behavior if separators, panel structure or position change.
- Resolve the configured startup tool, programmatic Select activation and the `V` shortcut by identity. Inline annotation uses the same tool controls and applies its margins and hints by identity.
- Keep the first code change limited to command and control identity. Preserve the existing tool order, ergonomics, output commands, shortcuts, saved style keys, cancellation and output pixels.

## Command presentation

Use icons for annotation commands in the standalone editor, inline capture and pin editing. Show the localized command label and any shortcut on hover and keyboard focus, and preserve the accessible name, help and control identity. Keep settings and current values visible.

## Follow-up layout

In a separate change, align the annotation output controls with capture. Keep Pin, Save and Copy together and keep secondary export or recognition actions separate. For an existing pin, preserve Apply to Pin as the primary action and distinguish it from Copy and Save. Highlight the primary action and include the current Enter behavior in its tooltip wherever Enter finishes editing. Group less frequent drawing tools by purpose while keeping their identities and reachable keyboard order.

Land this layout only after Windows regressions cover both surfaces and the supported output modes. Compare Tab and Enter routing, Escape at each editing level, undo and redo, output dispatch, and the output pixels for raw capture, inline annotation, the standalone editor and pin editing. Include English and Simplified Chinese, mixed DPI and high contrast in desktop acceptance.

## Verification

- Exercise the standalone editor and real capture-session inline entry with a non-tool element inserted ahead of the drawing controls. Selecting or activating a tool must affect its mapped control and preserve behavior.
- Check stable AutomationIds and localized names for all drawing tools. Continue to exercise saved presets, mark editing, inline return to selection and rendered output with the existing WPF suites.
- Record Windows hosted tests and real Windows 11 interaction separately. The cross-build verifies that the WPF tests compile on Linux.
