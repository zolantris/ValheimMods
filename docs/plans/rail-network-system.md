# ValheimVehicles — Rail Network System Plan

## 1. Feature Identity & Prefabs

- **Player-Facing Name:** **Eitr Rail** / **Rail Network**
- **Code / Config Namespace:** `ValheimVehicles.SharedScripts.RailSystem` (pure C# simulation & math) + `ValheimVehicles.Integrations.RailSystem` (Unity/Valheim bridges, ZDOs, RPCs, prefabs, UI)
- **Vehicle Variant:** Add `VehicleVariant.Rail` to [VehicleVariants.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Enums/VehicleVariants.cs).

### Prefabs
1. **Rail Station (`ValheimVehicles_RailStation`)**
   - Terminal dock piece placed in the world.
   - Bridges into `PowerSystemClusterManager` as a `PowerConsumer` to charge docked rail cars' onboard Eitr capacitors.
   - Opens the **Rail Network GUI** (name station, spawn a buildable Rail Platform, create/edit lines & poles, dispatch rail cars).
2. **Rail Pylon Tower (`ValheimVehicles_RailPylonTower`)**
   - Waypoint pylon defining the path between two stations.
   - Serves two roles: physical placement/editing marker *and* the lightweight pooled visual mesh (+ optional Eitr guide-beam) dynamically spawned near players/rail cars along active lines.
3. **Rail Controller (`ValheimVehicles_RailController`)**
   - Placed on a Rail Platform (bundled/pre-placed or buildable on rail hulls).
   - Provides **Start / Stop / Continue to Next Station**, **Destination & Route Selector GUI** (usable while riding), and a **Local Wood/Coal Fuel Slot**.
4. **Rail Platform (`ValheimVehicles_RailPlatform`)**
   - Spawned at a Rail Station dock; reuses `VehicleManager` + `VehiclePiecesController` so players can build any custom rail car/tram/train body on top.

---

## 2. High-Level Architecture

Keep all graph math, spline evaluation, passing-height offset, fuel/Eitr calculations, and itinerary resolution in **pure C#** under `SharedScripts` (zero Unity native ICalls, targeting 95–100% NUnit coverage), mirroring the `PowerSystemSimulator` + `PowerNetworkControllerIntegration` split.

```mermaid
flowchart TD
    subgraph PureCSharp["Pure C# Simulation (SharedScripts — 95%+ NUnit Tested)"]
        Graph["RailNetworkGraph (Stations, Bi-Dir Lines, Dijkstra)"]
        Spline["RailSplineEvaluator (Arc-Length Polyline / Catmull-Rom)"]
        Passing["RailPassingResolver (Deterministic Vertical Clearance)"]
        Fuel["RailPowerAndFuelModel (Wood Local + Eitr Capacitor)"]
        State["RailCarMotionState (StartTick, Speed, Leg Index, Direction)"]
    end

    subgraph ServerAuth["Server Source of Truth (ValheimVehicles.Integrations)"]
        NetCtrl["RailNetworkController (Update Tick, ZDO + RPC Sync)"]
        PowerBridge["PowerSystemClusterManager Bridge (Station Eitr Charge)"]
    end

    subgraph ClientRuntime["Client Runtime"]
        Hull["VehicleManager + VehicleMovementController (Kinematic Bypass)"]
        PolePool["RailVisualPolePool (Proximity Temp Poles & Beams)"]
        MapPins["MapPinSync Extension (Stations, Colored Lines, Live Cars)"]
        GUI["RailUIPanel (SwivelUIHelpers — Station & On-Rail)"]
    end

    NetCtrl --> Graph
    NetCtrl --> Fuel
    NetCtrl --> PowerBridge
    NetCtrl -->|"Infrequent RPC / ZDO Sync"| Hull
    NetCtrl -->|"Route & Car Snapshots"| MapPins
    NetCtrl -->|"Active Route Waypoints"| PolePool
    Hull --> Spline
    Hull --> Passing
    Hull --> State
    GUI -->|"Dispatch / Edit RPCs"| NetCtrl
```

---

## 3. Server-Authoritative Network & Unloaded Zones

Valheim unloads scene `GameObject`s outside active player zones (~64×64m). To keep rail cars moving reliably across entire continents:

1. **Server Source of Truth (`RailNetworkController`)**
   - Mirrors [PowerNetworkControllerIntegration.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/PowerNetworkControllerIntegration.cs): ticks in `Update()` on the server/host (never `FixedUpdate()`).
   - Persists Stations, Lines (edges + ordered pole `Vector3[]`), and Rail Car itineraries in ZDOs / `ZdoWatchController` and broadcasts deltas via `RPCManager`.
2. **Infrequent Resync (Time-Based Sync)**
   - Extends [SwivelMotionStateTracker.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/SwivelMotionStateTracker.cs) using `ZNet.instance.GetTime().Ticks`.
   - Server syncs a rail car's state **only on discrete events**:
     - Departure from a station
     - Arrival / stop at a station
     - Manual Stop / Resume / Reverse
     - Route/pole edit or fuel exhaustion
     - Periodic low-frequency ZDO position heartbeat (e.g., every 3–5s or on zone-boundary crossing) while in unloaded zones so map pins stay accurate and players walking into a zone spawn the car at its exact live position.
3. **Dynamic Pylon Towers (Req #2, #3, #6)**
   - A line between two stations requires at least `RailConfig.MinPylonTowersPerLine` (default `2`) poles and enforces `RailConfig.MaxPoleSpacing` (default `120m`) so lines trace real biome paths.
   - Lines can be created/edited either by placing **Rail Pylon Towers** in the world or by adding/nudging waypoints in the **Rail Station GUI**.
   - `RailVisualPolePool` spawns/despawns temporary visual pole & glowing Eitr guide-rail prefabs on clients only within `RailConfig.VisualPoleRenderRadius` of the local player or an active rail car—avoiding ZDO bloat across long routes.

---

## 4. Deterministic Motion, Orientation & Passing

1. **Physics Bypass in `VehicleMovementController`**
   - When `Manager.IsRailVehicle` is true:
     - `m_body.isKinematic = true` at all times.
     - Early-return before buoyancy, water edge forces, sail forces, and land-wheel raycasts in [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleMovementController.cs).
     - Move the hull via `RailCarMovementDriver` evaluating `RailSplineEvaluator.Evaluate(arcDistance)` at `ZNet.instance.GetTime()`.
     - Keep `VehiclePiecesController` piece parenting and onboard player anchoring active so players can walk around on moving rail cars smoothly.
2. **Level Orientation (Gondola / Monorail Style)**
   - Keep `Pitch = 0°` and `Roll = 0°` at all times; rotate smoothly on **Yaw only** to face the horizontal tangent of the spline (with configurable yaw smoothing). Players never slide off when climbing steep Mountain or Mistlands terrain.
3. **Oncoming Rail Car Passing (Req #11)**
   - Every bi-directional line has a canonical direction (`StationA.Id < StationB.Id` = `Forward`, opposite = `Reverse`).
   - When two cars occupy the same line moving in opposite directions within an encounter window `D_pass`:
     - The `Forward` car smoothly eases **upward** (`SmoothStep`) by `+(maxCarHeight + RailConfig.PassingVerticalClearance)` and eases back down after clearing.
     - The `Reverse` car stays on the baseline guideway (preventing downward terrain clipping).
   - Purely deterministic from `(lineId, progress, direction)`—all clients compute the exact same pass with zero collision physics.

---

## 5. Multi-Hop Routing & Shortest-Time Resolver (Req #5, #8, #9, #10)

- **Graph Representation:** Undirected (bi-directional) weighted graph of `RailStationNode`s and `RailLineEdge`s.
- **Edge Weight:** `LineArcLength / EffectiveSpeed + StationDwellSeconds`.
- **Shortest-Time Pathfinding:** Dijkstra's algorithm computes the fastest itinerary from `CurrentStation` to `TargetStation`:
  - `Base 1 → Base 3` resolves to `[Base 1 → Base 2, Base 2 → Base 3]` if no direct line exists.
  - `Base 1 → Base 4` takes the direct line if one exists and is faster than multi-hop.
- **GUI Preview:** Shows the full hop-by-hop itinerary and estimated travel time (ETA) before dispatching.

---

## 6. Two-Tier Fuel & Eitr Power Model (Req #12)

| Mode | Energy Source | Capabilities |
| :--- | :--- | :--- |
| **Local / Manual Travel** | **Wood / Coal** in the Rail Controller's local firebox (all wood types accepted with configurable fuel values) | Player aboard can travel point-to-point (Start / Stop / Next Station). |
| **Automated / Remote Network Travel** | **Onboard Eitr Capacitor**, topped up automatically while docked at any **Rail Station** connected to a powered Eitr `PowerNetwork` (generators + storage) | Full automated multi-hop itineraries, remote dispatch from stations, and unattended travel across unpowered wilderness. |
| **Config Overrides** | `RailConfig.RequireEitrForAutoTravel` (default `true`), `RailConfig.RequireFuel` (default `true`) | Allows servers or early-game testing to bypass Eitr/fuel gates, matching `PowerSystemConfig.LandVehicle_DoNotRequirePower`. |

> [!TIP]
> Reusing `PowerConsumerData` on the Rail Station means existing Eitr generators, pylons, and power storage batteries automatically show Rail Station charging demand in the existing Power Network HUD.

---

## 7. World Map Pins & Rail GUI (Req #7, #8)

- **Map Visualization ([MapPinSync.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Components/MapPinSync.cs)):**
  - **Station Pins:** Named terminal icons.
  - **Route Pins:** Spaced waypoint icons along each connected line, each line assigned a distinct deterministic/customizable color so overlapping loops (`Base 1 ↔ Base 2` vs `Base 2 ↔ Base 3`) are easy to read.
  - **Live Rail Car Pins:** Moving icons updated from synced ZDO positions.
  - Toggleable via `RailConfig.ShowRoutesOnMap` and `RailConfig.ShowRailCarsOnMap`.
- **Rail GUI (`SwivelUIHelpers` / `SwivelUIPanelComponent` pattern):**
  - **Station View:** Rename station, spawn Rail Platform, view/add/edit connected lines & pylon towers, view Eitr charging status, remotely call/dispatch cars.
  - **On-Rail Controller View (usable while riding):** Start / Stop / Continue / Reverse, pick any reachable station, preview shortest-time hops & ETA, inspect local wood fuel & Eitr capacitor charge.

---

## 8. Dedicated Configuration (`RailConfig.cs`)

New `BepInExBaseConfig<RailConfig>` under `ValheimVehicles.BepInExConfig`:
- **Network & Poles:** `MinPylonTowersPerLine` (default `2`), `MaxPoleSpacing` (default `120f`), `VisualPoleRenderRadius` (default `120f`), `EnableGuideBeams` (default `true`).
- **Motion & Passing:** `DefaultRailSpeed` (default `12f`), `StationDwellSeconds` (default `5f`), `PassingVerticalClearance` (default `6f`), `PassingEncounterDistance` (default `40f`), `YawTurnSpeed` (default `90f`).
- **Power & Fuel:** `RequireFuel` (default `true`), `RequireEitrForAutoTravel` (default `true`), `OnboardEitrCapacity` (default `500f`), `StationChargeRatePerSecond` (default `25f`), `EitrCostPerMeter` (default `0.1f`), `WoodFuelPerMeter` (default `0.05f`).
- **Map & Sync:** `ShowRoutesOnMap` (default `true`), `ShowRailCarsOnMap` (default `true`), `UnloadedZoneSyncIntervalSeconds` (default `4f`).

---

## 9. Phased Implementation Roadmap & Verification

1. **Phase 1 — Pure C# Rail Core & Tests (`SharedScripts.RailSystem` + `tests/ValheimVehicles.Tests/RailSystem/`)**
   - Implement `RailNetworkGraph` (stations, bi-directional edges, pole validation, Dijkstra shortest-time resolver).
   - Implement `RailSplineEvaluator` (arc-length parameterization, yaw-only level orientation).
   - Implement `RailPassingResolver` (deterministic upward clearance for oncoming cars).
   - Implement `RailPowerAndFuelModel` (wood local fuel + Eitr capacitor charging/consumption + overrides).
   - **Gate:** `.\mod.ps1 test -CoverageDetails` with 95–100% line coverage across all new files.
2. **Phase 2 — Config, Vehicle Variant & Kinematic Physics Bypass**
   - Add `RailConfig`, `VehicleVariant.Rail`, and kinematic early-return path in `VehicleMovementController` + `RailCarMovementDriver`.
   - Unit test movement driver state transitions and config bindings.
3. **Phase 3 — Server Network Controller, ZDO/RPC Sync & Power Integration**
   - Implement `RailNetworkController`, `RailSystemRPC`, ZDO persistence for stations/lines/cars, unloaded-zone advancement, and `PowerSystemClusterManager` station charging bridge.
4. **Phase 4 — Prefabs, Proximity Visual Pole Pool & World Map Pins**
   - Register the 4 prefabs (`RailStation`, `RailPylonTower`, `RailController`, `RailPlatform`).
   - Build `RailVisualPolePool` for dynamic temp pole/beam spawning.
   - Extend `MapPinSync` for stations, per-route colored line icons, and live rail car pins.
5. **Phase 5 — Station & On-Rail GUI + Localization**
   - Build `RailUIPanel` using `SwivelUIHelpers` for both Station and On-Rail Controller views.
   - Add English localization keys and run `sync-translations` if needed.
   - Final full `.\mod.ps1 test -CoverageDetails` pass (zero failures, ≥95% coverage on all changed files) and in-game multiplayer smoke test.
