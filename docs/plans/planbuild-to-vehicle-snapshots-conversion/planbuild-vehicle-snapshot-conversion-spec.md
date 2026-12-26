# PlanBuild Blueprint to Vehicle Snapshot Conversion Tool — Technical Specification & Implementation Plan

## Goal

Build a **PlanBuild-to-Vehicle-Snapshot Conversion Tool** in `VehicleCore` that parses **PlanBuild JSON snapshots**, native **`.blueprint`** files, and legacy **`.vbuild`** files and converts them into validated **v2.0.0 ValheimVehicles Snapshots** (`SavedVehicles/*.json`) usable on **any vehicle type** (`Water`, `Land`, `Air`, `Rail`, `Sub`) via the existing **Snapshots → Migrations** workflow, **Vehicle Station Builder**, and **console commands**.

Core invariants:
- **Zero Hard Dependency on PlanBuild**: Conversion runs entirely in pure C# inside `VehicleCore` without requiring `PlanBuild.dll` to be installed at runtime.
- **Universal PlanBuild Input Support**: Auto-detects and parses:
  1. **PlanBuild JSON snapshots** (community/exported JSON blueprints using `pieces` / `Pieces` / `PieceEntries`, nested `position`/`rotation` or flat `posX..Z`/`rotX..W`, and quaternion or Euler rotation representations).
  2. **Native PlanBuild `.blueprint`** files (`#Name`, `#Creator`, `#Description`, `#Category`, `#SnapPoints`, `#Terrain`, `#Pieces` semicolon-delimited rows).
  3. **Legacy `.vbuild` (BuildShare / PlanBuild)** files (space-delimited rows).
- **Direct Vehicle Placement Without Workarounds**: Lets players choose the target **`VehicleVariant`** (`Water`, `Land`, `Air`, `Rail`) and **Origin Alignment** (`BottomCenter` default, `BoundingBoxCenter`, `FirstSnapPoint`, or `Raw`) while automatically stripping conflicting vehicle root prefabs (`MBRaft`, `ValheimVehicles_*Vehicle*`, `Raft`, `Karve`, `VikingShip`) so converted blueprints spawn and fabricate cleanly on any vehicle chassis.
- **Canonical v2.0.0 Snapshot Output**: Emits JSON that passes `VehicleSnapshotValidator.ValidateJson(...)` with zero migration warnings and is immediately loadable by `VehicleSnapshotCatalogFilter`, `VehicleStorageController.SpawnVehicleFromData(...)`, and `VehicleFabricationController` (Vehicle Station Builder).
- **Non-Destructive & Auditable**: Never modifies or deletes original PlanBuild files; writes new `.json` files into `SavedVehicles/` with collision-safe naming and produces a detailed `PlanBuildConversionReport` (converted count, stripped/skipped pieces, warnings, computed bounds, applied offset).

> **Source Plan**: [planbuild-vehicle-snapshot-add-conversion-tool.md](./planbuild-vehicle-snapshot-add-conversion-tool.md)

---

## Architecture Overview

All format detection, parsers (`.json`, `.blueprint`, `.vbuild`), coordinate normalization, quaternion sanitization, prefab filtering/remapping, and v2.0.0 snapshot emission live in pure C# under `src/VehicleCore/ValheimVehicles.Serialization/Snapshots/PlanBuild/` (zero Unity runtime or `PlanBuild.dll` dependencies, 100% deterministic and NUnit-testable).

In-game discovery, UI controls, Vehicle Station Builder integration, and console commands wrap this core in thin `VehicleCore` / `VehicleTools` adapters.

