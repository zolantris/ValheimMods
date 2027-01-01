# Boarding Ramp Extension Plan

## Goal

Extend `BoardingRampComponent` (`src/VehicleTools/`) to support:

1. **Swappable repeating segment prefabs** so players can change the ramp deck style/prefab that repeats.
2. **Per-segment build cost & full destruction refund** — basic ramp starts at **1 segment (distance 1)** with a configurable base cost; adding segments consumes recipe cost per repeated piece; destroying the ramp refunds `recipe cost × segment count`.
3. **Min / Max pitch angle locks** so extended ramps cannot pitch up or down past configured angle limits (preventing extended ramps from flipping upward).
4. **Extend-on-dock automation** — a simple per-ramp toggle that automatically extends on dock and retracts on undock, modeled after `VehicleDockSwivelTriggerService`.

---

## Current State Summary

| Area | File | Current Behavior |
|---|---|---|
| Runtime component | `src/VehicleTools/VehicleTools.Components/BoardingRampComponent.cs` | Single hardcoded `Ramp/Segment` child cloned `m_segments` times; ZDO keys `MB_m_state`, `MB_m_segments` (default `5`); no angle clamp; no dock trigger. |
| Pure math core | `src/VehicleTools/VehicleTools.Services/BoardingRampCore.cs` | State mapping, progress stepping, winch pitch, segment local position/scale. No angle clamp or refund math. |
| Prefab registry | `src/VehicleTools/VehicleTools.Prefabs/RampPrefabRegistry.cs` | Registers `MBBoardingRamp` and `MBBoardingRamp_Wide` with hardcoded `Requirements` (not yet in `PrefabRecipeConfig.DefaultRequirements`) and `m_segments = 5`. |
| Edit UI | `src/VehicleTools/VehicleTools.UI/EditRampComponent.cs` | Minimal `edit_ramp_panel` asset with only `SegmentsInput` (clamped `2..32`), `SaveButton`, `CancelButton`. |
| Dock trigger pattern | `src/VehicleCore/ValheimVehicles.Integrations/VehicleDockSwivelTriggerService.cs` | Already wired to `VehicleDockController.OnAnyDockStateChanged` and `VehicleDockRPC`; supports vehicle-mounted, parent-vehicle, and nearby station-side targets. |
| Translations | `src/VehicleTools/Assets/Translations/English/vehicletools.json` | Contains `mb_boarding_ramp*` and `mb_edit_ramp_panel_*` keys. |

---

## Architecture & Changes

### 1. Data Model & ZDO Persistence

Keep existing `MB_m_state` and `MB_m_segments` keys so existing saves remain compatible. Add new keys using the canonical `ValheimVehicles_` prefix (no `VV_` aliases):

| ZDO Key | Type | Default | Purpose |
|---|---|---|---|
| `MB_m_state` | `int` | `0` (`Closed`) | Existing ramp state (`Closed`/`Closing`/`Opening`/`Open`). |
| `MB_m_segments` | `int` | `1` (new ramps) | Number of repeated segments (clamped `1..32`). Existing placed ramps retain their saved value. |
| `ValheimVehicles_RampSegmentPrefab` | `string` | `""` (default wood floor) | Prefab name to repeat for each segment. |
| `ValheimVehicles_RampMinPitchAngle` | `float` | `-45f` | Lowest allowed elevation angle when extended (degrees, negative = angled down). |
| `ValheimVehicles_RampMaxPitchAngle` | `float` | `45f` | Highest allowed elevation angle when extended (degrees, positive = angled up). |
| `ValheimVehicles_RampExtendOnDock` | `bool` | `false` | Automatically extend when docked and retract when undocked. |

> **Wide ramp default**: Both `MBBoardingRamp` and `MBBoardingRamp_Wide` keep `m_segments = 1` by default on placement, and continue to respect their own `PrefabRecipeConfig` entry.

---

### 2. Swappable Repeating Segment Prefab

Add a pure catalog/resolver helper (`BoardingRampSegmentCatalog` in `src/VehicleTools/VehicleTools.Services/`):

- Defines an ordered allow-list of supported repeating ramp segment prefabs (e.g., default wood floor `wood_floor`, `wood_floor_1x1`, `stone_floor_2x2`, `wood_stair` / vehicle floor prefabs—final list confirmed before coding).
- Each entry stores:
  - `PrefabName` (`string`)
  - `LocalizationKey` / display fallback (`string`)
  - `SegmentLength` (`float`, default `2f`)
  - `SegmentHeight` (`float`, default `0.05f`)
  - `SegmentOverlap` (`float`, default `0.2f`)
