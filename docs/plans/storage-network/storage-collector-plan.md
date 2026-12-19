# Logistics Demo Scene, EitrTransferBeam Overhaul & Item Vacuum Crate Plan

## Overview

This plan covers three connected deliverables:
1. **Unified `EitrTransferBeam` Component & Shader Overhaul** — make the beam larger, less solid/more ethereal, and driven by a single shared configuration + renderer used by **all** beam consumers (logistics transfers, the new item vacuum crate, and optionally the scrapper).
2. **Unity Demo Scene (`LogisticsAndBeamDemo.unity`)** — an offline Unity Editor sandbox scene to test chest/crate transfer logic, item vacuum pulling, obstacle avoidance, and live-tune `EitrTransferBeam` width, shader properties, and animation parameters.
3. **New Logistics Crate Variant (Item Vacuum)** — a 4th crate variant in the Eitr Storage Network that scans for nearby ground `ItemDrop`s within its radius, pulls them into its `Container` storage with an animated `EitrTransferBeam` (similar to `VehicleScrapController`), and integrates with the existing Logistics UI, config, power system, and multiplayer ownership rules.

---

## Naming Proposal (Valheim + Crate Theme)

Existing crates use:
- `ValheimVehicles_LogisticsCrate_Supply` — *Logistics Supply Crate*
- `ValheimVehicles_LogisticsCrate_Demand` — *Logistics Demand Crate*
- `ValheimVehicles_LogisticsCrate_Buffer` — *Logistics Buffer Crate*

Recommended thematic names for the 4th variant:
1. **Logistics Collector Crate** (`ValheimVehicles_LogisticsCrate_Collector`, role `LogisticsCrateRole.Collector`) — *(Recommended)* fits naturally alongside Supply / Demand / Buffer and feels grounded in Valheim.
2. **Logistics Siphon Crate** (`ValheimVehicles_LogisticsCrate_Siphon`) — emphasizes the magical Eitr pulling/vacuum mechanic.
3. **Logistics Vacuum Crate** (`ValheimVehicles_LogisticsCrate_Vacuum`) — most literal and immediately obvious to players.

*(Please confirm your preferred name before implementation; the plan below uses `Collector` as a placeholder.)*

---

## Phase 1: Unified `EitrTransferBeam` Visuals & Shared Config

Currently, `LogisticsTransferVisualPool.cs` hardcodes `BeamWidth = 0.14f`, `LineTextureMode.Stretch`, `JitterAmplitude = 0.08f`, and `DefaultBeamDuration = 0.75f`, while `M_EitrTransferBeam.mat` uses `_Intensity = 1.8` and `_Contrast = 1.2`, making the beam look thin and overly solid. Meanwhile, `VehicleScrapController.cs` uses a separate `Sprites/Default` `LineRenderer`.

### 1.1 Shared Beam Configuration & Component (`SharedScripts/Logistics/`)
- **[NEW]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/EitrTransferBeamConfig.cs`
  - Pure C# `[Serializable]` struct/class holding all tunable beam parameters:
    - **Geometry / LineRenderer**: `StartWidth` (default ~`0.35f`–`0.45f`), `EndWidth`, `WidthCurve` (tapered ends / fuller core), `TextureMode` (`Tile` vs `Stretch`), `TextureScale` (tiles per meter), `CurveSegments`, `VerticalOffset`.
    - **Animation**: `Duration`, `FadeInFraction`, `FadeOutFraction`, `JitterAmplitude`, `JitterRefreshInterval`, `UseScrapperStyleZigZag` (for dynamic moving targets like pulled items).
    - **Shader Overrides** (applied via `MaterialPropertyBlock` so instances don't allocate materials): `_Color`, `_Intensity`, `_Contrast`, `_ScrollSpeed`, `_PulseSpeed`, `_PulseWidth`, `_PulseIntensity`, `_EdgeFade`, `_CoreSoftness` / `_EdgeSoftness` (radial V-axis fade so the beam doesn't look like a solid ribbon).
- **[NEW]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/EitrTransferBeamController.cs`
  - Reusable `MonoBehaviour` (works in both the Unity Demo Scene and Valheim runtime) that owns a `LineRenderer` + `MaterialPropertyBlock`, applies `EitrTransferBeamConfig`, updates path points via `EitrTransferBeamPathBuilder`, and supports both:
    - **Static endpoint mode** (crate-to-crate transfer)
    - **Dynamic target mode** (crate-to-moving-item pull, updating endpoint each frame as the item flies into the crate)

