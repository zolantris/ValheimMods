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

- Lists should be searchable
- Datasets should sort by their critical keys
- Each row should contain critical keys and fit well and adjust based on the window size so content fits and is legible.