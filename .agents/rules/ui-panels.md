---
trigger: model_decision
description: Use when creating, editing, or reviewing in-game Unity/Jotunn UI panels, forms, dropdowns, or status/toast feedback.
---

# In-Game UI Panel Standards

All in-game GUI panels that allow saving, editing, or triggering actions must follow these UX and feedback standards:

## 1. Bottom Toast Feedback for All Actions
Every panel with editable fields or user actions must include a bottom status/toast bar:
- **Errors**: Always display `"Error: <clear reason>"` in an error accent color (e.g., red/coral) whenever validation, resource checks, RPC/server calls, or state updates fail. Never fail silently or leave the user guessing why an action did not apply.
- **Saves / Edits**: Always display `"Saved"` in a success accent color (e.g., green) when an edit or save succeeds.
  - In `#if DEBUG` builds, append the updated fields for quick diagnostics (e.g., `"Saved (route=Rail-1, poles=3, dir=BiDirectional)"`).
  - In Release (non-`DEBUG`) builds, keep it concise (`"Saved"`) and omit verbose debug field dumps by default.

## 2. Immediate UI Refresh & State Reset
- **Reflect changes immediately**: After a successful save/connect/remove action, refresh the panel immediately (including optimistic local state updates on clients while awaiting server RPC broadcast, reconciled when the server snapshot arrives).
- **Reset tab & sub-editor state on open/close**: Opening a panel (especially for a different entity/station/vehicle) must reset active tabs to the default tab and clear any transient sub-editor state so the user never lands on a stale sub-screen from a previous interaction.
- Ensure that UI does not cause responsive elements like Buttons / dropdowns to close when the element data changes. Otherwise buttons / dropdowns become unresponsive and lose clicks after a refresh goes through.

## 3. Readable & Easy-to-Click Controls
- **Dropdowns & lists**: Ensure dropdown buttons, option text (`fontSize >= 18`, `resizeTextMinSize >= 14`), and option `Toggle` hitboxes (`>= 38px` tall) are generously sized and vertically centered so users can click any option reliably without pixel-hunting.

## 4. List and Datasets

- All user-facing data lists (including station tabs such as Routes, Vehicles, Builder, and any station/route/vehicle picker lists) must use the same searchable, sortable list pattern unless the user explicitly requests a custom layout.
- Reuse `VehicleGuiListComponent` for Unity/Jotunn list rows and search/sort controls:
  - `CreateListControls(parent, state, sortLabel, searchPlaceholder, requestRebuild)` for the standard search bar + sort direction toggle above each list.
  - `CreateHorizontalRow(parent, height)` for consistent row layout.
  - `CreateSearchInput(parent, initialValue, onValueChanged, placeholder)` when a standalone search box is needed.
- Reuse `GuiListState` (defaulting to `sortAscending: true`) for transient search text and ascending/descending state, and call `state.Reset(sortAscending: true)` whenever opening a panel for a station/entity or closing the panel so stale filters do not leak across stations.
- Reuse `GuiListFilterCore` for search filtering and distance/name sorting. Do not copy independent list filtering/sorting algorithms into individual panels.
- Add a sort control above every dataset unless sorting is not meaningful. The control must show both field and direction, e.g. `Sort: Distance` with the `↑`/`↓` direction button.
- Default distance sorting must be closest first (`ASC`, `sortAscending: true`), not farthest first, with deterministic tie-breaking (e.g. name then ID).
- Search name and type/other critical labels, trim whitespace, and sort by the most meaningful critical key.
- Put the primary row action on the right (`Save Snapshot`, `Scrap Vehicle`, `Spawn`, `Delete`, etc.).
- Highlight the selected row with a clear `[SELECTED]` indicator and matching accent text. Reset selection/highlighting when the tab, station, or entity changes.
- Each row should contain critical keys, fit the available window, and remain legible and easy to click.
- Keep row and search behavior pure/testable where possible. Extract sorting/filtering to `GuiListFilterCore` or a named pure-C# list core and add NUnit tests for search, tie-breaking, and ASC/DESC behavior.

## 5. Localization (`ModTranslations`)
- **No hardcoded user-facing text**: All visible UI titles, section headers, labels, descriptions, button text, placeholders, toggle states, and status/toast messages must use `ModTranslations` (`ModTranslations.Shared.cs` + `ModTranslations.Integration.cs`) with safe fallbacks for uninitialized/headless contexts.
- **Keep changed English translations in sync**: Add or edit keys in the English source-of-truth file (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json`, or the corresponding mod's `Translations/English/*.json`). Because the standard audit only checks missing/extra/empty/token/order (not semantic drift when English text is renamed), run `.\mod.ps1 translations --changed --verify --fix-verify` after renaming/editing existing English keys (use `--changed-ref origin/main` for committed branch diffs), or update those specific changed keys directly across sibling language files if Ollama is unavailable. For newly added keys, sync with `.\mod.ps1 translations --fix`.