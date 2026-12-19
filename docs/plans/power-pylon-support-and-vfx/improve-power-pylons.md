# Power Pylons, EitrTransferBeam Routing & 5-Minute Demand History Plan

Re-enable Power Pylons as first-class power network relays using the `EitrTransferBeam` shader, route power transfer visuals through the shortest-distance pylon chain (including Eitr Charge/Drain plates), ensure full Power Settings & Debugger UI support on pylons, and add a memory-safe 5-minute demand history table to the Power Network Debugger.

---

## Proposed Changes

### 1. Re-enable Power Pylons & Network Registration

- **`src/ValheimVehicles/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/MechanismPrefabs.cs`**
  - Remove the `#if DEBUG` guard around `RegisterPowerPylonPrefab()` in `OnRegister()` so Power Pylons are always registered and craftable (still respecting `PrefabRecipeConfig.IsRecipeEnabled`).
- **`src/ValheimVehicles/ValheimVehicles.Integrations.PowerSystem/PowerSystemClusterManager.cs`**
  - In `BuildPowerNetworkSimData()`, add the missing branch for `PrefabNameHashes.Mechanism_Power_Pylon` to populate `simData.Pylons` from `PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var pylon)`.
- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerPylonData.cs`**
  - Default `ConnectionRange` to `PowerRangePylonDefault` (instead of `PowerRangeDefault`).
- **`src/ValheimVehicles/ValheimVehicles.BepInExConfig/PowerSystemConfig.cs`**
  - In `UpdatePowerRanges()`, update `ConnectionRange` on already-registered `PowerPylonData` instances in `PowerSystemRegistry` when `PowerPylonRange` changes.

---

### 2. Remove Legacy Lightning Effects & Use `EitrTransferBeam`

- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerPylon.cs`**
  - Remove `LightningMaterial`, `LightningBolt lightningBolt`, `lightningBoltParent`, `SetupPylonLightningConfig()`, `UpdateCoilPosition(...)`, and `LightningBolt` wiring in `Awake()`/`OnEnable()`.
  - Keep `wireConnector` / `coilTop` transforms with explicit Unity `!= null` checks and expose a safe `ConnectorPoint` property (falling back to `wireConnector`, then `coilTop`, then `transform.position + Vector3.up * 2f`).
- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerNetworkController.Lightning.cs`**
  - Remove the legacy `LightningBolt` burst coroutine (`ActivateLightningBursts`, `GetClosestPylonWire`, `HasPoweredNetworks`, and lightning timer fields). Keep the virtual `Update()` stub so `PowerNetworkControllerIntegration` continues to override cleanly.
- **`src/ValheimVehicles/ValheimVehicles.Integrations.PowerSystem/PowerTransferVisualPool.cs`**
  - Reuse the existing `EitrTransferBeamController` pool (`Custom/EitrTransferBeam` shader / `LoadValheimVehicleAssets.EitrTransferBeamMaterial`). Increase `DefaultMaxConcurrentBeams` (e.g., from `24` to `48`) so multi-hop pylon chains do not exhaust slots during simultaneous transfers.

---

### 3. Shortest-Distance Pylon-First Routing & Eitr Plate Beams

- **[NEW] `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem/PowerTransferPathRouter.cs`**
  - Pure C# shortest-distance pathfinder (Dijkstra over Euclidean distances) for routing power transfer arcs:
    - **Pylon-first rule**: Given `startPos`, `startRange`, `targetPos`, `targetRange`, and candidate `PowerPylonData` nodes (matching channel), if any pylon is reachable from `startPos` and can reach `targetPos` (directly or through a chain of pylons where each hop satisfies `dist <= max(rangeA, rangeB)`), route `start -> pylon_1 -> ... -> pylon_k -> target` using the shortest total distance.
    - **Direct fallback**: If no pylon is within range or no pylon chain reaches `targetPos`, fall back to a direct `start -> target` arc.
    - **Nearest-node helper**: `FindNearestPylonOrStorage(originPos, pylons, storages)` returns the closest pylon if one is in range, otherwise the closest storage (shortest distance wins).
    - Emits one `PowerTransferVisualEvent` per hop `(waypoint[i], waypoint[i+1], isCharging, energyTransferred)`.
- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem/PowerCrossNetworkTransferSimulator.cs`**
  - Pass combined same-channel pylons from `baseNet.Pylons` and `vehicleNet.Pylons` into `PowerTransferPathRouter` inside `TransferBetweenStorages(...)` so base-to-vehicle charging and vehicle-to-base export visibly hop through nearby pylons first and chain down to the vehicle.
- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystemSimulator.cs`**
  - Add an optional `List<PowerTransferVisualEvent>? outVisualEvents = null` parameter to `Simulate(PowerSimulationData, ...)` (default `null` to preserve existing callers/tests).
  - **Eitr Charge Plate (`PowerConduitMode.Charge`)**: When a player on the plate receives energy (`energyUsed > 0f`), route a blue (`isChargingVehicle: true`) beam from the nearest storage through the nearest pylon chain (or directly from nearest storage if no pylon is nearby) to the plate.
  - **Eitr Drain Plate (`PowerConduitMode.Drain`)**: When a player on the plate sends energy (`energyUsed > 0f`), route a green (`isChargingVehicle: false`) beam from the plate to the nearest pylon (and onward to nearest storage if present, or directly to nearest storage if no pylon is nearby).
  - **Active Consumers**: When consumers draw energy from storage/sources and pylons are present in the network, emit routed transfer hop events from storage through pylons to active consumers.
- **`src/ValheimVehicles/ValheimVehicles.Integrations/PowerNetworkControllerIntegration.cs`**
  - Collect intra-network visual events from `PowerSystemSimulator.Simulate(simData, _transferVisualEvents)` alongside cross-network events from `PowerCrossNetworkTransferSimulator.SimulateTransfers(...)`, and broadcast them via `PowerSystemRPC.Broadcast_PowerTransferVisuals(_transferVisualEvents)`.

---

### 4. Pylon Power Network Config Menu Support

- **`src/ValheimVehicles/ValheimVehicles.Integrations/PowerPylonComponentIntegration.cs`**
  - Sync `NetworkId` from `PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var data)` (or `VehicleZdoVars.PowerSystem_NetworkId`) so hover text and `GetHoverName()` display the live network ID.
  - Confirm `Hold E` opens `PowerSettingsUIPanel` via `PowerUIEvents.RequestOpenPowerPiece(zdo, ModTranslations.PowerPylon_Name)` with full Settings (Sharing Mode, Channel) and Debugger tabs.

---

### 5. Memory-Bounded 5-Minute Demand History Table in Debugger

- **[NEW] `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerDemandHistoryBuffer.cs`**
  - Value-type `PowerDemandHistoryEntry` struct: `float TimestampSeconds`, `PowerDemandEventKind Kind` (`Consumer`, `ChargePlate`, `DrainPlate`, `VehicleCharge`, `VehicleExport`, `StorageRefill`), `float DemandAmount`, `float SupplyAmount`, `bool Fulfilled`.
  - Fixed-size ring buffer (`DefaultCapacity = 128` entries per network, `RetentionWindowSeconds = 300f` = 5 minutes).
  - Zero per-event heap allocations, O(1) append, automatic overwrite of oldest slots, and `GetRecentEntries(float nowSeconds, List<PowerDemandHistoryEntry> outEntries)` returning newest-first entries within the last 5 minutes.
  - Static/scoped `PowerNetworkDemandHistoryStore` keyed by `networkId` with `PruneNetworks(ICollection<string> activeNetworkIds)` called on cluster rebuild and network removal so dead networks never leak memory.
- **`src/ValheimVehicles/ValheimVehicles.Integrations/PowerNetworkControllerIntegration.cs`**
  - Record demand/transfer events into `PowerNetworkDemandHistoryStore` during `Server_Simulate()` (and prune stale networks when `_networksToRemove` is processed or clusters rebuild).
- **`src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/PowerSystem.Data/PowerFlowDebugFormatter.cs`**
  - Add pure helper methods to format `PowerDemandHistoryEntry` rows (relative age e.g. `-14s` / `-2m 10s`, event label, demand/supply amounts, and `Met` / `Low` status).
- **`src/ValheimVehicles/ValheimVehicles.UI/PowerSettingsUIPanel.cs`**
  - In `BuildDebuggerTab()`, add a **Demand History (Last 5 min)** section rendered as a structured table:
    - Column header row: `Time | Event | Demand | Supply | Status`.
    - One horizontal UI row per event (newest first) with subtle alternating row backgrounds and color-coded status (`Met` in green, `Low` in coral/orange).
    - Empty-state row (`"No demand events in the last 5 minutes."`) when the buffer has no recent entries.

---

## Verification Plan

### Automated Tests (`tests/ValheimVehicles.Tests/PowerSystem/`)
1. **`PowerTransferPathRouterTests.cs` (new)**:
   - Direct fallback when no pylons are nearby.
   - Pylon-first routing when a pylon is in range of storage/source.
   - Multi-hop pylon chain routing to a vehicle (verifies shortest-distance path wins over longer detours).
   - Channel isolation (ignores pylons on incompatible channels).
   - Eitr plate nearest-pylon vs nearest-storage fallback.
2. **`PowerDemandHistoryBufferTests.cs` (new)**:
   - Ring buffer wrap-around never exceeds `Capacity` (memory bound).
   - 5-minute (`300s`) retention window filters out expired entries.
   - Newest-first ordering and `PruneNetworks` removes stale network IDs.
   - Edge cases: `NaN`/negative timestamps, empty buffer, exact 300s boundary.
3. **Update existing tests**:
   - `PowerCrossNetworkTransferSimulatorTests.cs`: verify chained pylon hops for Base -> Vehicle and Vehicle -> Base transfers.
   - `PowerNetworkSimulatorTests.cs`: verify Charge/Drain plate visual event emission (pylon-first and storage fallback).
   - `PowerFlowDebugFormatterTests.cs`: verify history row formatting.
   - `PowerSystemClusterManagerTests.cs`: verify `BuildPowerNetworkSimData` populates `simData.Pylons`.
4. **Run full test suite & coverage gate**:
   ```powershell
   .\mod.ps1 test -CoverageDetails
   ```
   Confirm zero failures and >= 95% (100% target) line coverage on all new and modified C# files.