### 1.2 Shader Improvements (`S_EitrTransferBeam.shader` & `M_EitrTransferBeam.mat`)
- **[MODIFY]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/VFX/EitrTransferBeam/S_EitrTransferBeam.shader`
  - Add radial/cross-beam soft falloff along `rawUv.y` (`_RadialFalloff` / `_CoreWidth`) so the edges of a wider beam feather smoothly into transparency instead of looking like a hard solid rectangle.
  - Add optional dual-layer scrolling noise/mask blending so the energy flow looks wispy and animated rather than a flat solid stripe.
  - Keep all existing properties backward-compatible and expose the new ones on `M_EitrTransferBeam.mat`.

### 1.3 Apply to All Beam Consumers
- **[MODIFY]** `src/ValheimVehicles/ValheimVehicles.Integrations/Logistics/LogisticsTransferVisualPool.cs`
  - Delegate beam setup/rendering to `EitrTransferBeamController` / `EitrTransferBeamConfig` so crate-to-crate transfers automatically use the tuned beam size, shader properties, and animation.
  - Add a public method to spawn a **dynamic pull beam** (for the new Vacuum/Collector crate) using the same pool and `MaxConcurrentTransferVisuals` budget.
- **[MODIFY]** `src/ValheimVehicles/ValheimVehicles.Controllers/VehicleScrapController.cs`
  - Replace `CreateLightningBeam` (`Sprites/Default`) with the shared `EitrTransferBeam` material + `EitrTransferBeamConfig` so scrapper beams also benefit from the upgraded look.

---

## Phase 2: Unity Demo Scene (`LogisticsAndBeamDemo.unity`)

- **[NEW]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Scene/LogisticsAndBeamDemo.unity`
- **[NEW]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/Demo/LogisticsDemoController.cs` (Editor/Demo-only harness in `SharedScripts` with zero Valheim/ZNetView dependencies)

### Demo Scene Capabilities
1. **Beam Tuning Rig**:
   - Two movable anchor stands (Source & Target) + an optional obstacle cube between them to test `EitrTransferBeamPathBuilder` obstacle avoidance detours.
   - Live Inspector sliders (`EitrTransferBeamConfig`) + on-screen IMGUI/Canvas quick-controls to tweak width, radial softness, shader `_Intensity`/`_Contrast`/`_PulseSpeed`/`_ScrollSpeed`, jitter, and loop continuous fire vs one-shot burst.
   - "Save to Material / Log Preset" button in Inspector so once you like the look in Play Mode, the exact values can be copied straight into `M_EitrTransferBeam.mat` and `EitrTransferBeamConfig` defaults.
2. **Chest / Logistics Transfer Sandbox**:
   - Uses the actual `storage-supply`, `storage-demand`, `storage-buffer`, and new `storage-collector` prefabs from `Assets/ValheimVehicles/Prefabs/EitrStorageNetwork/`.
   - Runs the real pure-C# `LogisticsTransferPlanner` + `LogisticsLoopDetector` against mock in-memory inventories so you can trigger transfer ticks, inspect planned `LogisticsTransferOrder`s, and watch the `EitrTransferBeam` fire between crates.
3. **Item Vacuum Sandbox**:
   - Spawns mock ground item spheres/cubes around the Collector crate (with a button to scatter more items).
   - Runs the real pure-C# `LogisticsVacuumPlanner` on a tick timer, pulls matching items along an arc into the crate's `eitr-pylon-connection-point` with the live `EitrTransferBeam` attached, and logs absorbed counts.

---

## Phase 3: New Item Vacuum / Collector Crate Variant

### 3.1 Pure C# Vacuum Planning, Dual-Filter & Supply Logic (`SharedScripts/Logistics/`)
- **[MODIFY]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/LogisticsTypes.cs`
  - Add `LogisticsCrateRole.Collector = 3` (or chosen name).
  - Add `LogisticsPullFilterMode` enum:
    - `AllowAll = 0` (pull any ground item)
    - `AllowList = 1` (pull only items listed in `PullFilterItems`)
    - `ExcludeList = 2` (pull any ground item **except** those listed in `PullFilterItems`)
  - Add to `LogisticsCrateSettings` (persisted in ZDO JSON via `LogisticsCrateZdoCodec` + `LogisticsJsonSerializer`, cloned & normalized):
    - `bool ActAsSupplyCrate = true` (when `true`, the crate exports its contents to nearby Demand/Buffer crates; when `ItemRules` is empty it defaults to supplying **all** items in the crate, or respects `ItemRules` when populated).
    - `LogisticsPullFilterMode PullFilterMode = LogisticsPullFilterMode.AllowAll`
    - `List<string> PullFilterItems = new()` (normalized item prefab names, with helper methods `AddPullFilterItem`, `RemovePullFilterItem`, `ClearPullFilterItems`, `MatchesPullFilter(string itemPrefabName)`).
  - Add `CollectorDefaultRadius` (e.g., `12f`) to `LogisticsGlobalDefaults` and wire it into `GetDefaultRadiusForRole`.