- **Safe visual/collider cloning** in `BoardingRampComponent.RebuildSegmentTemplate()`:
  - When `SegmentPrefabName` changes (locally or via ZDO sync), build or swap a cached runtime template child under `Ramp/`.
  - Strip networked/destructive components (`ZNetView`, `ZSyncTransform`, `Piece`, `WearNTear`, `MonoBehaviour` scripts other than safe visual helpers) from the cloned prefab so repeated segments are pure lightweight child geometry + colliders that move with `m_ramp`.
  - Preserve the rope attach poles (`Pole1/RopeAttach`, `Pole2/RopeAttach`) on the segment anchor so the winch ropes stay connected regardless of deck prefab.
  - Fall back gracefully to the default wood floor mesh if a configured prefab name is missing or fails to load (logging a warning via `LoggerProvider`).
  - Destroy and recreate `m_segmentObjects` whenever `SegmentPrefabName` changes, then call `ForceRampUpdate()`.

---

### 3. Single-Source Recipe Config, Per-Segment Costs & Destruction Refund

#### 3a. Migrate to `PrefabRecipeConfig`
- Add `PrefabNames.BoardingRamp` and `PrefabNames.BoardingRampWide` to `PrefabRecipeConfig.DefaultRequirements` in `src/VehicleCore/ValheimVehicles.BepInExConfig/PrefabRecipeConfig.cs` (preserving existing defaults: `Wood 10, IronNails 4` and `Wood 20, IronNails 8` or tuned base cost for 1 segment).
- Update `src/VehicleTools/VehicleTools.Prefabs/RampPrefabRegistry.cs` to:
  - Set `boardingRamp.m_segments = 1`.
  - Read requirements from `PrefabRecipeConfig.GetRequirements(...)` and enabled state from `PrefabRecipeConfig.IsRecipeEnabled(...)`.
  - Subscribe to `PrefabRecipeConfig.OnRecipeEnabledChanged` for live runtime toggling (matching `LogisticsPrefabs`, `RailPrefabs`, and `CannonPrefabs`).

#### 3b. Pure Cost & Refund Helper (`BoardingRampCostCore`)
Add a pure C# helper in `src/VehicleTools/VehicleTools.Services/BoardingRampCore.cs` (or sibling `BoardingRampCostCore.cs`):

- `ComputeSegmentDeltaCost(baseRequirements, currentSegments, targetSegments)` → returns positive resource list required when `targetSegments > currentSegments`.
- `ComputeSegmentDeltaRefund(baseRequirements, currentSegments, targetSegments)` → returns resources to refund when `targetSegments < currentSegments` (respecting `Recover` flag).
- `ComputeTotalDestroyRefund(baseRequirements, segmentCount)` → returns `baseRequirement.Amount × Math.Max(1, segmentCount)` for every recoverable requirement.
- `TryConsumeFromPlayer(...)` / `DropItems(...)` injected via a thin adapter seam so all math and inventory edge cases are unit-testable without native Valheim ICalls.

#### 3c. Adding / Removing Segments
- When a player **increases** `m_segments` (via the Edit Ramp panel):
  - Check `Player.m_localPlayer.NoCostCheat()` (skip cost/consumption in creative/no-cost mode).
  - Otherwise require and consume `delta × baseRecipe` (or `delta × repeatUnitCost`—see Open Questions).
  - If missing materials, block the change and show `"Error: Missing resources (...)"` in the panel's bottom toast bar.
- When a player **decreases** `m_segments`:
  - Refund `(current - target) × unitCost` directly to the player's inventory (dropping overflow at the player's position).
- When `SegmentPrefabName` changes:
  - Optionally refund the old segment cost or keep it 1:1 if all allowed prefabs share the ramp's own recipe cost (see Open Questions).

