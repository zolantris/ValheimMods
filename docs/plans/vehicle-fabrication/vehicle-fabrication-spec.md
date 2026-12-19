# Vehicle Fabrication & Scrapping Implementation Plan

Integrate a server-authoritative **Vehicle Fabrication & Scrapping** system into the Rail Station UI (`RailUIPanel`) as a new **Builder** tab. Fabrication turns saved vehicle snapshots (`StoredVehicleData`) into a balanced, resource- and power-gated, animated construction workflow with holographic projection. Scrapping safely dismantles docked vehicles back into nearby containers without item loss or duplication exploits.

---

## Architecture Overview

```mermaid
flowchart LR
    UI["RailUIPanel (Builder Tab)"] -->|FabricationRPC| Server["Server FabricationManager"]
    Server -->|Lookup & Cache| Cache["FabricationBlueprintCache"]
    Server -->|Scan & Transfer| Inv["LogisticsZdoInventoryHelper + ValheimContainerTracker"]
    Server -->|Validate & Drain| Power["PowerSystemClusterManager / RailPowerAndFuelModel"]
    Server -->|Broadcast Plan & Progress| Clients["All Clients (UI + HologramProjector)"]
    Server -->|Phased Spawn / ZNetScene.Destroy| World["Vehicle Pieces & RopeAnchors"]
```

### Key Design Decisions
1. **Server is the Source of Truth**: Cost calculation, blueprint storage, resource/power consumption, fabrication state, and scrapping locks all execute on the server (`ZNet.instance.IsServer()`). Clients only send intent RPCs and render server-broadcast state.
2. **Pure C# Core for 95–100% Test Coverage**: All recipe aggregation, piece tier sorting, slot-capacity math, blueprint caching, payload compression, and state transitions live in pure C# classes under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/` (or `ValheimVehicles.Services/Fabrication/`) so they are fully unit-testable under `tests/ValheimVehicles.Tests/` without Unity native ICalls.
3. **Reuse Existing Infrastructure**:
   - **Serialization**: Build on `VehicleStorageController.StoredVehicleData` (which already preserves `SwivelConfigData`, `SailData`, and `RopeData`) with an adapter for `VehicleSnapshotDocument`.
   - **Inventory & Containers**: Reuse `LogisticsZdoInventoryHelper` (`TryTakeMatchingItems`, `TryAddItems`, zero-loss rollback) and `ValheimContainerTracker`.
   - **Power**: Reuse `RailStationComponent.FindNearbyPowerNetworkId()`, `PowerSystemClusterManager`, and `RailPowerAndFuelModel` (Eitr + Coal).
   - **Scrapping Precedent**: Adapt the frame-batched disassembly pattern from `VehicleSelfDestructController`, upgraded to server-authoritative locking, pre-flight slot checks, container transfers, and `ZNetScene.instance.Destroy`.

---

## Phased Implementation Breakdown

