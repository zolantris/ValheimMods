# Vehicle GUI Overhaul — Specification & Implementation Plan

> **Source TODO**: [improve-vehicle-gui-todo.md](improve-vehicle-gui-todo.md)  
> **UI Standards**: `.agents/rules/ui-panels.md`  
> **Reference Implementation**: `src/ValheimVehicles/ValheimVehicles.UI/RailUIPanel.cs`

---

## 1. Goals & Non-Goals

### Goals
1. Replace the legacy `VehicleGui` dual-window / floating-toggle-button UI with a single, modern, tabbed uGUI panel (`VehicleUIPanel`) matching the visual language, responsiveness, and ergonomics of `RailUIPanel`.
2. Support clean, leak-free close and re-open from any entry point (`vehicle` console commands, `MechanismSwitch`, or keybind).
3. Provide clear admin-only gating with visual badges (`[Admin Only]` in red when disabled for non-admins; green and interactive for server admins).
4. Consolidate **Local Vehicle Settings**, **Vehicle Snapshots (Local / Public / Migrations)**, **Mod Info (Docs / Changelog / Additional Info)**, **Debugger**, and grouped **Commands** into a clean, uncluttered tabbed interface.
5. Enforce strict JSON schema validation, mod dependency guards, versioned snapshot migrations with **100% test coverage**, and a **CI schema-breakage gate** that blocks merges/releases if a breaking schema change lacks a version bump and migration.

### Non-Goals
- Rewriting underlying vehicle physics, ZDO sync, or `RailUIPanel` itself.
- Embedding video players or auto-playing media inside Unity uGUI.

---

## 2. Core UI Architecture & UX Standards

### 2.1 Visual & Interaction Design (Aligned with `RailUIPanel` & `.agents/rules/ui-panels.md`)
- **Canvas & Root**: Built on Jötunn's `GUIManager.CustomGUIFront` using uGUI (`RectTransform`, `VerticalLayoutGroup`, `HorizontalLayoutGroup`, `ScrollRect`), matching `RailUIPanel`'s dark slate palette, bordered cards, and readable typography (`fontSize >= 18`, `resizeTextMinSize >= 14`, interactive hitboxes `>= 38px` tall).
- **Navigation**: Mouse + controller/keyboard friendly (`EventSystem` focusables, `ESC` / `JoyButtonB` to close).
- **Bottom Status / Toast Bar**:
  - Every action/save displays feedback at the bottom of the panel.
  - Errors: `"Error: <clear reason>"` in red/coral.
  - Success/Saves: `"Saved"` (or concise action confirmation) in green; `#if DEBUG` appends updated field details.
- **Clean Lifecycle**:
  - Closing completely hides/cleans up transient UI state and releases input focus without destroying singleton event subscriptions.
  - Re-opening via `vehicle` commands or `MechanismSwitch` reliably rebuilds/refreshes the panel with current vehicle/world state.
- **Legacy Cleanup**:
  - Remove the old dedicated Vehicle Config panel (`configWindow`, `configToggleButtonWindow`) and legacy `commandsWindow` once migrated.