#### 3d. Destruction / Deconstruction Refund
- Add a dedicated Harmony patch file in `src/VehicleTools/VehicleTools.Patches/BoardingRampDropResources_Patches.cs` (namespace `ValheimVehicles.Patches`).
- Patch `Piece.DropResources` (`Prefix`):
  - If `__instance.GetComponent<BoardingRampComponent>()` is null, return `true` (vanilla behavior).
  - If `m_segments <= 1`, return `true` (vanilla drops `1×` recipe).
  - Otherwise compute `totalRefund = baseRecipe × m_segments` (respecting `Recover` and Valheim's `m_noDrop` / `ZoneSystem` rules), spawn the multiplied item drops at the ramp position (chunked to each item's `m_maxStackSize` so huge stacks aren't dropped illegally), and return `false` to prevent double-dropping.
- Also guard against `WearNTear` / `VehicleScrapController` double-refunds (scrapping already checks `Piece.m_resources`; expose a small helper `GetEffectiveResourceRequirements()` on `BoardingRampComponent` so scrap previews/returns can reflect multiplied cost too).

---

### 4. Min / Max Pitch Angle Lock

#### 4a. Signed Angle Convention
In Unity's local X Euler rotation on `m_ramp`:
- Closed (straight up) = `-90°` X pitch.
- Flat horizontal = `0°` X pitch.
- Angled downward = `+X°` pitch.
- Angled upward = `-X°` pitch.

To avoid confusing players, expose **elevation degrees** in UI and ZDO where:
- **Positive (`+`)** = angled **up** (above horizontal)
- **Negative (`-`)** = angled **down** (below horizontal)
- Conversion: `unityPitchX = -elevationDegrees`, and `elevationDegrees = -NormalizeSignedDegrees(unityPitchX)`.

#### 4b. Clamping Logic in `BoardingRampCore`
Add pure static helpers:
- `NormalizeSignedDegrees(float degrees)` → wraps any angle to `(-180, 180]`, returning `0f` for `NaN`/`Infinity`.
- `NormalizeAngleBounds(float minElevation, float maxElevation)` → clamps both to `[-85f, 85f]` and ensures `min <= max`.
- `ClampOpenPitchDegrees(float desiredUnityPitchX, float minElevation, float maxElevation)`:
  - Convert `desiredUnityPitchX` to signed elevation (`-NormalizeSignedDegrees(desiredUnityPitchX)`).
  - Clamp elevation to `[minElevation, maxElevation]`.
  - Convert back to Unity pitch (`-clampedElevation`).
- Apply `ClampOpenPitchDegrees` inside `BoardingRampComponent.UpdateRamp()` **only** in the `Opening` / `Open` branch.
  - When `Closing` / `Closed`, closing still rotates smoothly to `ClosedPitchDegrees` (`-90°`).
  - Also clamp the `m_ramp.transform.localRotation` target so an extended ramp can never be pushed upward above `MaxPitchAngle` (or downward below `MinPitchAngle`) by terrain rays, waves, or vehicle tilt.

---

### 5. Extend-on-Dock Automation

Mirror the pattern of `src/VehicleCore/ValheimVehicles.Integrations/VehicleDockSwivelTriggerService.cs`, kept intentionally simple:

- **Per-ramp setting**: `public bool m_extendOnDock` (default `false`), persisted in ZDO key `ValheimVehicles_RampExtendOnDock`.
- **New service**: `src/VehicleTools/VehicleTools.Integrations/BoardingRampDockTriggerService.cs`
  - Subscribes to `VehicleDockController.OnAnyDockStateChanged` (registered in `VehicleTools` startup / unsubscribed on teardown).
  - Tracks active `BoardingRampComponent` instances in a static `HashSet<BoardingRampComponent>` (`OnEnable` / `OnDisable` registration—zero per-frame scanning or `FindObjectsOfType`).
  - Uses `VehicleDockSwivelTriggerService.EvaluatePhaseDockedCondition(controller.CurrentPhase)`:
    - `StationDockPhase.Docked` → `isDocked = true` → calls `ramp.SetState(Opening)` (no-op if already `Open`/`Opening`).
    - `StationDockPhase.Undocking` / `ExitingDock` / `Undocked` → `isDocked = false` → calls `ramp.SetState(Closing)` (no-op if already `Closed`/`Closing`).
    - Approach phases (`null`) → do nothing.
  - **Targets covered**:
    1. Ramps mounted on the docking/undocking vehicle (`MBParentId == vehiclePersistentId`).
    2. For vehicle-to-vehicle docking, ramps mounted on the parent vehicle.
    3. For Vehicle Station docking, world-placed ramps (`MBParentId == 0`) within `DockingConfig.DockRangeMeters` of the station (checking `VehicleStationDockRegistry.TryGetDockedVehicleAtStation` so undocking one of two vehicles doesn't prematurely retract a shared station ramp).
  - **Immediate reconciliation**: When a player enables `Extend on dock` and saves while the vehicle or nearby station is already docked, immediately extend the ramp.
  - **Manual override**: Players can still manually press `E` to extend/retract at any time; the next dock state transition will apply the dock state again.
  - **Server/owner authority**: State changes go through `SetState` (which invokes `RPC_SetState` if the caller isn't the ZDO owner).

---

### 6. Edit Ramp UI Panel (`EditRampComponent`)

Replace the minimal `edit_ramp_panel` asset wiring with a clean programmatic `GUIManager.CreateWoodpanel(...)` modal (matching `HarnessConfiguratorPanel.cs` and `.agents/rules/ui-panels.md`):

- **Controls**:
  1. **Segment Prefab Dropdown** (`fontSize >= 18`, option toggle height `>= 38px`) — lists allowed repeating deck prefabs.
  2. **Segments Count** (`1..32`) — numeric input with `-` / `+` buttons + **live cost/refund preview** (e.g., `Cost: 20 Wood, 8 Iron Nails` or `Refund: 10 Wood, 4 Iron Nails`).
  3. **Min Angle (°)** & **Max Angle (°)** inputs — elevation degrees (`+` = up, `-` = down, range `-85..85`).
  4. **Extend on Dock** toggle — `"Automatically extend when docked"`.
  5. **Save / Cancel** buttons.
  6. **Bottom Toast Status Bar** — `"Saved"` (green, with `#if DEBUG` field summary) or `"Error: <reason>"` (red) on invalid input / insufficient materials.
- **Behavior**:
  - Refresh immediately on open/save without closing dropdowns or breaking button clicks.
  - Reset transient fields on open for each ramp instance.
  - Close cleanly on `Escape` / `JoyButtonB` and always release `GUIManager.BlockInput(false)`.
- **Localization**:
  - Add new keys in `src/VehicleTools/Assets/Translations/English/vehicletools.json` and sync with `.\mod.ps1 translations --fix`.

---

### 7. Multiplayer & RPC Contract

- Extend `BoardingRampComponent` RPCs (keep existing `RPC_SetState` and `RPC_SetSegmentCount` intact):
  - `RPC_SetConfig(long sender, int segmentCount, string segmentPrefab, float minAngle, float maxAngle, bool extendOnDock)` — owner validates bounds/prefab allow-list, writes ZDO keys, triggers segment rebuild + immediate dock reconciliation if `extendOnDock` was enabled.
- Remote clients read all new ZDO keys in `Update()` only when changed (or via cached last-seen values) to avoid per-frame allocations and redundant mesh rebuilds.
- Keep `Update()` free of LINQ, closures, and `GetComponent` calls per repository GC rules.

---

### 8. Testing & Verification Plan

Per repository rules (`AGENTS.md`, `tests/test-coverage.json`), target **95–100% line coverage** (90% hard min) on all modified/new `.cs` files and pass `.\mod.ps1 test -CI`:

- **Unit tests (`BoardingRampCore` & `BoardingRampCostCore`)**:
  - Angle normalization (`NaN`, `Infinity`, wrap-around `270° → -90°`, `360° → 0°`).
  - `NormalizeAngleBounds` swapping when `min > max` and clamping to `[-85, 85]`.
  - `ClampOpenPitchDegrees` clamping upward & downward excursions while allowing closing to `-90°`.
  - Cost delta (increase), refund delta (decrease), `Recover = false` filtering, `segmentCount <= 0` clamping, destroy refund = `base × segments`.
- **NUnity component tests (`BoardingRampComponent`)**:
  - Default `m_segments = 1`, ZDO load/save round-trip for all new keys.
  - Segment prefab swap destroys old children, builds new ones, keeps rope anchors valid, falls back on unknown prefab.
  - `UpdateRamp` respects min/max angle locks when opening/open and still tilts to `-90°` when closing.
  - `ExtendOnDock` triggers `Opening` on dock and `Closing` on undock, plus immediate reconcile on save while docked.
- **Harmony patch tests (`BoardingRampDropResources_Patches`)**:
  - Verifies `m_segments == 1` delegates to vanilla drop.
  - Verifies `m_segments > 1` drops `base × m_segments` split across max stack sizes and suppresses vanilla double-drop.
- **Dock trigger service tests (`BoardingRampDockTriggerService`)**:
  - Vehicle-mounted ramp, vehicle-to-vehicle parent ramp, station-side world ramp within/outside `DockRangeMeters`, multi-vehicle station occupancy (stays extended until last vehicle undocks), approach phases ignored.
- **Translations**:
  - Run `.\mod.ps1 translations --fix` after adding English keys.
- **Final gate**:
  - Run `.\mod.ps1 test -CI` (both `Debug` and `Release`).

---

## Open Questions Before Implementation

1. **Cost formula for adding segments**: Should each additional segment cost the **full ramp recipe** (`Wood 10, IronNails 4` per segment, matching the `destroy refund = recipe × segments` rule cleanly), or a separate per-segment recipe?
2. **Allowed repeating prefabs**: Which prefabs should be in the dropdown initially (e.g., `wood_floor`, `wood_floor_1x1`, `stone_floor_2x2`, `wood_stair`, or ValheimVehicles hull/floor prefabs)?
3. **Default min/max angle lock**: Are `-45°` (down) and `+45°` (up) good defaults, or should `max` default closer to `0°` / `+15°` so newly placed ramps don't pitch steeply upward?
4. **Wide ramp cost**: Should `MBBoardingRamp_Wide` use its own `PrefabRecipeConfig` entry (`Wood 20, IronNails 8` × `m_segments`)?
