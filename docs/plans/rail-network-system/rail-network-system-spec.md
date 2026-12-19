# ValheimVehicles — Rail Network System & Platform Scheduling Spec

> **Branch:** `feat/rail-network-system` (includes Rail System core, summoning, live ETA, vertical alignment, onboard power management, and the Logistics Storage Crate system).

## 1. Feature Identity & Prefabs

- **Player-Facing Name:** **Eitr Rail** / **Rail Network**
- **Code / Config Namespace:** `ValheimVehicles.SharedScripts.RailSystem` (pure C# simulation, math, routing, and scheduling) + `ValheimVehicles.Integrations.RailSystem` (Unity/Valheim bridges, ZDOs, RPCs, prefabs, UI)
- **Vehicle Variant:** `VehicleVariant.Rail` in `ValheimVehicles.Enums/VehicleVariants.cs`.

### Implemented Prefabs (`RailPrefabs.cs`)
1. **Rail Station (`ValheimVehicles_RailStation`)**
   - Terminal dock piece placed in the world (`RailStationComponent`, persistent `ZNetView` with `m_distant = true`, optional `WearNTear` immunity via `DisableStationWearNTearDamage`).
   - Bridges into `PowerSystemClusterManager` as a `PowerConsumer` to charge docked rail cars' onboard Eitr capacitors and supply network Eitr for automated dispatches.
   - Opens the **Rail Network GUI** (`RailUIPanel` in Station mode: rename station, assign `NetworkId`, spawn a buildable Rail Platform, create/edit bi-directional or one-way lines & pylon towers, auto-build remote pylon towers, view Eitr charging status, and remotely call/dispatch cars).
2. **Rail Pylon Tower (`ValheimVehicles_RailPylonTower`)**
   - Waypoint pylon defining the path between two stations (`RailPylonTowerComponent`, `WearNTear` protected by default).
   - Opens `RailUIPanel` in Pole mode to bind/unbind a pole to a Rail ID (with `MaxPoleSpacing` validation).
   - Also serves as the lightweight pooled visual mesh (+ optional glowing Eitr guide-beam) dynamically spawned near players/rail cars along active lines via `RailVisualPolePool`.
3. **Rail Controller (`ValheimVehicles_RailController`)**
   - Placed on a Rail Platform (bundled/pre-placed or buildable on rail hulls).
   - Opens `RailUIPanel` in Car mode: **Start / Stop / Resume / Continue**, **Destination & Route Selector** with live hop-by-hop ETA, **Network Subscription** management, **Platform Schedule** configuration, and a **Local Wood/Coal Firebox**.
4. **Rail Platform (`ValheimVehicles_RailPlatform`)**
   - Spawned at a Rail Station dock; reuses `VehicleManager` + `VehiclePiecesController` so players can build any custom rail car/tram/train body (including onboard Power Storages/Generators and Logistics Crates) on top.
   - Disables ram/damage colliders by default (`DisableDamageCollidersByDefault`) so platforms pass cleanly without damaging structures.

---

## 2. High-Level Architecture

All graph math, spline evaluation, passing-height offset, fuel/Eitr calculations, itinerary resolution, and platform scheduling live in **pure C#** under `SharedScripts/RailSystem/` (zero Unity native ICalls, targeting 95–100% NUnit coverage), mirroring the `PowerSystemSimulator` + `PowerNetworkControllerIntegration` split.

```mermaid
flowchart TD
    subgraph PureCSharp["Pure C# Simulation (SharedScripts.RailSystem — 95%+ NUnit Tested)"]
        SimCore["RailNetworkSimulationCore (Server Orchestration & Snapshots)"]
        Graph["RailNetworkGraph (Stations, Bi-Dir / One-Way Lines, Dijkstra)"]
        Spline["RailSplineEvaluator (Arc-Length Polyline / Catmull-Rom)"]
        Passing["RailPassingResolver (Deterministic Vertical Clearance)"]
        Fuel["RailPowerAndFuelModel (Wood Local + Onboard & Network Eitr)"]
        Timeline["RailMotionTimeline & RailCarMovementDriverCore"]
        Scheduler["RailScheduleEvaluator (Time + Logistics Triggers)"]
        LogisticsSeam["IRailLogisticsQueryProvider (Stubbed Seam → Storage Network)"]
    end

    subgraph ServerAuth["Server Source of Truth (ValheimVehicles.Integrations.RailSystem)"]
        NetCtrl["RailNetworkController (Update Tick, World JSON, RPC Sync)"]
        PowerBridge["PowerSystemClusterManager Bridge (Station & Onboard Eitr)"]
        LogisticsAdapter["LogisticsRailQueryAdapter (Optional, Wired When Logistics Present)"]
    end

    subgraph ClientRuntime["Client Runtime"]
        Hull["VehicleManager + VehicleMovementController (Kinematic Bypass)"]
        PolePool["RailVisualPolePool (Proximity Temp Poles & Beams)"]
        MapPins["RailMapPinController (Stations, Colored Lines, Live Cars)"]
        GUI["RailUIPanel (Station / Car / Pole Modes + Live ETA + Schedules)"]
    end

    NetCtrl --> SimCore
    SimCore --> Graph
    SimCore --> Fuel
    SimCore --> Timeline
    SimCore --> Scheduler
    Scheduler --> LogisticsSeam
    LogisticsAdapter -.->|"Implements when available"| LogisticsSeam
    NetCtrl --> PowerBridge
    NetCtrl -->|"Infrequent RPC / ZDO Sync"| Hull
    NetCtrl -->|"Route & Car Snapshots"| MapPins
    NetCtrl -->|"Active Route Waypoints"| PolePool
    Hull --> Spline
    Hull --> Passing
    Hull --> Timeline
    GUI -->|"Dispatch / Edit / Schedule RPCs"| NetCtrl
```

---

## 3. Server-Authoritative Network & Unloaded Zones

Valheim unloads scene `GameObject`s outside active player zones (~64×64m). To keep rail cars moving reliably across entire continents:

1. **Server Source of Truth (`RailNetworkController`)**
   - Ticks in `Update()` on the server/host at `0.25s` cadence (never `FixedUpdate()`).
   - Persists Stations, Lines (edges + ordered pole `Vector3[]`), Pylon Towers, and Rail Car states (including schedules) to a per-world JSON snapshot and broadcasts updates via `RailSystemRPC`.
   - Automatically pushes the full `RailNetworkSnapshot` to newly connected or rejoining peers.
2. **Infrequent Resync (Time-Based Sync)**
   - Uses `ZNet.instance.GetTime().Ticks` via `RailMotionTimeline`.
   - Server syncs a rail car's state on discrete events (departure, arrival, stop/resume, route/pole edit, fuel exhaustion, schedule dispatch) plus a periodic unloaded-zone ZDO position heartbeat (`UnloadedZoneSyncIntervalSeconds`, default `4s`) computed by `RailCarMovementDriverCore` so map pins, unloaded logistics checks, and players entering a zone see the exact live car pose.
3. **Pylon Towers & Remote Line Building**
   - A line between two stations requires at least `MinPylonTowersPerLine` (default `2`) poles and enforces `MaxPoleSpacing` (default `100m`).
   - Supports **Bi-Directional**, **Outbound**, and **Inbound** line directions.
   - Lines can be built by placing physical **Rail Pylon Towers** or auto-built remotely from the Station GUI (optionally consuming Refined Eitr per pole via `RequireEitrForRemotePylonTowers` / `RemotePylonTowerEitrCost`).
   - `RailVisualPolePool` spawns/despawns temporary visual poles and glowing Eitr guide beams only within `VisualPoleRenderRadius` of the local player or active rail cars.

---

## 4. Deterministic Motion, Orientation, Docking & Passing

1. **Physics Bypass in `VehicleMovementController`**
   - When `Manager.IsRailVehicle` is true, `m_body.isKinematic = true` and buoyancy/sail/wheel physics early-return.
   - `RailCarMovementDriverCore` evaluates `RailSplineEvaluator` at `ZNet.instance.GetTime()`, keeping `VehiclePiecesController` piece parenting and onboard player anchoring active.
2. **Level Orientation, Alignment & Smooth Docking**
   - Keeps `Pitch = 0°` and `Roll = 0°` at all times; rotates on **Yaw only** with configurable `YawTurnSpeed` and `YawSmoothingSeconds`.
   - Supports `VerticalAlignMode` (`Bottom`, `Center`, `Top`) and `DefaultHeightOffset`.
   - Smoothly glides into station docks at `DockingApproachSpeed` using configurable local dock offsets (`DefaultStationDockOffsetX/Y/Z`) within `MaxDockingDistance`.
3. **Oncoming Rail Car Passing**
   - Every bi-directional line has a canonical direction (`StationA.Id < StationB.Id` = `Forward`).
   - Within `PassingEncounterDistance`, the `Forward` car smoothly eases upward by `+(maxCarHeight + PassingVerticalClearance)` while the `Reverse` car stays on the baseline guideway—purely deterministic with zero collision physics.

---

## 5. Multi-Hop Routing, Network Scoping & Shortest-Time Resolver

- **Graph Representation:** Weighted graph of `RailStationData` nodes and `RailLineData` edges (supporting both bi-directional and directed edges).
- **Network Scoping:** Stations belong to a `NetworkId`; Rail Controllers subscribe to one or more networks (`CanCarAccessStation`) to isolate independent rail lines if desired.
- **Shortest-Time Pathfinding:** Dijkstra's algorithm (`Graph.FindShortestTimeItinerary`) weights edges by `LineArcLength / EffectiveSpeed + StationDwellSeconds` and previews the full hop-by-hop itinerary and live ETA in `RailUIPanel`.

---

## 6. Two-Tier Fuel & Eitr Power Model

| Mode | Energy Source | Capabilities |
| :--- | :--- | :--- |
| **Local / Manual Travel** | **Wood / Coal** in the Rail Controller firebox (`BaseWoodItemFuelValue`, wood-tier multipliers) | Player aboard can travel point-to-point (Start / Stop / Resume / Next Station). |
| **Automated / Scheduled Travel** | **Onboard Eitr Capacitor**, topped up automatically while docked at any powered Rail Station, plus automatic trip-start draw from **onboard vehicle Power Storages/Generators** or **any powered station on the connected rail network** | Full automated multi-hop itineraries, remote dispatch, and scheduled unattended travel across unpowered wilderness. |
| **Config Overrides** | `RequireFuel` (default `true`), `RequireEitrForAutoTravel` (default `true`) | Allows servers or testing to bypass fuel/Eitr gates. |

---

## 7. World Map Pins & Rail GUI

- **Map Visualization (`RailMapPinController`):** Station pins, per-route color-coded waypoint pins (`ShowRoutesOnMap`), and live moving rail car pins (`ShowRailCarsOnMap`).
- **Rail GUI (`RailUIPanel`):** Built on Jötunn's `GUIManager.CustomGUIFront` with full mouse + controller/D-pad navigation (`JoyButtonA` / `JoyButtonB` / `ESC`):
  - **Station Mode:** Rename station, spawn Rail Platform, manage connected lines & directions, auto-build remote pylon towers, view Eitr power status, call/dispatch cars, and view scheduled platforms.
  - **Car Mode:** Start / Stop / Resume, pick any reachable station with live ETA countdown, manage network subscriptions, inspect local wood & Eitr charge, and configure the platform's **Schedule**.
  - **Pole Mode:** Assign/clear Rail ID binding with distance validation.

---

## 8. Configuration (`RailConfig.cs`)

Bound under `[RailSystem]` via `BepInExBaseConfig<RailConfig>`:
- **Network & Poles:** `MinPylonTowersPerLine` (`2`), `MaxPoleSpacing` (`100f`), `VisualPoleRenderRadius` (`120f`), `EnableGuideBeams` (`true`), `RequireEitrForRemotePylonTowers` (`true`), `RemotePylonTowerEitrCost` (`1`).
- **Motion, Docking & Passing:** `DefaultRailSpeed` (`12f`), `StationDwellSeconds` (`5f`), `PassingVerticalClearance` (`6f`), `PassingEncounterDistance` (`40f`), `YawTurnSpeed` (`90f`), `YawSmoothingSeconds` (`0.5f`), `DefaultHeightOffset` (`0f`), `VerticalAlignMode` (`Bottom`), `DisableDamageCollidersByDefault` (`true`), `DisableStationWearNTearDamage` (`true`), `MaxDockingDistance` (`50f`), `DockingApproachSpeed` (`6f`), `DefaultStationDockOffsetX/Y/Z` (`5.5f`, `0.5f`, `0f`).
- **Power & Fuel:** `RequireFuel` (`true`), `RequireEitrForAutoTravel` (`true`), `OnboardEitrCapacity` (`500f`), `LocalWoodCapacity` (`200f`), `StationChargeRatePerSecond` (`25f`), `EitrCostPerMeter` (`0.1f`), `WoodFuelPerMeter` (`0.05f`), `BaseWoodItemFuelValue` (`10f`).
- **Map & Sync:** `ShowRoutesOnMap` (`true`), `ShowRailCarsOnMap` (`true`), `UnloadedZoneSyncIntervalSeconds` (`4f`).
- **Scheduling (New — see Section 9):** `EnableRailScheduling` (`true`), `ScheduleEvaluationIntervalSeconds` (`1.0f`), `DefaultScheduleMinDwellSeconds` (`10f`), `DefaultScheduleMaxDwellSeconds` (`120f`), `ScheduleDispatchCooldownSeconds` (`5f`).

---

## 9. Rail Platform Scheduling System (Implementation Plan)

### 9.1 Goal

Allow players to automate **Rail Platforms** with per-platform schedules so a platform travels between stations automatically based on:
1. **Time** (dwell duration, repeating interval, or Valheim in-game time-of-day window).
2. **Item Supply & Demand** (available items in nearby **Supply** crates at a station, onboard **Buffer/Cargo** crate fill/count on the platform, and unmet item demand detected by **Demand** crates attached to a destination **Station ID**).
3. **Combined Conditions** (e.g., *"Wait until onboard Wood >= 100 OR 120s elapsed, then depart for Smelter Station"* or *"Stay docked until Smelter Station has active Demand for IronScrap AND Origin Station has Supply of IronScrap"*).

### 9.2 Decoupled Logistics Seam (`IRailLogisticsQueryProvider`) & `LogisticsManager` Wiring

The Logistics Storage Crate system (`LogisticsManager`, `LogisticsSpatialGrid`, `LogisticsTypes`, `LogisticsCrateComponent`, `LogisticsZdoInventoryHelper`) is **already implemented on `feat/rail-network-system`**. To keep the pure C# scheduling core decoupled and 95–100% offline-testable without coupling `SharedScripts/RailSystem` to `ValheimVehicles.Integrations.Logistics`:

- **Pure C# Seam in `SharedScripts/RailSystem/Scheduling/IRailLogisticsQueryProvider.cs`**:
  ```csharp
  public struct RailLogisticsItemSummary
  {
    public int AvailableCount;       // Exportable supply or current cargo count
    public int UnmetDemandCount;     // Total deficit across matching Demand crates
    public int TotalCapacity;        // Total slot/stack capacity (when applicable)
    public float FillRatio;          // 0..1 fill ratio (for onboard cargo checks)
    public bool HasActiveTransfer;   // True if a transfer is currently in progress / dwelling
  }

  public interface IRailLogisticsQueryProvider
  {
    bool IsLogisticsAvailable { get; }

    /// Queries Supply crates associated with a station (by StationId / station position + channel).
    RailLogisticsItemSummary QueryStationSupply(string stationId, string channelId, string? itemPrefabName);

    /// Queries Demand crates attached to / associated with a station ID on the given channel.
    RailLogisticsItemSummary QueryStationDemand(string stationId, string channelId, string? itemPrefabName);

    /// Queries Buffer / cargo crates mounted on a specific Rail Platform (carId).
    RailLogisticsItemSummary QueryCarCargo(string carId, string channelId, string? itemPrefabName);
  }
  ```
- **Default Stub (`StubRailLogisticsQueryProvider`)**:
  - Shipped in `SharedScripts/RailSystem/Scheduling/` and bound by default on `RailNetworkSimulationCore` when no runtime logistics provider is registered (e.g., in offline NUnit tests or when `LogisticsConfig.EnableLogisticsSystem` is disabled).
  - Reports `IsLogisticsAvailable = false` and returns empty `RailLogisticsItemSummary` (safe zero values, never throws, never blocks time-based schedules).
  - Supports an optional in-memory dictionary override for offline NUnit tests and developer debug commands so all supply/demand scheduling rules can be tested at **95–100% coverage**.
- **Runtime Wiring (`LogisticsRailQueryAdapter`)**:
  - `RailNetworkController` exposes `SetLogisticsQueryProvider(IRailLogisticsQueryProvider provider)` and wires `LogisticsRailQueryAdapter` when `LogisticsManager.Instance != null && LogisticsConfig.EnableLogisticsSystem.Value`.
  - `LogisticsRailQueryAdapter` queries `LogisticsManager.Instance` (read-only snapshot/grid lookup, zero mutation of logistics state):
    - **Station Supply / Demand**: Queries stationary Supply / Demand crates within the station's radius (or associated with `stationId`) matching `channelId` and optional `itemPrefabName`, summing exportable supply above `MinReserve` and unmet demand (`TargetQuantity - currentCount`).
    - **Car Cargo**: Queries Buffer/cargo crates mounted on the Rail Platform's `VehiclePersistentId` (`MBParentId`), computing item count, `TotalCapacity`, `FillRatio`, and `HasActiveTransfer` (checking pending transfers / recent transfer activity).

### 9.3 Schedule Data Models (`SharedScripts/RailSystem/Scheduling/RailScheduleModels.cs`)

Persisted directly on `RailCarState.Schedule` (serialized into `RailNetworkSnapshot` world JSON and synced over `RailSystemRPC`):

1. **`RailPlatformSchedule`**
   - `Enabled` (`bool`, default `false`)
   - `Mode` (`RailScheduleMode`: `TimetableLoop` | `DemandShuttle`)
     - **`TimetableLoop`**: Cycles through an ordered list of `Stops` (`A → B → C → A`), evaluating each stop's departure condition before advancing to the next stop.
     - **`DemandShuttle`**: Stays docked at its home/current station and dispatches to the highest-priority stop whose **Target Demand** (and optional **Origin Supply**) condition is satisfied, then returns when unloaded/timed out.
   - `ChannelId` (`string`, default `"default"` — matches `RailStationData.NetworkId` and `LogisticsCrateConfig.ChannelId`)
   - `ActiveStopIndex` (`int`, `0`-based index into `Stops`)
   - `Stops` (`List<RailScheduleStop>`)
   - `ManualOverridePaused` (`bool` — automatically set when a player manually stops or manually dispatches the car, preventing the scheduler from fighting the player until re-enabled)
   - `LastDispatchTicks` (`long`)
   - `DockedSinceTicks` (`long`)
   - `LastStatusReason` (`string` — surfaced in `RailUIPanel`, e.g., `"Waiting for dwell (12s / 30s)"`, `"Waiting for IronScrap demand at Smelter"`, `"Recharging Eitr (45 / 80)"`, `"Logistics stubbed — item condition inactive"`)

2. **`RailScheduleStop`**
   - `StationId` (`string` — target station for this stop)
   - `MinDwellSeconds` (`float`, default `10f` — minimum time to stay docked before evaluating departure)
   - `MaxDwellSeconds` (`float`, default `120f` — `0` = no timeout; `> 0` forces departure once exceeded, preventing cargo deadlocks)
   - `RequireLogisticsIdle` (`bool`, default `true` — when logistics is available, waits for active crate transfers to finish up to `MaxDwellSeconds`)
   - `Combinator` (`RailConditionCombinator`: `All` (`AND`) | `Any` (`OR`))
   - `Conditions` (`List<RailScheduleCondition>`)

3. **`RailScheduleCondition`**
   - `Type` (`RailScheduleConditionType`):
     - `TimeElapsed` — docked for at least `DurationSeconds`
     - `TimeOfDayWindow` — Valheim day fraction (`0.0–1.0`) is within `[DayFractionStart, DayFractionEnd]` (supports wrap-around across midnight, e.g. `0.85 → 0.15`)
     - `OnboardCargoAtLeast` — platform cargo has `>= ThresholdCount` of `ItemPrefabName` (or any item if empty)
     - `OnboardCargoEmpty` — platform cargo has `== 0` of `ItemPrefabName` (or all items if empty)
     - `OnboardCargoFull` — platform cargo `FillRatio >= FillRatioThreshold` (default `0.95f`)
     - `StationSupplyAvailable` — current (or `ReferenceStationId`) station has `AvailableCount >= ThresholdCount` in nearby Supply crates
     - `StationDemandActive` — next stop (or `ReferenceStationId`) station has `UnmetDemandCount >= ThresholdCount` in Demand crates attached to that Station ID
   - `ReferenceStationId` (`string?` — optional override; defaults to current station for Supply, next stop for Demand)
   - `ItemPrefabName` (`string?` — optional; empty = aggregate across all items on `ChannelId`)
   - `ThresholdCount` (`int`, default `1`)
   - `FillRatioThreshold` (`float`, default `0.95f`)
   - `DurationSeconds` (`float`, default `30f`)
   - `DayFractionStart` (`float`, `0..1`) / `DayFractionEnd` (`float`, `0..1`)

### 9.4 Pure C# Scheduler Engine (`RailScheduleEvaluator.cs`)

Invoked by `RailNetworkSimulationCore.ServerStep(...)` on a throttled interval (`ScheduleEvaluationIntervalSeconds`, default `1.0s`), with zero per-frame allocations:

1. **Eligibility Guards**:
   - Skip if `!RailConfig.EnableRailScheduling`, `!car.Schedule.Enabled`, `car.Schedule.ManualOverridePaused`, or `car.Schedule.Stops.Count == 0`.
   - Only evaluate cars that are `RailCarStatus.Docked` (or `Idle` at a valid station).
   - Enforce `ScheduleDispatchCooldownSeconds` since `LastDispatchTicks`.
2. **Dwell & Timeout Tracking**:
   - Record `DockedSinceTicks` when a car transitions to `Docked`.
   - Compute `dockedSeconds = (currentTicks - DockedSinceTicks) / TimeSpan.TicksPerSecond`.
   - If `dockedSeconds < stop.MinDwellSeconds`, update `LastStatusReason` and wait.
3. **Condition Evaluation**:
   - If `stop.RequireLogisticsIdle` is true and `logistics.IsLogisticsAvailable` and any active transfer is in progress on the car, hold unless `MaxDwellSeconds > 0 && dockedSeconds >= MaxDwellSeconds`.
   - Evaluate `stop.Conditions` using `All` (`AND`) or `Any` (`OR`).
   - If an item condition is present while `!logistics.IsLogisticsAvailable`, treat that condition as unsatisfied (never crash or spam-dispatch) and set a clear `LastStatusReason` (`"Logistics system not active"`), while still allowing `MaxDwellSeconds` or `OR` time conditions to proceed.
4. **Target Selection & Dispatch**:
   - **`TimetableLoop`**: Advances `ActiveStopIndex = (ActiveStopIndex + 1) % Stops.Count` and calls `TryDispatchCar(..., isAutoDispatch: true)`.
   - **`DemandShuttle`**: Scans `Stops` (excluding current station) for the first stop whose conditions pass and dispatches there.
   - If `TryDispatchCar` fails due to insufficient Eitr or unreachable route, keep the car docked, record `LastStatusReason = error`, and retry on the next cooldown cycle (allowing the station's Power Network to finish charging the car).
5. **Manual Override Integration**:
   - `StopCar(...)` and manual `TryDispatchCar(..., isAutoDispatch: false)` set `car.Schedule.ManualOverridePaused = true` so the scheduler never overrides a player riding or redirecting the platform. Re-enabling the schedule in `RailUIPanel` clears `ManualOverridePaused`.

### 9.5 RPCs & UI (`RailSystemRPC` + `RailUIPanel`)

- **RPCs (`RailSystemRPC`)**:
  - `RPC_Rail_UpdateCarSchedule(carId, scheduleJson)` — server validates stop station IDs, clamps dwell/cooldown ranges, updates `car.Schedule`, marks `Simulation.IsDirty = true`, and broadcasts snapshot.
  - `RPC_Rail_SetCarScheduleEnabled(carId, enabled)` — quick toggle that also clears `ManualOverridePaused` when enabling.
- **UI (`RailUIPanel`)**:
  - **Car Mode — Schedule Section**:
    - Enable/Pause toggle, Mode selector (`Timetable Loop` / `Demand Shuttle`), Channel ID input, and live status badge (`LastStatusReason` + dwell/timeout countdown).
    - **Stops List**: Ordered rows with station selector, `MinDwell` / `MaxDwell` inputs, `AND` / `OR` toggle, reorder/remove buttons, and **Add Stop** button.
    - **Condition Editor**: Add/remove conditions (`Time Elapsed`, `Time of Day`, `Cargo >= N`, `Cargo Empty`, `Cargo Full`, `Station Supply >= N`, `Station Demand >= N`) with item prefab name & threshold inputs. Shows a subtle info banner if `!IsLogisticsAvailable` (stubbed).
  - **Station Mode — Scheduled Platforms Summary**:
    - Lists platforms whose schedule includes this station, showing their current status and a quick Pause/Resume button.

---

## 10. Phased Implementation Roadmap & Verification

| Phase | Scope | Key Files |
| :--- | :--- | :--- |
| **Phase 1: Pure C# Scheduling Core & Stub Seam** | `IRailLogisticsQueryProvider`, `StubRailLogisticsQueryProvider`, `RailScheduleModels`, `RailScheduleEvaluator`, `RailNetworkSimulationCore` integration, comprehensive NUnit tests (95–100% coverage). | `SharedScripts/RailSystem/Scheduling/*.cs`, `SharedScripts/RailSystem/RailNetworkSimulationCore.cs`, `tests/ValheimVehicles.Tests/RailSystem/RailScheduleEvaluatorTests.cs` |
| **Phase 2: Config, World Persistence & RPCs** | Add scheduling keys to `RailConfig`, wire `RailNetworkController` tick + `dayFraction` provider + `SetLogisticsQueryProvider(...)`, add schedule RPCs in `RailSystemRPC`. | `ValheimVehicles.BepInExConfig/RailConfig.cs`, `ValheimVehicles.Integrations/RailSystem/RailNetworkController.cs`, `ValheimVehicles.RPC/RailSystemRPC.cs` |
| **Phase 3: In-Game uGUI (`RailUIPanel`)** | Add Schedule editor to Car mode and Scheduled Platforms summary to Station mode; add English localization keys. | `ValheimVehicles.UI/RailUIPanel.cs`, `ModTranslations.Shared.cs` |
| **Phase 4: Logistics Adapter Wiring** | Implement read-only `LogisticsRailQueryAdapter : IRailLogisticsQueryProvider` backed by `LogisticsManager.Instance` (already present on `feat/rail-network-system`) and wire it in `RailNetworkController`; add adapter integration tests. | `ValheimVehicles.Integrations/RailSystem/LogisticsRailQueryAdapter.cs`, `ValheimVehicles.Integrations/RailSystem/RailNetworkController.cs` |

### Verification Plan
- **Automated Offline Tests (`.\mod.ps1 test -CoverageDetails`)**:
  - Zero failures across all test projects.
  - **95–100% line coverage** on all new `SharedScripts/RailSystem/Scheduling/*.cs` files, covering:
    - `TimetableLoop` multi-stop cycling, `MinDwellSeconds`, `MaxDwellSeconds` timeout override, and dispatch cooldowns.
    - `TimeOfDayWindow` (normal ranges and midnight wrap-around).
    - `DemandShuttle` dispatch on `StationDemandActive` + `StationSupplyAvailable`, and cargo conditions (`OnboardCargoAtLeast`, `OnboardCargoEmpty`, `OnboardCargoFull`, `RequireLogisticsIdle`).
    - `AND` / `OR` combinators and graceful behavior when `StubRailLogisticsQueryProvider` (`IsLogisticsAvailable == false`) is active.
    - Manual override pause/resume, Eitr recharge retry, unreachable station handling, and `NaN`/negative config clamps.
- **In-Game Smoke Test**:
  - Configure a 2-station and 3-station `TimetableLoop` with time conditions and verify unattended travel across unloaded zones.
  - Verify manual Stop/Dispatch pauses the schedule cleanly and re-enabling resumes it.