### 2.2 Tab Persistence & Entry-Point Routing
- **State Model (`VehicleGuiTabState` — pure C#)**:
  - Stores `LastActiveTab` (and per-tab `LastActiveSubTab`) in memory and optionally in `VehicleGuiMenuConfig`.
  - **Default Open**: Opening without a target tab restores `LastActiveTab`.
  - **Explicit Open**: Callers may pass a `VehicleGuiTab? targetTab` (e.g. `MechanismSwitch` -> `VehicleGuiTab.LocalSettings`; `vehicle debug` -> `VehicleGuiTab.Debugger`; `vehicle snapshots` -> `VehicleGuiTab.Snapshots`).
  - Transient sub-editors (e.g. confirmation dialogs, inline forms) are always cleared on open/close so stale state never leaks across interactions.

### 2.3 Admin Permission Gating
- Centralized helper `VehicleAdminGate.IsLocalPlayerAdmin()` wrapping `SynchronizationManager.Instance.PlayerIsAdmin` (with a seam interface `IAdminPermissionProvider` for unit tests).
- **Non-Admin View**:
  - Action button is `interactable = false` (greyed out).
  - Displays a red `[Admin Only]` badge/label next to the control.
- **Admin View**:
  - Action button is `interactable = true` (normal interactive style).
  - Displays a green `[Admin]` badge/label.

---

## 3. Tab Specifications

### Tab 1: Local Vehicle Settings (`VehicleGuiTab.LocalSettings`)
Replaces the legacy Vehicle Config panel.
- **Target Resolution**: Binds to the vehicle associated with the `MechanismSwitch` that opened the panel, or falls back to the nearest `VehicleManager` within range. Displays the active vehicle's name/ID and piece count in the header (or a clear empty state if no vehicle is nearby).
- **Settings**: Migrates all existing per-vehicle configuration options (toggles, numeric inputs, movement/physics offsets, variant/behavior settings) into clean labeled rows.
- **Feedback**: Applying/saving updates the vehicle immediately, reconciles with server ZDO/RPC state, and shows `"Saved"` (or `"Error: ..."` on failure) in the bottom toast bar.

---

### Tab 2: Vehicle Snapshots (`VehicleGuiTab.Snapshots`)
Migrates and expands `VehicleStorageController` save/spawn functionality into three sub-tabs.

#### 2A. Local Sub-Tab (`SnapshotsSubTab.Local`)
- **Top Action Bar**:
  - `Save Current Vehicle` button (saves nearest/bound vehicle with optional custom name).
  - Search input (filters by vehicle name, pack name, or origin).
  - Sort dropdown (`Date`, `Name`, `Version`, `Pack`) + Ascending/Descending toggle.
- **Snapshot List Rows**:
  - Displays: **Name**, **Piece Count**, **Origin** (`Local`, `GitHub:<owner>/<repo>`, `Thunderstore:<namespace>/<name>`), **Pack Name**, **Schema/Mod Version**, and **Saved Date**.
  - **Status Indicators**:
    - **Warning Icon (Yellow/Amber)**: Snapshot contains prefabs whose required mods are not currently loaded in BepInEx. Clicking/hovering expands the missing mod list (BepInEx `GUID` + `Name` + affected prefab count).
    - **Error Icon (Red)**: JSON failed to parse or failed schema validation. Spawn button is disabled; error details are shown inline/tooltip.
    - **Migration Badge (Blue/Cyan)**: Snapshot uses an older `SchemaVersion` than current; offers a quick link to the **Migrations** sub-tab.
  - **Row Actions**: `Spawn` (admin-gated if server policy requires), `Delete` (with confirmation), `Inspect`.

#### 2B. Public Sub-Tab (`SnapshotsSubTab.Public`)
- **Remote Sources**:
  - **Default Source**: Official `ValheimMods` GitHub repository (configurable branch/path), listing available vehicle snapshot JSON files via GitHub Contents/Trees API.
  - **Custom Sources**: User can add/remove remote pack sources:
    - GitHub (`owner/repo`, branch, optional subfolder).
    - Thunderstore package manifest / pack URL.
- **Download & Sanitization Pipeline**:
  1. Fetch remote JSON asynchronously (off main thread, marshaled back to Unity main thread for UI updates; enforces max payload size limit).
  2. Validate against the **Vehicle Snapshot JSON Schema** (`VehicleSnapshotValidator`). Reject invalid/unsafe payloads with a clear `"Error: ..."` toast.
  3. Extract/verify **Mod Dependencies** (BepInEx `GUID` + `Name` metadata per pack/piece).
  4. Save to local `SavedVehicles/` with embedded origin/pack metadata (`OriginType`, `OriginSource`, `PackName`).
  5. Immediately refresh the **Local** sub-tab so the downloaded vehicle is ready to spawn.

#### 2C. Migrations Sub-Tab (`SnapshotsSubTab.Migrations`)
- Lists all local snapshots whose `SchemaVersion < VehicleSnapshotSchema.CurrentVersion`, plus a summary of registered migration steps (`v1 -> v2`, etc.).
- **Actions**:
  - `Migrate` (per snapshot) and `Migrate All`.
  - Before writing a migrated file, writes a timestamped backup (`*.v<old>.bak`) so user builds are never lost.
  - Re-validates the migrated JSON against the current schema before committing.

#### 2D. JSON Schema, Validation & CI Breaking-Change Guard
- **Schema File**: `vehicle-snapshots/vehicle-snapshot.schema.json` (versioned via `SchemaVersion: string` SemVer `MAJOR.MINOR.PATCH`, starting at `"1.0.0"`, with legacy integer fallback on read).
- **Required Top-Level Metadata**:
  - `SchemaVersion` (string, SemVer `MAJOR.MINOR.PATCH`)
  - `ModVersion` (string)
  - `VehicleName` (string)
  - `Origin` (`Local` | `GitHub` | `Thunderstore`, optional `SourceUrl`, `PackName`)
  - `RequiredMods` (list of `{ Guid, Name, MinVersion }`)
  - `Settings` (`VehicleSettings`)
  - `Pieces` (list of `StoredPieceData`)
- **Sanitization Rules (`VehicleSnapshotValidator`)**:
  - Rejects `NaN` / `Infinity` in positions/rotations, out-of-bounds coordinates, empty/invalid prefab names, path traversal in names, and excessive piece counts beyond safety cap.
- **CI / Release Schema-Breakage Gate**:
  - A committed canonical schema contract test (`VehicleSnapshotSchemaContractTests`) reflects over `StoredVehicleData` (and nested DTOs) and compares its serialized field/type signature against a committed baseline (`vehicle-snapshot.schema.contract.json`).
  - If a PR/commit modifies, renames, or removes a serialized field in a breaking way **without** incrementing `VehicleSnapshotSchema.CurrentVersion` and registering a migration in `VehicleSnapshotMigrationRegistry`, `dotnet test` (and CI / release workflows) **fails immediately** with actionable instructions.

---

### Tab 3: Mod Info (`VehicleGuiTab.ModInfo`)
- **Header**: Displays current `ValheimRAFT` / `ValheimVehicles` version (`BuildInfo` / `ValheimVehiclesPlugin.Version`).
- **Sub-Tabs**:
  1. **Docs (`ModInfoSubTab.Docs`)**:
     - ScrollView rendering the ValheimRAFT `README.md` and supporting navigation to linked sub-READMEs (with a back button / breadcrumb).
     - **Pure-C# Markdown Parser (`MarkdownDocumentParser`)**: Parses headings (`#`–`###`), paragraphs, bullet/numbered lists, inline bold/italic/code, fenced code blocks, links, and images into a lightweight AST rendered by uGUI.
     - **Image Guard (<= 500 KB)**: Remote GitHub screenshots check `Content-Length` (and download byte cap) before decoding. Images `> 500 KB` are **not** embedded; instead, a placeholder link button (`Open image in browser`) is rendered.
     - **Video Guard**: YouTube / video links render strictly as clickable external link buttons (`Application.OpenURL`)—never embedded or autoplayed.
  2. **Changelog (`ModInfoSubTab.Changelog`)**:
     - Renders `CHANGELOG.md` using the same Markdown ScrollView.
  3. **Additional Info (`ModInfoSubTab.AdditionalInfo`)**:
     - Lists all detected and required ValheimRAFT / ValheimVehicles binaries/plugins (`BepInEx.Bootstrap.Chainloader.PluginInfos` + loaded assemblies) with their installed version vs expected/required version and status indicator (OK / Outdated / Missing).

---

### Tab 4: Debugger (`VehicleGuiTab.Debugger`)
Organized into clear collapsible/headed sections:
1. **Maintenance & Forced Commands** (admin-gated where applicable):
   - `Rebuild Vehicle`
   - `Recover Raft` / vehicle recovery helpers
2. **Physics Debugger**:
   - Toggle `vehicleDebugPhysicsSync`, collider/hull visualizers, and physics diagnostics.
3. **Destructive Actions** (highlighted with warning styling):
   - `Delete Vehicle` (requires confirmation).
   - `Delete All Sails on Vehicle` (**new feature**):
     - Removes all sail pieces/components belonging to the target vehicle.
     - Displays an explicit warning notice: *"Using the Sail Deletion Cube is much safer and less destructive."*
     - Requires confirmation before executing; reports count of deleted sails in the bottom toast bar.

---

### Tab 5: Commands (`VehicleGuiTab.Commands`) — *Less Critical*
- Groups remaining utility `vehicle` commands into logical categories (e.g., Movement/Positioning, Spawn/Repair) without creating a separate tab per command.
- Respects the same admin-gating badge rules.

---

## 4. Module & Testability Architecture

To satisfy the **90% minimum / 95%+ target** (and **100% on migrations & schema validation**) coverage policy under `dotnet test` without requiring a running Unity Player:

| Layer | Location | Unity Dependency | Target Coverage |
|---|---|---|---|
| **UI State & Routing** | `ValheimVehicles.UI/State/VehicleGuiState.cs` | Pure C# | 95–100% |
| **Admin Permission Seam** | `ValheimVehicles.UI/State/IAdminPermissionProvider.cs` | Pure C# + thin BepInEx/Jötunn adapter | 100% |
| **Snapshot Schema & Validator** | `ValheimVehicles.Serialization/Snapshots/VehicleSnapshotValidator.cs` | Pure C# | 100% |
| **Snapshot Migrations** | `ValheimVehicles.Serialization/Snapshots/Migrations/` | Pure C# | **100% (Mandatory)** |
| **Mod Dependency Checker** | `ValheimVehicles.Serialization/Snapshots/VehicleModDependencyChecker.cs` | Pure C# + thin Chainloader adapter | 95–100% |
| **Remote Pack Catalog** | `ValheimVehicles.Services/RemoteVehiclePackService.cs` | Pure C# (`HttpClient` seam) | 95%+ |
| **Markdown Parser & Media Guards** | `ValheimVehicles.Services/Markdown/MarkdownDocumentParser.cs` | Pure C# | 95–100% |
| **Sail Removal Service** | `ValheimVehicles.Services/VehicleSailRemovalService.cs` | Pure C# seam + Unity adapter | 95–100% |
| **uGUI View (`VehicleUIPanel`)** | `ValheimVehicles.UI/VehicleUIPanel.cs` | Unity uGUI (`[ExcludeFromCodeCoverage]`) | Manual/In-game |

---

## 5. Phased Implementation Plan

### Phase 1: Core Panel Shell, Lifecycle, Admin Gating & Local Settings
1. Implement `VehicleGuiState`, `VehicleGuiTab`, `IAdminPermissionProvider`, and unit tests.
2. Build `VehicleUIPanel` (modeled on `RailUIPanel`) with header, tab bar, ScrollRect body, and bottom toast bar.
3. Wire `vehicle` console commands and `MechanismSwitch` to open `VehicleUIPanel` with optional target tab.
4. Migrate Local Vehicle Settings into Tab 1 and remove the legacy Vehicle Config panel.
5. Run `.\mod.ps1 test -CoverageDetails` and verify >= 95% coverage on all new pure-C# files.

### Phase 2: Vehicle Snapshots — Schema, Migrations & CI Gate
1. Define `SchemaVersion`, `vehicle-snapshot.schema.json`, `VehicleSnapshotValidator`, and `VehicleModDependencyChecker`.
2. Implement `IVehicleSnapshotMigration`, `VehicleSnapshotMigrationRunner`, `VehicleSnapshotMigrationRegistry`, and backup-before-migrate logic.
3. Add `VehicleSnapshotSchemaContractTests` (CI breaking-change guard) and achieve **100% coverage** on all migration and validation classes.
4. Build the **Local** and **Migrations** sub-tabs in `VehicleUIPanel` (list, search, sort by Date/Name/Version/Pack, warning/error/migration badges).

### Phase 3: Vehicle Snapshots — Public Remote Packs
1. Implement `RemoteVehiclePackService` (GitHub branch/file listing + Thunderstore pack support) with size limits, sanitization, and origin tagging.
2. Build the **Public** sub-tab with source management and one-click download into Local storage.
3. Add unit tests with mocked HTTP responses for valid packs, malformed JSON, missing mods, and oversized payloads.

### Phase 4: Mod Info Tab (Markdown, Docs, Changelog, Binaries)
1. Implement `MarkdownDocumentParser` with 500 KB image size guard and non-embedded video link handling.
2. Implement `ModBinaryInfoService` to inspect detected vs required ValheimRAFT binaries/versions.
3. Build **Docs**, **Changelog**, and **Additional Info** sub-tabs in `VehicleUIPanel`.
4. Add unit tests for Markdown parsing, sub-README link resolution, image size guard, and binary version checks.

### Phase 5: Debugger Tab, Delete All Sails & Grouped Commands
1. Implement `VehicleSailRemovalService` (with unit tests) and wire it into the **Debugger** tab with confirmation and the Sail Deletion Cube warning notice.
2. Migrate Rebuild, Physics Debugger, and Delete Vehicle actions into **Debugger**.
3. Group remaining utility commands into the **Commands** tab and remove legacy `VehicleGui` windows.
4. Run full `.\mod.ps1 test -CoverageDetails` and verify zero failures and all coverage gates passing.
