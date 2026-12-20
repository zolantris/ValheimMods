## Updated Implementation Plan

### Phase 1 — Remove v3 Hull Support
1. **`ShipHullPrefabRegistry.cs`**
   - Split the iron porthole window registrations (`RegisterWindowWallPorthole*`, `RegisterWindowFloorPorthole*`) out of `RegisterV3Prefabs` into a dedicated `RegisterWindowPortholePrefabs()` method so windows remain intact.
   - Remove v3 hull registrations (`Hull_Slab_*`, `Hull_Wall_*`) and the dead `RegisterDeprecatedHulls` (`Ship_Hull_Center_*`, v3 `Hull_Rib_*`).
2. **`PrefabConfig.cs`**
   - Update `VehicleShipInitPiece` so all hull options target v4 prefabs:
     - `HullFloor4X4Wood` (**default** — 2 × `ValheimVehicles_hull_floor_4x4_wood`)
     - `HullFloor4X4Iron` (2 × `ValheimVehicles_hull_floor_4x4_iron`)
     - `HullFloor2X2Wood` / `HullFloor2X2Iron` (v4 `2x2` floors), `WoodFloor2X2` (`"wood_floor"`), `Nautilus`
   - Support per-vehicle or shared starter variant selection (`hull_floor_4x4_wood` vs `hull_floor_4x4_iron`) with safe fallback if an existing config still holds legacy `Hull4X8` / `HullFloor4X4` values.

### Phase 2 — Unified Starter-Piece Core & Dynamic Recipe Scaling
1. **New `VehicleStarterPieceCore` (`ValheimVehicles.Services`)**
   - Pure C# resolver mapping `(VehicleVariant, starterOption)` → starter piece spec (`PrefabName`, `HullMaterial`, `SizeVariant`, `LocalPositions`, `Count`):
     - **Water & Land (default)**: 2 × `ValheimVehicles_hull_floor_4x4_wood` at fixed local offsets `(2, 0, -4)` and `(2, 0, 0)` (matching the v4 corner pivot for a centered `4m × 8m` deck; swapping to iron switches to 2 × `ValheimVehicles_hull_floor_4x4_iron`).
     - **Rail (default)**: 2 × `ValheimVehicles_hull_floor_4x4_iron` at `(2, 0, -4)` and `(2, 0, 0)` (stationary real pieces that do not move as the vehicle grows; swapping to wood switches to 2 × `ValheimVehicles_hull_floor_4x4_wood`).
   - Pure C# recipe builder `BuildVehicleRequirements(...)`:
     - Computes `Count ×` the selected starter prefab's hull requirements directly from `PrefabRecipeConfig.GetHullMaterialRecipeConfig` (e.g., `2 ×` `hull_floor_4x4_wood` = `64 Wood` at default ratios; `2 ×` `hull_floor_4x4_iron` = `8 Iron, 8 Bronze, 32 YggdrasilWood, 32 BronzeNails` at default ratios), with `Recover = false` on the vehicle root so dismantling the spawned real pieces never duplicates materials.
     - Merges any vehicle-specific non-hull chassis items (e.g., LandVehicle `BlackMetal` + `Tar`, RailVehicle drive components) by summing duplicate item IDs deterministically.
   - Pure C# guard `ShouldInitStarterPieces(canInitHullPiece, hasValidNetView, isOwner, pieceCount, initState)`.
2. **Live Vehicle Recipe Sync (`VehiclePrefabs.cs`, `RailPrefabs.cs`, `PrefabRecipeConfig.cs`, `RailUIPanel.cs`)**
   - Register Water, Land, and Rail vehicle `PieceConfig.Requirements` using `VehicleStarterPieceCore.BuildVehicleRequirements(...)`.
   - Subscribe to `StartingPiece.SettingChanged` and hull material recipe/ratio `SettingChanged` events to update `Piece.m_resources` on the live vehicle prefabs immediately on config change or ServerSync (and keep `RailUIPanel.cs` using the same computed requirements).