```mermaid
flowchart LR
    subgraph Inputs["PlanBuild Source Files"]
        PBJson["PlanBuild JSON\n(*.json)"]
        PBBlue["Native PlanBuild\n(*.blueprint)"]
        PBVBuild["Legacy BuildShare\n(*.vbuild)"]
    end

    subgraph Core["Pure C# Conversion Engine (VehicleCore / Serialization/Snapshots/PlanBuild)"]
        Detect["PlanBuildFormatDetector\n(Auto-Detect + Reject Existing VehicleSnapshots)"]
        JsonParser["PlanBuildJsonParser"]
        TextParser["PlanBuildTextBlueprintParser\n(.blueprint & .vbuild)"]
        Normalize["PlanBuildCoordinateNormalizer\n(Origin Alignment + Quaternion Sanitization)"]
        Filter["PlanBuildPieceFilterAndRemapper\n(Strip Vehicle Roots / Plan Prefixes)"]
        Converter["PlanBuildSnapshotConverter\n(Orchestrator + ConversionReport)"]
    end

    subgraph Output["ValheimVehicles Snapshot Pipeline"]
        Validator["VehicleSnapshotValidator\n(v2.0.0 Validation)"]
        SavedDir["SavedVehicles/*.json\n(StoredVehicleData + v2 Metadata)"]
        Catalog["VehicleSnapshotCatalogFilter"]
        Storage["VehicleStorageController\n(Spawn as Water/Land/Air/Rail)"]
        Fab["VehicleFabricationController\n(Station Builder Pin & Fabricate)"]
    end

    subgraph EntryPoints["User Entry Points"]
        PanelUI["VehicleUIPanel\n(Snapshots → Migrations Tab)"]
        StationUI["VehicleStationBuilderTabView\n(Builder → Migrations Tab)"]
        Cmd["VehicleCommands\n(vehicle convert-planbuild)"]
        Discovery["PlanBuildBlueprintDiscovery\n(PlanBuild/blueprints + PlanBuildImport)"]
    end

    PBJson --> Detect
    PBBlue --> Detect
    PBVBuild --> Detect
    Detect --> JsonParser
    Detect --> TextParser
    JsonParser --> Filter
    TextParser --> Filter
    Filter --> Normalize
    Normalize --> Converter
    Converter --> Validator
    Validator --> SavedDir
    SavedDir --> Catalog
    Catalog --> Storage
    Catalog --> Fab

    Discovery --> PanelUI
    Discovery --> StationUI
    PanelUI --> Converter
    StationUI --> Converter
    Cmd --> Converter
```

### Key Design Decisions

1. **Dual-Compatible v2.0.0 Output Without Breaking `VehicleSnapshotSchema`**:
   - In `VehicleCore`, `VehicleStorageController.StoredVehicleData` and `VehicleFabricationController` read `Settings.vehicleVariant` and `Pieces[].Position` (`{x,y,z}`) / `Pieces[].Rotation` (`{x,y,z,w}`), while `VehicleSnapshotValidator` and `VehicleSnapshotCatalogFilter` read `$schema`, `SchemaVersion` (`"2.0.0"`), `ModVersion`, `VehicleName`, `CreatedAtUtc`, `Origin`, and `RequiredMods`.
   - Matching `RemoteVehiclePackService.DownloadAndSanitizeAsync(...)`, the converter emits a **single v2.0.0 JSON document** containing both the `StoredVehicleData` fields (`Settings`, `Pieces` with `Position`/`Rotation`) and the canonical v2.0.0 metadata (`$schema`, `SchemaVersion: "2.0.0"`, `VehicleName`, `CreatedAtUtc`, `Origin`, `RequiredMods`).
   - This requires **zero breaking changes** to `VehicleSnapshotDocument` or `VehicleSnapshotSchema.CurrentVersion` (`2.0.0`), preserving `VehicleSnapshotTests.SchemaContractGuard` untouched.

2. **Separate PlanBuild Conversion From Schema Version Migrations (`V1ToV2SnapshotMigration`)**:
   - `VehicleSnapshotMigrationRunner` upgrades existing ValheimVehicles snapshots (`v1.0.0 → v2.0.0`) in-place with `.bak` backups.
   - PlanBuild files are **foreign source assets** (often living in `BepInEx/config/PlanBuild/blueprints/`), not in-place schema upgrades. Keeping `PlanBuildSnapshotConverter` as a dedicated converter surfaced inside the **Migrations** UI tab ensures PlanBuild files are never mutated or overwritten in-place, while giving players one intuitive place ("Migrations & Imports") to convert legacy/external blueprints.

3. **Pure C# Parser Without `PlanBuild.dll` Runtime Coupling**:
   - Although `libs/PlanBuild.dll` exists for optional `PlanBuild_Patch` Harmony compatibility, players migrating away from PlanBuild (or importing blueprints downloaded from Valheimians / Nexus / Discord) often do **not** have PlanBuild installed.
   - Implementing `.blueprint`, `.vbuild`, and PlanBuild `.json` parsing directly in `VehicleCore` guarantees conversion works identically on vanilla + ValheimRAFT setups, dedicated servers, and headless unit tests.