- **[MODIFY]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/LogisticsTransferPlanner.cs`
  - Treat `LogisticsCrateRole.Collector` with `ActAsSupplyCrate == true` as a valid Supply source in `PlanTransfers` / `ComputeAvailableToExport` (exporting all items when `ItemRules` is empty, or respecting `ItemRules` when configured).
- **[MODIFY]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/LogisticsPrefabNames.cs`
  - Add `CollectorCrate = "ValheimVehicles_LogisticsCrate_Collector"` and handle it in `TryGetRoleFromPrefabName` and `GetPrefabNameForRole`.
- **[NEW]** `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/LogisticsVacuumPlanner.cs`
  - Pure C# planner (100% unit-testable without Unity/Valheim):
    - Given a crate snapshot (position, radius, capacity/free slots + partial stacks, `PullFilterMode` + `PullFilterItems`, `StacksPerTransfer` budget) and a list of ground item candidates (`ItemId`, `PrefabName`, `Stack`, `MaxStackSize`, `Quality`, `Position`, `IsClaimable`), selects which items to pull (nearest-first) and how many units of each stack can fit into the container.
    - Applies `Settings.MatchesPullFilter(candidate.PrefabName)` (`AllowAll`, `AllowList`, or `ExcludeList`).

### 3.2 Runtime Valheim Integration (`src/ValheimVehicles/`)
- **[NEW/MODIFY]** Prefab & Assets:
  - Clone one of the existing `EitrStorageNetwork` prefabs (e.g. `storage-collector.prefab` + `M_CollectorStorage.mat` with a distinct accent color, e.g. violet/magenta Eitr tint) in `Assets/ValheimVehicles/Prefabs/EitrStorageNetwork/`, or register with placeholder fallback until the Unity AssetBundle is rebuilt.
  - Register in `LoadValheimVehicleAssets.cs`, `LogisticsPrefabs.cs`, `LogisticsConfig.cs`, `PrefabRecipeConfig.cs`, and localization JSON files (using `sync-translations`).