3. **Unify `VehicleManager.InitStarterPiece`**
   - Remove the `IsRailVehicle` bypass so Water, Land, and Rail vehicles all use the exact same starter-piece creation flow.
   - Enforce `m_nview.IsOwner()` so remote peers and dedicated servers never spawn duplicate starter pieces before `ZdoKeyBaseVehicleInitState` replicates.
   - Preserve `CanInitHullPiece == false` for blueprint/fabrication/storage/recovery flows.
   - Log an error and fall back to `"wood_floor"` if a resolved prefab is ever missing instead of silently leaving the vehicle uninitialized.
4. **Fix `VehiclePiecesController.SetInitComplete`**
   - Call `OnBaseVehicleInitializationStateChange``(BaseVehicleInitState)` after setting `InitializationState.Complete` so `StartActivatePendingPieces()` → `IsInitialPieceActivationComplete = true` → `ForceRebuildBounds()` always completes even if `InitStarterPiece()` runs after `Start()`.

### Phase 3 — Visual-Only Rail Thrusters & Uniform RailVehicle Lifecycle
1. **`RailVehicleChassisController.cs`**
   - Remove `_platePool`, `_hoistedSnapPoints` / `RegenerateHoistedSnapPoints()`, `_chassisPiece`, `Hoverable`/`Interactable`, and `RailChassisInteractProxy`.
   - Keep only `_leftThrusterPool` and `_rightThrusterPool` expanding with convex hull bounds (`BaseControllerPieceBounds`) via `RailChassisLayoutCalculator.cs`.
   - Strip **all `Collider` components** in `SanitizeVisualOnlyInstance` (alongside `ZNetView`, `ZSyncTransform`, `WearNTear`, `Piece`, `Rigidbody`) and keep the thruster root outside `PiecesContainer` so thrusters are strictly visual-only and never affect building, collisions, or convex hulls.
   - Keep `ActiveInstances` and `TryGetThrusterBeamAnchors(...)` working for `RailVisualPolePool.cs` Eitr transfer beams.
2. **Remove RailVehicle 0-piece hacks**
   - Add `PrefabNames.RailVehicle` to `PrefabNames.IsVehicle`.
   - Remove the `RailChassisInteractProxy` branch from `WearNTear_Patch.cs`.
   - Remove `IsRailVehicle` 0-piece destruction overrides in `DestroyPiece`, `CanDestroyVehicle`, and `CanDestroy` so RailVehicle auto-destroys at 0 pieces like Land and Water vehicles.

### Phase 4 — Restore Dedicated Server Ownership Handling (`f95d4a6a` / `#373`)
1. Restore `VehicleServerOwnershipCore.cs` and `VehicleServerOwnershipCoreTests.cs` from commit `f95d4a6a`.
2. Re-apply dedicated-server kinematic/gravity locks, ZDO owner handoff, and null/0L guards in `VehicleMovementController.cs`, `VehicleZSyncTransform.cs`, and `ClaimOwnershipAllPieces`.

### Phase 5 — Offline NUnit Tests & Coverage Gate
1. Add `VehicleStarterPieceCoreTests.cs` covering all starter variants (`hull_floor_4x4_wood`, `hull_floor_4x4_iron`, `2x2` variants, `wood_floor`, `Nautilus`), 2× dynamic recipe cost scaling & chassis requirement merging, fallback behavior, and owner/init-state guards.
2. Update `RailChassisLayoutCalculatorTests.cs` and `RailSelfDestructPolicyTests.cs`, add `PrefabNames.IsVehicle` tests covering Water/Land/Rail, and verify `VehicleServerOwnershipCoreTests.cs`.
3. Run `.\mod.ps1 test -CoverageDetails` to verify **0 failures** and **≥95% line coverage** (90% minimum gate) on every changed `.cs` file.