### Phase 1: Pure C# Core Models, Cost Calculator & Caching
Create testable, engine-agnostic logic in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/`:
- **`FabricationModels.cs`**:
  - `FabricationPlanSummary`: Blueprint ID/hash, vehicle name, vehicle variant, total piece count, `Dictionary<string, int> ResourceCosts`, `Dictionary<string, int> PrefabCounts`, `float RequiredPowerEitr`, `int RequiredCoalFallback`, `FabricationState` (`Idle`, `Pinned`, `Fabricating`, `Scrapping`, `Completed`).
  - `ScrapManifest`: Target vehicle persistent ID, `Dictionary<string, int> RefundResources`, `List<ScrapItemStack> OnboardContainerItems`, `int RequiredSlots`, `int AvailableSlots`, `int MissingSlots`.
- **`FabricationCostCalculator.cs`**:
  - Aggregates `Piece.m_resources` across all `StoredPieceData` entries into `<resourceId, quantity>` and `<prefabName, count>` dictionaries.
  - Computes power cost (base + per-piece / complexity-weighted Eitr or Coal requirement, configurable via BepInEx config).
- **`FabricationBlueprintCache.cs`**:
  - Bounded LRU cache keyed by blueprint content hash so reopening the panel never recomputes costs.
  - Supports explicit eviction on memory pressure (`EvictUnused` / `Clear`).
- **`FabricationPieceSorter.cs`**:
  - Sorts pieces into build tiers by complexity:
    1. Hull / Base Foundation
    2. Structural Floors & Walls
    3. Roofs, Stairs & Structural Trim
    4. Functional / Utilities (Containers, Crafting, Lights)
    5. Complex / Connected (Swivels, Sails, RopeAnchors, Mechanisms)
  - Preserves topological parent-before-child ordering for swivels (extending `SortSwivelPiecesInDependencyOrder`).
- **`ScrapSlotCalculator.cs`**:
  - Computes exact inventory slot count needed for `RefundResources` (respecting `MaxStackSize`) + `OnboardContainerItems` (preserving non-stackable / metadata items), compares against free slots across nearby containers, and returns exact `MissingSlots` to show the player.
- **`FabricationPayloadCodec.cs`**:
  - GZip/Deflate compression + decompression for `StoredVehicleData` JSON when transmitting over `ZPackage` (`byte[]`), enforcing `VehicleSnapshotSchema.MaxJsonByteLength` safety limits.

---

### Phase 2: Server-Authoritative State, RPCs & Persistence
Create `src/ValheimVehicles/ValheimVehicles.RPC/FabricationRPC.cs` and `src/ValheimVehicles/ValheimVehicles.Controllers/VehicleFabricationController.cs`:
- **Server-Side Pinned Plan**:
  - Station ZDO (or server-side `VehicleFabricationController` keyed by `stationId`) stores the pinned blueprint hash + compressed `StoredVehicleData` + computed `FabricationPlanSummary`.
  - When a player selects & pins a vehicle, client uploads compressed JSON via `RPC_RequestPinBlueprint` -> server validates schema/limits, computes authoritative `FabricationPlanSummary`, persists it, and broadcasts `RPC_BroadcastStationFabricationState` to `ZRoutedRpc.Everybody` (and to late-joining peers on request).
  - Teammates opening the same Rail Station immediately see the pinned vehicle, shared resource progress, and hologram preview.
- **Resource & Power Validation / Atomic Consumption**:
  - Server scans nearby containers within station radius (`ValheimContainerTracker`) + requesting player's inventory.
  - Validates Eitr power from `RailStationComponent.FindNearbyPowerNetworkId()` (or Coal in nearby fuel/containers if configured).
  - On `RPC_RequestStartFabrication`: server re-validates all resources + power, atomically consumes them (with full rollback via `LogisticsZdoInventoryHelper` if any step fails), and transitions station state to `Fabricating`.

---

### Phase 3: Animated Phased Fabrication & Post-Build Linking
Extend `VehicleFabricationController.cs`:
- **Configurable Speed**: `FabricationInstantMode` (default `false`) and `FabricationPiecesPerSecond` / batch size in `FabricationConfig.cs`.
- **Physics Freeze & Invulnerability**:
  - Spawn the vehicle root hull at the station dock (reusing `RailStationComponent`'s dock position + `RailPassingResolver.ComputeDockStackVerticalOffset`).
  - Keep `VehicleManager.CanInitHullPiece = false` and `Rigidbody.isKinematic = true` (physics & movement disabled) until all pieces finish.
  - Tag in-progress vehicle / pieces with a `FabricationInProgress` guard (Harmony prefix on `WearNTear.Damage` / `Piece.DropResources` or `ZNetView` guard) so pieces cannot be damaged, destroyed, or dismantled mid-build.
- **Phased Instantiation**:
  - Coroutine instantiates pieces in `FabricationPieceSorter` tier order, animating each piece in (scale/fade-in or shader dissolve) and recording `oldToNewPersistentIdMap`.
  - Restores `SwivelConfigData` and `SailData` per piece.
- **Post-Fabrication Finalization**:
  - Remaps and applies all `RopeAnchorComponent` connections via `StoredRopeDataExtensions.RemapTargets` + `ApplyLoadedRopes`.
  - Calls `vehicleShip.PiecesController.StartActivatePendingPieces()`.
  - Removes invulnerability guard and enables vehicle physics.

---

### Phase 4: Holographic Preview & Live Assembly Projection
Create `src/ValheimVehicles/ValheimVehicles.Components/FabricationHologramProjector.cs`:
- **Pure-Graphics Mesh Cloning**:
  - Builds a lightweight visual-only representation of the pinned `StoredVehicleData` by extracting `MeshFilter.sharedMesh` and local transforms from each prefab (no colliders, no `ZNetView`, no `Rigidbody`, no scripts).
  - Renders with a translucent holographic material (cached `Material` instance, rendered via `Graphics.DrawMesh` or lightweight pooled `MeshRenderer` children to avoid per-frame GC).
- **Two Modes**:
  1. **Station Projector Preview**: Hovering scaled-down hologram above the Rail Station controller/projector when a vehicle is pinned (so players can visualize the final vehicle without spawning it).
  2. **Dock Assembly Projection**: Full-scale ghost at the dock showing remaining unbuilt pieces as real pieces materialize in place.

---

### Phase 5: Server-Authoritative Vehicle Scrapping
Create `src/ValheimVehicles/ValheimVehicles.Controllers/VehicleScrapController.cs`:
- **Detection & Pre-Flight Analysis**:
  - Finds vehicles within the Rail Station's configured radius.
  - Computes `ScrapManifest` on the server:
    - Sums recoverable `Piece.m_resources` (`m_recover == true`) for all vehicle pieces.
    - Snapshots all items inside onboard `Container`s.
    - Runs `ScrapSlotCalculator` against nearby station containers and reports exact `MissingSlots` if more chests are needed.
- **Anti-Cheat & Double-Scrap Prevention**:
  - Server-only execution (`ZNet.instance.IsServer()`).
  - Maintains an authoritative `HashSet<int> _activeScrapVehicleIds` + ZDO `Fabrication_ScrappingLock` flag so a vehicle can never be scrapped twice, even across concurrent RPCs.
- **Safe Animated Disassembly**:
  - Configurable speed (`ScrapInstantMode`, default `false`).
  - Freezes vehicle physics and blocks helm/seat/switch usage.
  - Ejects/protects all `Character`s (players, tames, NPCs) via `RemovePlayersFromBoat()` and explicit `Character` component exclusion—never deletes characters.
  - Transfers onboard container items first, then generates and deposits refund resources into nearby containers via `LogisticsZdoInventoryHelper.TryAddItems`.
  - Frame-batched deletion of **only** vehicle pieces via `ZNetScene.instance.Destroy(piece.gameObject)` (bypassing `WearNTear.Destroy` so pieces never drop duplicate world loot).

---

### Phase 6: Rail Station UI — Builder Tab
Update `src/ValheimVehicles/ValheimVehicles.UI/RailUIPanel.cs` and `RailUIPanelLogic.cs`:
- Add `StationTab.Fabrication = 5` ("Builder") to the Rail Station tab bar.
- **Sub-Views inside Builder Tab**:
  1. **Blueprint Selector & Pinning**: List saved vehicles, pin/unpin for the station (synced to teammates), toggle hologram preview.
  2. **Resources & Power View**: Scrollable list showing each required item's icon (`ItemDrop.m_itemData.GetIcon()`), name, and `Current / Required` (color-coded green/red), plus Eitr/Coal power bar and **Build** button (disabled until all requirements are met).
  3. **Info Sub-Tab**: Scrollable breakdown of all prefabs and quantities in the selected vehicle.
  4. **Scrap Sub-Tab**: Lists docked/in-radius vehicles, shows refund summary + onboard item count + container slot status (`"Need X more container slots"` if insufficient), and **Scrap Vehicle** button.

---

### Phase 7: Automated Testing & Verification
Add NUnit 3 + NSubstitute tests under `tests/ValheimVehicles.Tests/Fabrication/`:
- `FabricationCostCalculatorTests.cs`: Resource aggregation, duplicate prefabs, power cost scaling, empty/null/invalid pieces.
- `FabricationBlueprintCacheTests.cs`: Cache hit/miss, LRU eviction, memory cleanup.
- `FabricationPieceSorterTests.cs`: Complexity tier ordering, swivel parent-before-child topological sort, cyclic/orphan swivel guards.
- `ScrapSlotCalculatorTests.cs`: Stackable vs. non-stackable items, partial stacks, exact `MissingSlots` calculation, empty containers.
- `FabricationPayloadCodecTests.cs`: Round-trip compression/decompression, max-size rejection, corrupt payload handling.
- `FabricationStateMachineTests.cs`: Double-scrap prevention, rollback on resource failure, state transitions.

Run `.\mod.ps1 test -CoverageDetails` and verify **zero failures** and **≥ 95% line coverage** (100% target on pure C# files).

---

## Open Questions for Alignment
1. **Power Cost Formula**: Should fabrication power draw strictly from the Rail Station's connected Eitr power network, or also allow Coal directly from nearby containers as a fallback?
2. **Blueprint Source**: Should the Builder tab pull from local `SavedVehicles/*.json` files (uploaded to server on pin), server-hosted packs (`RemoteVehiclePackService`), or both?
3. **Default Hologram Preview**: Should the pre-build preview be a hovering scaled-down hologram above the Rail Station, a full-scale ghost at the dock, or toggleable between both?