- **[NEW]** `src/ValheimVehicles/ValheimVehicles.Integrations/Logistics/LogisticsItemVacuumController.cs` (or integrated into `LogisticsManager.cs` + `LogisticsCrateComponent.cs`):
  - On each crate's resolved `TransferIntervalSeconds` tick (only when `m_nview.IsOwner()`, crate is `Enabled`, and Eitr power requirement is met if configured):
    - Scans nearby ground `ItemDrop`s using non-alloc `Physics.OverlapSphereNonAlloc` (using Valheim's item layer mask, zero per-frame GC).
    - Skips items that are invalid, being picked up, or have `m_nview == null || !m_nview.IsValid()`.
    - Calls `LogisticsVacuumPlanner.PlanPulls(...)`.
    - For each planned pull:
      1. Claims ownership of the `ItemDrop`'s `ZNetView` (or requests claim) and verifies it still exists before mutating.
      2. Deducts Eitr power if `RequireEitrPower` is enabled.
      3. Inserts the item(s) into the crate's `Container.GetInventory()` (handling partial stack absorption cleanly if the crate is nearly full).
      4. Broadcasts a visual pull event (via `LogisticsRPC` / `LogisticsTransferVisualPool`) so all nearby clients see the `EitrTransferBeam` pull the item along an arc into the crate's `eitr-pylon-connection-point`.
- **[MODIFY]** `src/ValheimVehicles/ValheimVehicles.UI/LogisticsUIPanel.cs`
  - Support displaying and configuring the new Collector role with two clearly separated sections/tabs:
    1. **Pull Filter (Ground Vacuum)**:
       - Mode selector: `Allow All` / `Allow List` / `Exclude List`.
       - Quick-populate buttons leveraging existing inventory APIs:
         - **+ From Crate**: adds all distinct item prefab names currently in the crate's `Container.GetInventory()`.
         - **+ From Player Inventory**: adds all distinct item prefab names currently in `Player.m_localPlayer.GetInventory()`.
         - **Clear Filter**: clears `PullFilterItems`.
       - Item search & add using the existing `LogisticsItemPickerWidget.Build(...)` (`ShowQuantityControls = false`, `ShowReserve = false`) so players can search the full Valheim item catalog or inventory and add/remove items from the Pull Filter.
    2. **Supply Settings (Network Export)**:
       - Toggle: `Act as Supply Crate` (default `true`).
       - Uses the existing `ItemRules` editor (empty = supply all pulled items; populated = supply only matching items / respect `MinReserve`).

---

## Phase 4: Automated Verification & Coverage

- **[NEW]** `tests/ValheimVehicles.Tests/Logistics/EitrTransferBeamConfigTests.cs` — clamping, sanitization, defaults, width/shader parameter validation.
- **[NEW]** `tests/ValheimVehicles.Tests/Logistics/LogisticsVacuumPlannerTests.cs` — radius filtering, `AllowAll` / `AllowList` / `ExcludeList` pull filters, partial stack absorption, full container rejection, `StacksPerTransfer` budget cap, nearest-first ordering, `NaN`/degenerate inputs.
- **[MODIFY]** `tests/ValheimVehicles.Tests/Logistics/LogisticsTransferPlannerTests.cs` (and `LogisticsTypesTests` / `LogisticsPrefabNamesTests`) — verify Collector crate acting as a Supply source (default supply-all when `ItemRules` is empty, filtered supply when `ItemRules` is populated, disabled when `ActAsSupplyCrate == false`), plus ZDO codec/JSON round-trip for `ActAsSupplyCrate`, `PullFilterMode`, and `PullFilterItems`.
- Run `.\mod.ps1 test -CoverageDetails` and verify **0 failures** and **95–100% line coverage** on all new/modified `.cs` files.

---

## Open Questions Before Starting

1. **Crate Name**: Do you prefer **Logistics Collector Crate**, **Logistics Siphon Crate**, or **Logistics Vacuum Crate**?
2. **Scrapper Beam**: Should we also switch `VehicleScrapController`'s scrapper beam over to the updated `EitrTransferBeam` in this pass?
