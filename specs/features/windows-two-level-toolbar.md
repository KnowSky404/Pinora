# Windows two-level toolbar customization

> 当前 Windows 操作栏默认值、层级归属、排序和输入交互见 [UX-R1](windows-flexible-toolbar.md)。本页保留历史设计与回归要求。

Status: implementation under verification, C2/R2. Baseline: Windows Alpha.1, `6ece788100606c9cb391ab39c99bff50e068e158`. Implementation follows PR #232 revision `d29b574`. No release or workflow changes. Supersede the optional-actions-only scope in the [capture settings follow-up](windows-capture-settings-follow-up.md) when implementing this feature, not the capture or annotation dispatch contracts. Where the older [phase-one toolbar specification](windows-capture-toolbar.md) conflicts with the current magnifier interaction or selection styling, follow the Alpha.1 implementation and the capture follow-up; do not restore a default Copy highlight or a secondary More entry for magnifier settings.

## Evidence and scope

[Windows PRE.12 settings](https://github.com/KnowSky404/Pinora/blob/5ffb9fc912060ff7c9e4b6185af609faa720850c/apps/windows/src/Pinora.App/Presentation/ToolbarGroups.cs) exposed a dedicated Toolbar page. Its checkbox put each command on the first row or in its classified second-level menu; it provided Reset. It listed 18 common commands plus drawing tools. Capture and pin annotation shared the layout. The [historic model](https://github.com/KnowSky404/Pinora/blob/5ffb9fc912060ff7c9e4b6185af609faa720850c/apps/windows/src/Pinora.Core/ToolbarLayout.cs) stored level overrides but no independent order. [PR #147](https://github.com/KnowSky404/Pinora/pull/147) explicitly left the incompatible older grouping/customization out of PRE.13. Alpha.1 restores only six optional capture actions through one shared order and a bulk More overflow; it does not restore grouped placement or drawing-tool layout.

Restore configurable placement for the surviving commands and drawing tools on the region-capture toolbar, inline annotation and pin editing. Give the shared annotation palette the same ordering on the standalone editor where those tools are supported; editor-only commands do not move to other surfaces. Within-level ordering is new functionality requested by the Owner, not a claim about PRE.12. Do not restore retired Export Style, change remote-service policies, or redesign macOS, output formats, menus unrelated to the toolbar, or global preference storage. Screen-side alignment remains its separate existing option. Changing an action's position affects its representation, not its command or shortcut.

## Requirements and design matrix

DP1: stable capability and command registry. DP2: draft editor and logical layout. DP3: capture/annotation projections and compact fallback. DP4: compatible read adapter and existing explicit save. DP5: interaction and safeguards.

| Requirement | DP1 IDs | DP2 editor | DP3 projection | DP4 compatibility | DP5 safeguards |
| --- | --- | --- | --- | --- | --- |
| FR1 Move eligible commands between levels and order both levels | X | X | X | 0 | X |
| FR2 Consistent placement across supported capture and annotation surfaces | X | 0 | X | 0 | X |
| FR3 Never lose required actions, menu anchoring or keyboard focus | X | 0 | X | 0 | X |
| FR4 Preserve eligible Alpha and surviving PRE preferences without implicit writes | X | X | 0 | X | X |
| FR5 Accessible settings, layout preview and reversible reset | X | X | X | 0 | X |

Implement DP1 and pure layout projection before the WPF editor and configuration adapter; bind both to the same descriptors before integrating. DP4 consumes the same stable IDs and grouping policy; it does not depend on WPF. Render availability must not change the stored layout, and UI preview must not write it back. Keep user placement separate from compact rendering so resizing cannot create a persistence cycle.

## Layout and interactions

- Add a visible **Toolbar / 操作栏** settings page. Retarget the existing Capture settings shortcut to that page rather than keeping competing editors. Show a primary row and the classified secondary groups: Recognize (Read), Save and share (File), Region, Annotation (Edit), Drawing, and More. The editor lists real localized action labels and marks an action's supported contexts or fixed placement.
- Provide keyboard-accessible **Move up / down**, **Move to primary / secondary**, and **Reset toolbar** actions. Moving to another level appends within the destination segment or the action's canonical group; the user can then reorder. Allow the order of secondary group triggers and their children to be edited. Secondary categories remain semantic; no arbitrary reclassification or third tier in this batch. Keep primary optional-action order apart from fixed control slots; do not imply protected buttons can cross those slots. A preview mirrors both levels for the chosen surface, including effective overflow, without executing commands.
- Use one registry of stable IDs, group, context availability and immutable-anchor policy; project it onto each existing surface independently. The six Alpha IDs remain valid; aliases from old PascalCase IDs are migration-only. Default projections match current Alpha for unconfigured users, with specific defaults for commands not previously configurable. A command appears only once at a given supported surface. Paint/dispatch by stable ID rather than visual index; maintain toolkit icons, tooltips and accessibility names, selection state, shortcut routing, enabled state, and output behavior.
- Identify fixed controls in the registry and explain them in settings. Keep cancel/back, the ordinary always-reachable completion/commit action (including Apply to Pin in that context), and existing critical output access in their protected slots. Keep the magnifier as its own anchor on capture; activating it opens its existing own settings, not a category proxy. Keep Escape and existing keyboard shortcuts independent of ordering; unavailable controls remain absent. Do not let customization hide all exit/output controls. Do not accidentally revive removed Export Style or let other actions inherit its ID.
- In a compact viewport, use the existing monitor-width rule and overflow/anchoring. Preserve relative order and category identity when moving optional primary actions out of view; a compact rescue launcher must remain accessible even if normal categories cannot fit. Keep focus order aligned with the rendered layout, with no duplicated invocation. Ignored keys cannot change capture/annotation state. Esc closes one active submenu level and returns focus to its parent; repeated keydown cannot cancel capture. Retain icon-only rendered toolbar commands with localized hover/focus explanations. Settings must be reachable without capturing or sending content. Opening, reordering and previewing the layout must not start capture or take focus from any capture overlay before a user action. Preserve capture launch, first displayed snapshot and the existing in-window start behavior that includes the visible Pinora window.

## Compatibility and rollback

- Use a versioned toolbar-only layout record under the existing preferences boundary. Do not change the store path, other keys, profile behavior, or apply buttons' established semantics. Normalize bounded known stable IDs, valid placement and order; resolve duplicates deterministically, ignore unknown/retired IDs and append newly known actions in deterministic defaults. A malformed new record must not break all settings or destructively replace other sections.
- Prefer a valid explicit new layout. Otherwise import Alpha's six IDs' relative order and primary/overflow placement; if surviving PRE.12 `toolbarOverrides` is also present, use it only for recognized configurable actions not covered by the Alpha layout. Ignore conflicting or protected overrides. A PRE-only record maps recognized IDs via an explicit old-to-new ID table and the published historic default level; since old data stores no order, use canonical group/default order. Invalid/missing config falls back to defaults. Do not promise recovery of a legacy field already removed by a prior settings save.
- Read/migrate in memory on open. Use the existing deliberate Save to persist valid layout; Cancel, startup, masks/preview and resets before Save leave the disk unchanged. Update the old/new field matrix and tests before choosing how to round-trip old toolbar keys for rollback. Never rely on the old binary reading keys it does not understand; retain an offline backup/test fixture when testing version rollback. Preserve unrelated data across migration and app rollback, and document the old binary's layout limits.

## Acceptance and delivery

| ID | Evidence |
| --- | --- |
| TL-01 | Core: promote and demote eligible capture/annotation commands, reorder primary items, corresponding classified children and group triggers; one item per surface, deterministic cross-level insertion, Reset and Cancel. |
| TL-02 | Core: fixtures for no configuration, Alpha-only, PRE-only, both and versioned data, including malformed/duplicate/retired IDs; assert precedence, idempotence, no persistence on read/Cancel, explicit Save round-trip and unrelated preference retention. |
| TL-03 | Windows WPF: settings entry and edit/preview in English and Simplified Chinese; verify direct and classified dispatch, automated keyboard navigation and focus restoration on supported capture/inline/pin/editor surfaces; no execution from preview. |
| TL-04 | Windows WPF: 290 and 900 DIP, primary ordering and compact rescue; check accessible names, no duplicate or lost commands, no loss of required output, and unchanged icon-only / high-contrast semantics. |
| TL-05 | Windows WPF: keep the magnifier's own anchored settings, one-level Esc and the injected repeated-key focus/capture model, and the annotation draft redo regression. Compare selection and result pixels and existing consent prompts before/after reordering. |
| TL-06 | Windows 11 desktop: install in place from an Alpha profile using synthetic captures, set reorder and promotion, verify after relaunch and on two scales/displays, test the unchanged first displayed snapshot and inclusion of the main window when starting capture from it, and exercise Cancel/Reset/rollback on isolated settings. Hold Esc inside the magnifier submenu: only one level closes and focus returns to its parent; release and re-press to close the root while retaining the selection, then release and press again to cancel capture. Record tested SHA, Windows build and observed results separately from hosted coverage. |

Split implementation into model/migration tests, settings/projection work, and integrated Windows desktop verification. Each batch gets an atomic commit, exact source review and affected tests. Cross-build does not prove WPF behavior; hosted Windows does not prove interactive Windows 11 acceptance. Staged artifact, main integration, CI changes and publication are separate decisions; do not trigger them from this spec.

## Implementation handoff

Base `6ece788`, spec `d29b574`, Linux worktrees under /workspace. Scope is Windows only. No packaging or CI changes.

| Owner and worktree | Dependency and files | Evidence |
| --- | --- | --- |
| Magician · magician | TL-01 registry and layout in Core/Toolbar*, matching unit tests | Core suite |
| Emperor · Pinora | TL-02 after IDs, CapturePreferences and CaptureToolbarMigration, fixtures, shared ToolbarLabels, integration and docs | Core suite and [migration matrix](../../docs/migration/windows-local.md) |
| Chariot-1 · chariot_1 | TL-03 after projection contract, PreferencesWindow* and ToolbarSettingsTests | WPF pending |
| Chariot-2 · chariot_2 | TL-03–05 after projection contract, OverlayWindow* and CaptureToolbarTests | WPF pending |
| Chariot-3 · chariot_3 | TL-03–05 after projection contract, EditorWindow*, InlineAnnotation, PinEditing, AnnotationToolbarTests | WPF pending |
| Justice · read-only Pinora | Acceptance criteria from PR, independent integrated patch and persistence review | Record exact tree in delivery report |

The lead integrates file patches on feat/two-level-toolbar. TL-06 requires separate Windows 11 device evidence. No Linux check establishes desktop behavior.