4. **Origin Normalization Solves the "Raft/LandVehicle Placement Workaround" Problem**:
   - PlanBuild captures coordinates relative to either the terrain capture center, an arbitrary snap point, or a world-grounded piece. Placing that directly on a vehicle root often spawns the hull submerged underwater, floating 10m in the air, or shifted off the vehicle's center of mass.
   - Defaulting to **`BottomCenter` origin normalization** centers the blueprint's horizontal bounding box (`(minX + maxX) / 2`, `(minZ + maxZ) / 2`) at `X = 0, Z = 0` and aligns `minY` to `Y = 0` (plus an optional user `YOffset`), producing a balanced, ready-to-sail/drive vehicle out of the box.

---

## Core Design

### 1. Supported Input Formats & Auto-Detection (`PlanBuildFormatDetector`)

`PlanBuildInputFormat`:
- `Unknown`
- `AlreadyVehicleSnapshot` (explicitly detected and skipped/rejected so existing `SavedVehicles/*.json` are never double-converted)
- `PlanBuildJson`
- `PlanBuildBlueprint` (`.blueprint`)
- `PlanBuildVBuild` (`.vbuild`)

#### Detection Rules
1. **Size & Empty Guard**: Reject empty input or payloads exceeding `VehicleSnapshotSchema.MaxJsonByteLength` (`10 MB`) before parsing.
2. **JSON Detection** (trimmed content starts with `{` or `[`):
   - Parse as `JToken` with `Newtonsoft.Json.Linq`.
   - **Existing ValheimVehicles Snapshot Guard**: If root is a `JObject` containing `SchemaVersion` (or `Settings.vehicleVariant`) AND `Pieces` entries using `PrefabName` with `PosX`/`Position`, classify as `AlreadyVehicleSnapshot` and return a clear message (*"File is already a ValheimVehicles snapshot; use Schema Migration instead."*).
   - **PlanBuild JSON Recognition**: Classify as `PlanBuildJson` if:
     - Root is a `JObject` containing a piece array under `pieces`, `Pieces`, `PieceEntries`, `pieceEntries`, `objects`, or `prefabs` (case-insensitive), **OR**
     - Root is a top-level `JArray` of piece objects containing prefab name + position fields.
3. **`.blueprint` Text Detection**:
   - Extension is `.blueprint`, **OR** content contains any PlanBuild section/header markers (`#Name:`, `#Creator:`, `#Category:`, `#Pieces`, `#SnapPoints`, `#Terrain`) or semicolon-delimited piece rows (`>= 8` `;`-separated tokens with numeric position/rotation columns).
4. **`.vbuild` Text Detection**:
   - Extension is `.vbuild`, **OR** non-empty/non-comment lines match space-delimited `name rotX rotY rotZ rotW posX posY posZ [extra...]` (`>= 8` whitespace-separated tokens where tokens 1–7 parse as invariant floats).

---

### 2. Parsing Specifications

#### A. PlanBuild JSON Parser (`PlanBuildJsonParser`)

Because PlanBuild JSON exports come from multiple tools (older PlanBuild JSON serializers, web blueprint editors, community JSON converters, and custom export scripts), the parser normalizes all common field conventions case-insensitively:

| Logical Field | Accepted JSON Property Names (Case-Insensitive) | Notes |
|---|---|---|
| Blueprint Name | `name`, `Name`, `blueprintName`, `VehicleName`, `title` | Falls back to filename without extension |
| Creator / Author | `creator`, `Creator`, `author`, `Author` | Mapped into `Origin.PackName` if category absent |
| Category | `category`, `Category` | Mapped into `Origin.PackName` |
| Description | `description`, `Description` | Recorded in conversion metadata/report |
| Center / Anchor Offset | `center`, `Center`, `origin`, `Origin` (`{x,y,z}`) | Subtracted if present and `OriginMode == Raw` |
| Pieces Array | `pieces`, `Pieces`, `PieceEntries`, `pieceEntries`, `objects`, `prefabs` | Also supports root-level `JArray` |
| Piece Prefab Name | `name`, `Name`, `prefab`, `Prefab`, `prefabName`, `PrefabName`, `id` | Trimmed; `(Clone)` suffix stripped automatically |
| Piece Position | Nested `position`/`Position`/`pos` (`{x,y,z}` or `[x,y,z]`) **OR** flat `posX`,`posY`,`posZ` (`x`,`y`,`z`) | Parsed with `CultureInfo.InvariantCulture` |
| Piece Rotation (Quaternion) | Nested `rotation`/`Rotation`/`rot` (`{x,y,z,w}` or `[x,y,z,w]`) **OR** flat `rotX`,`rotY`,`rotZ`,`rotW` | Normalized; `(0,0,0,0)` falls back to `(0,0,0,1)` |
| Piece Rotation (Euler Fallback) | Nested `eulerAngles`/`EulerAngles`/`rotationEuler` (`{x,y,z}`) **OR** `rotation` with only `{x,y,z}` (no `w`) | Converted via `Quaternion.Euler(x, y, z)` |
| Piece Scale (Optional) | `scale`/`Scale` (`{x,y,z}`) **OR** `scaleX`,`scaleY`,`scaleZ` | If non-unit (`|s - 1| > 0.01`), emit non-fatal warning |
| Piece Data / Info (Optional) | `data`, `additionalInfo`, `AdditionalInfo`, `info` | Preserved in report diagnostics (signs/portals/ZDO blobs noted as warning if present) |
| Snap Points (Optional) | `snapPoints`, `SnapPoints` (`[{x,y,z}]` or `[{posX,posY,posZ}]`) | Used when `OriginMode == FirstSnapPoint` |
| Terrain Mods (Optional) | `terrainMods`, `TerrainMods`, `terrain` | Counted and reported as ignored warning (vehicles do not carry terrain mods) |

#### B. Native `.blueprint` & `.vbuild` Parser (`PlanBuildTextBlueprintParser`)

Matches the exact field layout verified in `libs/PlanBuild.dll` (`PlanBuild.Blueprints.Blueprint`, `PieceEntry`, `SnapPointEntry`, `TerrainModEntry`):

1. **`.blueprint` Format**:
   - Header lines: `#Name:<val>`, `#Creator:<val>`, `#Description:<val>`, `#Category:<val>`
   - Section transitions: `#SnapPoints`, `#Terrain`, `#Pieces`
   - `#SnapPoints` rows: `posX;posY;posZ`
   - `#Terrain` rows: counted as ignored terrain modifications (emits a single summary warning)
   - `#Pieces` rows (semicolon-delimited, `CultureInfo.InvariantCulture`):
     ```text
     name;category;posX;posY;posZ;rotX;rotY;rotZ;rotW;additionalInfo;scaleX;scaleY;scaleZ
     ```
     - Tolerates older PlanBuild `.blueprint` variants with fewer columns (minimum 9 columns: `name;category;posX;posY;posZ;rotX;rotY;rotZ;rotW`; optional `additionalInfo`, `scaleX..Z`, trailing `data`/`chance`).
     - Handles decimal commas gracefully if invariant float parsing fails and no ambiguity exists, or reports malformed row with 1-based line number.
2. **`.vbuild` Format**:
   - Space-delimited rows (ignoring blank lines and `#` comments):
     ```text
     name rotX rotY rotZ rotW posX posY posZ [additionalInfo...]
     ```
   - Note the reversed order vs `.blueprint`: `.vbuild` places **rotation (`rotX..W`) BEFORE position (`posX..Z`)**!

---

### 3. Prefab Filtering, Normalization & Coordinate Math

#### A. Prefab Sanitization & Filtering (`PlanBuildPieceFilterAndRemapper`)
For every parsed `PlanBuildRawPiece`:
1. **Normalize Prefab Name**:
   - Trim whitespace; strip trailing `(Clone)` suffix if present.
   - If empty after trimming → skip and record in `SkippedPieces`.
2. **Strip PlanBuild Ghost Prefixes** (configurable, default `true`):
   - If a blueprint accidentally captured PlanBuild ghost pieces prefixed with `plan_` (only when the stripped name is non-empty and `StripPlanPrefixes` is enabled), normalize or warn clearly.
3. **Strip Conflicting Vehicle Root Prefabs** (configurable `StripVehicleRootPrefabs`, default `true`):
   - Strip known vehicle/ship root prefabs that must never be nested inside a vehicle snapshot:
     - `ValheimVehicles_WaterVehicleShip`, `ValheimVehicles_LandVehicle`, `ValheimVehicles_AirVehicle`, `ValheimVehicles_RailVehicle`, `ValheimVehicles_WaterVehicle`
     - Legacy/vanilla boat roots: `MBRaft`, `Raft`, `Karve`, `VikingShip`, `VikingShip_Ashlands`
   - Each stripped piece is logged in `ConversionReport.StrippedPieces` with reason `"VehicleRootPrefab"` so the user knows why the piece count decreased.
4. **Optional Legacy Prefab Alias Map**:
   - Support an injectable `IReadOnlyDictionary<string, string>? PrefabAliases` (defaulting to known safe legacy `ValheimRAFT` / `VV_` → `ValheimVehicles_` prefab renames where applicable).
5. **Optional Runtime Prefab Verification (`IPrefabExistenceChecker`)**:
   - Pure C# interface (`bool PrefabExists(string prefabName)`) backed at runtime by `PrefabManager.Instance` / `ZNetScene.instance` (and mockable in NUnit).
   - Missing prefabs are **kept** in the converted snapshot (so modded builds aren't silently destroyed), but collected into `ConversionReport.UnknownPrefabs` with a clear warning banner.

#### B. Coordinate Normalization (`PlanBuildCoordinateNormalizer`)

`PlanBuildOriginMode`:
- `BottomCenter` (**Default**):
  - Compute axis-aligned bounding box `[minX..maxX, minY..maxY, minZ..maxZ]` across all surviving pieces.
  - `offset = ((minX + maxX) * 0.5f, minY, (minZ + maxZ) * 0.5f)`
  - Subtract `offset`, then add user `VerticalOffset` (default `0f`).
  - Result: blueprint is horizontally centered on the vehicle root `(0, *, 0)` with its lowest piece resting at `Y = 0 + VerticalOffset`.
- `BoundingBoxCenter`:
  - `offset = ((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f)`
  - Useful for symmetrical airships or submarines.
- `FirstSnapPoint`:
  - Uses the first `#SnapPoints` / `snapPoints[0]` coordinate as `offset`; falls back to `BottomCenter` with a warning if no snap points exist.
- `Raw`:
  - Preserves original blueprint coordinates (`offset = Vector3.zero`, or subtracts JSON `center` if explicitly specified), plus `VerticalOffset`.

#### C. Rotation & Bounds Validation
- **Non-Finite Guard**: Any piece with `NaN` or `Infinity` in position or rotation is skipped with an error/warning entry (never crashes or emits invalid JSON).
- **Quaternion Normalization**:
  - Compute `magSq = x*x + y*y + z*z + w*w`.
  - If `magSq < 1e-8f` (degenerate/all-zero quaternion), replace with `Quaternion.identity` `(0, 0, 0, 1)` and increment `NormalizedRotationCount`.
  - Otherwise normalize `(x, y, z, w) / sqrt(magSq)`.
- **Safety Limits**:
  - Enforce `VehicleSnapshotSchema.MaxPieceCount` (`10,000`) and `VehicleSnapshotSchema.MaxCoordinateMagnitude` (`5,000f`). If a blueprint exceeds `MaxPieceCount`, fail cleanly with an explicit error rather than truncating silently.

---

### 4. Canonical v2.0.0 Output Contract

Converted snapshots are written to `SavedVehicles/<SanitizedName>.json` with collision-safe naming (`<Name>.json`, or `<Name>_1.json`, `<Name>_2.json` unless `OverwriteExisting = true`):

```json
{
  "$schema": "https://raw.githubusercontent.com/zolantris/ValheimMods/main/vehicle-snapshots/vehicle-snapshot.schema.json",
  "SchemaVersion": "2.0.0",
  "ModVersion": "5.x.x",
  "VehicleName": "Viking_Galleon",
  "CreatedAtUtc": "2026-12-26T14:30:00.0000000Z",
  "Origin": {
    "Type": 0,
    "Source": "PlanBuild:Blueprint",
    "PackName": "Ships"
  },
  "RequiredMods": [],
  "Settings": {
    "vehicleVariant": "Water"
  },
  "Pieces": [
    {
      "Position": { "x": 0.0, "y": 0.0, "z": 0.0 },
      "Rotation": { "x": 0.0, "y": 0.0, "z": 0.0, "w": 1.0 },
      "PrefabName": "wood_floor",
      "PrefabId": 0
    }
  ]
}
```

Post-emit verification:
- Every converted JSON string is immediately passed through `VehicleSnapshotValidator.ValidateJson(json, vehicleName)` before writing to disk.
- If validation fails for any reason, no file is written and `PlanBuildConversionResult.Success == false` with full error details.

---

### 5. Discovery, UI Integration & Console Commands

#### A. Blueprint Source Discovery (`PlanBuildBlueprintDiscovery`)
Scans the following directories (deduplicated by canonical path, ignoring already-valid `ValheimVehicles` snapshots):
1. **PlanBuild Default Blueprints Folder**: `<BepInEx.Paths.ConfigPath>/PlanBuild/blueprints` (recursive — PlanBuild organizes blueprints in category subfolders).
2. **ValheimVehicles PlanBuild Import Folder**: `<SavedVehiclesFolderPath>/PlanBuildImport` (auto-created on first open so users without PlanBuild can drop `.json`, `.blueprint`, or `.vbuild` files straight into one easy folder).
3. **Optional Custom Directory**: User-entered path in the UI or `--dir` in console commands.

Each discovered entry (`PlanBuildCatalogEntry`) exposes:
- `FilePath`, `DisplayName`, `DetectedFormat` (`JSON`, `Blueprint`, `VBuild`), `Category`, `Creator`, `EstimatedPieceCount`, `LastModifiedUtc`, `AlreadyConvertedOutputPath` (if a matching snapshot already exists in `SavedVehicles/`), `HasParseError`, `ParseErrorMessage`.

#### B. `VehicleUIPanel` → `Snapshots` → `Migrations` Sub-Tab
Extend `RenderMigrationSnapshots` in `src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs`:
1. **Section 1 — Schema Migrations (Existing)**: Upgrades legacy `v1.0.0` snapshots to `v2.0.0` (unchanged behavior).
2. **Section 2 — PlanBuild Blueprint Converter (New)**:
   - **Options Row**:
     - Target Vehicle Type selector: `Water` (default), `Land`, `Air`, `Rail`
     - Origin Alignment selector: `Bottom Center` (default), `Bounding Box Center`, `First Snap Point`, `Raw`
     - Toggle: `Strip Vehicle Roots` (default `ON`)
   - **Actions Row**:
     - `Open Import Folder` (opens `SavedVehicles/PlanBuildImport` in OS file explorer)
     - `Refresh`
     - `Convert All (<N>)` (batch converts all valid discovered PlanBuild files)
   - **List View** (reusing `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore`):
     - Search input + explicit `ASC`/`DESC` sort toggle (`Name`, `Date`, `Format`).
     - Each row displays: `<Name> | <Format> | <N> pcs | <Category>` (with warning badge if parse error or already converted) and a right-aligned primary **`Convert`** button.
   - **Conversion Feedback**:
     - Updates status bar (`Converted '<Name>' (N pieces) -> SavedVehicles/<Name>.json`) and displays any non-fatal warnings (e.g., stripped roots, ignored terrain mods, unknown prefabs).
     - Automatically refreshes the Local Snapshots catalog so the converted vehicle is immediately ready to **Spawn** or **Fabricate**.

#### C. `VehicleStationBuilderTabView` → `Migrations` Sub-Tab
Extend the `Migrations` category inside `src/VehicleTools/VehicleTools.UI/VehicleStationBuilderTabView.cs`:
- Show discovered PlanBuild files alongside legacy v1 snapshots, with a **`Convert & Pin`** action (converts into `SavedVehicles/` and immediately pins the new v2.0.0 snapshot to the Vehicle Station's fabrication hologram!).

#### D. In-Game Console Command (`VehicleCommands`)
Add `convert-planbuild` to `src/VehicleCore/ValheimVehicles.ConsoleCommands/VehicleCommands.cs`:
- `vehicle convert-planbuild <file-path-or-name> [--variant water|land|air|rail] [--origin bottom|center|snap|raw] [--y-offset <float>] [--keep-roots] [--overwrite] [--out <name>]`
- `vehicle convert-planbuild --all [--dir <folder>] [--variant water|land|air|rail] [--origin bottom|center|snap|raw] [--overwrite]`
- Prints a concise summary to the Valheim console (`Converted 142 pieces (stripped 1 root, ignored 2 terrain mods) -> SavedVehicles/MyShip.json`).

#### E. Localization (`ModTranslations`)
- Add all new user-facing UI labels, dropdown values, tooltips, and status/error messages to `ModTranslations.Shared.cs`, `ModTranslations.Integration.cs`, and **only** the English source JSON (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json`).
- Sync non-English translations separately via `.\mod.ps1 translations --fix` after implementation.

---

## Phased Implementation Plan

### Phase 1 — Pure C# PlanBuild Conversion Engine (`VehicleCore`)
Create new files under `src/VehicleCore/ValheimVehicles.Serialization/Snapshots/PlanBuild/`:
1. `PlanBuildConversionModels.cs`
   - `PlanBuildInputFormat`, `PlanBuildOriginMode`, `PlanBuildConversionOptions`
   - `PlanBuildRawPiece`, `PlanBuildParsedBlueprint`
   - `PlanBuildSkippedPiece`, `PlanBuildConversionReport`, `PlanBuildConversionResult`
   - `IPrefabExistenceChecker`
2. `PlanBuildFormatDetector.cs`
   - Auto-detection for `PlanBuildJson`, `PlanBuildBlueprint`, `PlanBuildVBuild`, `AlreadyVehicleSnapshot`, and `Unknown`.
3. `PlanBuildJsonParser.cs`
   - Flexible `JToken`-based parser supporting camelCase/PascalCase, nested/flat positions & rotations, Euler fallback, snap points, terrain mods, and metadata.
4. `PlanBuildTextBlueprintParser.cs`
   - Parser for native PlanBuild `.blueprint` and legacy `.vbuild` formats matching `PlanBuild.Blueprints.Blueprint` / `PieceEntry` conventions.
5. `PlanBuildPieceFilterAndRemapper.cs`
   - Prefab name normalization (`(Clone)` stripping), vehicle root stripping, optional `plan_` handling, legacy alias remapping, and unknown-prefab diagnostics.
6. `PlanBuildCoordinateNormalizer.cs`
   - `BottomCenter`, `BoundingBoxCenter`, `FirstSnapPoint`, and `Raw` origin normalization, vertical offset, quaternion normalization/identity fallback, and bounds/finite checks.
7. `PlanBuildSnapshotConverter.cs`
   - End-to-end orchestration (`ConvertContent(...)`, `ConvertFile(...)`, `ConvertFileToSavedVehicles(...)`, `ConvertDirectory(...)`), v2.0.0 JSON serialization, and `VehicleSnapshotValidator` post-check.

### Phase 2 — Blueprint Discovery & Runtime Prefab Checker (`VehicleCore`)
1. `src/VehicleCore/ValheimVehicles.Serialization/Snapshots/PlanBuild/PlanBuildBlueprintDiscovery.cs`
   - Scans `PlanBuild/blueprints` + `SavedVehicles/PlanBuildImport` + optional custom directories.
   - Builds `PlanBuildCatalogEntry` list with format detection, piece count preview, and already-converted detection.
2. `src/VehicleCore/ValheimVehicles.Serialization/Snapshots/PlanBuild/RuntimePrefabExistenceChecker.cs`
   - Thin adapter over `PrefabManager.Instance` / `ZNetScene.instance` implementing `IPrefabExistenceChecker`.

### Phase 3 — UI Integration, Console Command & Localization
1. `src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs`
   - Add PlanBuild Blueprint Converter section to `RenderMigrationSnapshots(...)` using `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore`.
2. `src/VehicleTools/VehicleTools.UI/VehicleStationBuilderTabView.cs`
   - Surface PlanBuild conversion + `Convert & Pin` in the Station Builder `Migrations` sub-tab.
3. `src/VehicleCore/ValheimVehicles.ConsoleCommands/VehicleCommands.cs`
   - Add `convert-planbuild` command + argument parser helper (`PlanBuildCommandParser` in pure C# for full unit testability).
4. `ModTranslations` (`ModTranslations.Shared.cs`, `ModTranslations.Integration.cs`, `src/ValheimRAFT/Assets/Translations/English/valheimraft.json`)
   - Add localized keys for all new UI labels and status messages.

### Phase 4 — Optional Offline CLI Tool (Follow-Up)
- If offline batch conversion outside Valheim is desired, add a thin `.\mod.ps1 convert-planbuild` wrapper invoking a small `dotnet` / Node CLI reusing the exact same JSON schema contract, plus script tests under `scripts/tests/`.

---

## Verification & Testing Strategy

### 1. Automated NUnit / NUnity Tests (`tests/ValheimVehicles.Tests/PlanBuildSnapshotConverterTests.cs`)
Target **≥95% (ideal 100%) line coverage** across every new and modified `.cs` file:
- **Format Detection**:
  - Correctly distinguishes `PlanBuildJson` (object & root-array forms), `.blueprint`, `.vbuild`, `AlreadyVehicleSnapshot` (v1 and v2), empty/corrupt input, and oversized (`>10 MB`) payloads.
- **JSON Parser Variations**:
  - Nested `{ position: {x,y,z}, rotation: {x,y,z,w} }` (camelCase & PascalCase).
  - Flat `{ posX, posY, posZ, rotX, rotY, rotZ, rotW }` and `PieceEntries` arrays.
  - Euler-only rotations (`eulerAngles: {x,y,z}` and 3-component `rotation: {x,y,z}`) verified against `Quaternion.Euler(...)`.
  - `(Clone)` suffix stripping, non-unit scale warnings, terrain mod warnings, snap point extraction.
- **`.blueprint` & `.vbuild` Parsers**:
  - Full `.blueprint` with `#Name`, `#Creator`, `#Category`, `#SnapPoints`, `#Terrain`, `#Pieces` (9-column and 13-column rows).
  - `.vbuild` verifying `rotX..W` before `posX..Z` ordering and `#` comment skipping.
  - Malformed lines skipped cleanly with line-numbered warnings without aborting valid pieces.
- **Coordinate Normalization & Safety**:
  - `BottomCenter` centers XZ and shifts `minY` to `0 + VerticalOffset`.
  - `BoundingBoxCenter` centers XYZ.
  - `FirstSnapPoint` shifts relative to `snapPoints[0]` and falls back to `BottomCenter` when none exist.
  - `Raw` preserves coordinates.
  - Degenerate `(0,0,0,0)` quaternion replaced with `(0,0,0,1)`; unnormalized quaternion normalized to unit length.
  - `NaN`/`Infinity` pieces skipped; `>10,000` pieces rejected; `|coord| > 5000` rejected.
- **Prefab Filtering & Remapping**:
  - Strips `MBRaft`, `ValheimVehicles_WaterVehicleShip`, `ValheimVehicles_LandVehicle`, `Karve`, `VikingShip` when `StripVehicleRootPrefabs = true`; keeps them when `false`.
  - Applies custom `PrefabAliases` and reports unknown prefabs via mocked `IPrefabExistenceChecker`.
- **End-to-End Snapshot Compatibility**:
  - Converted JSON passes `VehicleSnapshotValidator.ValidateJson(...)` with `IsValid == true` and `NeedsMigration == false`.
  - Converted JSON deserializes cleanly into `VehicleStorageController.StoredVehicleData` with exact `Settings.vehicleVariant` and `Pieces` count/transforms.
  - Converted file loads into `VehicleSnapshotCatalogFilter.LoadEntries(...)` without parse errors.
  - Collision-safe file naming (`Ship.json`, `Ship_1.json`) and non-destruction of original PlanBuild source files.
- **Discovery & CLI Argument Parsing**:
  - `PlanBuildBlueprintDiscovery` scans nested temp directories, skips existing `VehicleSnapshot` JSONs, and flags already-converted outputs.
  - `PlanBuildCommandParser` validates all flags (`--variant`, `--origin`, `--y-offset`, `--keep-roots`, `--overwrite`, `--out`, `--all`, `--dir`) and error paths.

### 2. CI Gate
Run full CI-parity verification across both `Debug` and `Release`:
```powershell
.\mod.ps1 test -CI
```

### 3. Manual In-Game Verification
1. Drop a PlanBuild `.json`, `.blueprint`, and `.vbuild` into `BepInEx/config/zolantris-ValheimRAFT/SavedVehicles/PlanBuildImport/` (and/or `PlanBuild/blueprints/`).
2. Open **Vehicle Hammer GUI → Snapshots → Migrations**, select target vehicle type (`Water` / `Land` / `Air`), click **Convert**, and confirm the snapshot appears in **Snapshots → Local**.
3. Spawn the converted snapshot as both a **Water** vehicle and a **Land** vehicle and verify centered, level placement with zero PlanBuild workarounds.
4. Open a **Vehicle Station → Builder**, pin the converted snapshot, and confirm hologram preview + resource cost calculation + fabrication succeed cleanly.
