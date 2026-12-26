# Vehicle Waypoint & Autopilot System — Technical Specification & Implementation Plan

## Goal

Add a **Vehicle Waypoint & Autopilot System** enabling **Water/Raft (`VehicleVariant.Water`, `Sub`)**, **Land (`VehicleVariant.Land`)**, and **Air (`VehicleVariant.Air`)** vehicles to self-navigate to player-placed map waypoints and travel between **Vehicle / Rail Stations** using terrain-validated pathfinding. Active waypoint journeys run on a **server-authoritative, deterministic kinematic timeline** synchronized across all peers—delivering `VehicleRails`-grade multiplayer stability (eliminating non-owner jitter, rubber-banding, and ownership desyncs) while simulating unloaded-zone travel cleanly.

> **Source Plan**: [vehicle-waypoint-system.md](./vehicle-waypoint-system.md)

---

## Architecture Overview

Following the repository's modular architecture (`VehicleCore`, `VehicleRails`, `VehicleLand`, `ValheimRAFT`, and `ModUtils`), all pure pathfinding, terrain reachability validation, air-arc clearance math, arc-length spline evaluation, deterministic timeline playback, and shared scheduling logic live in pure **C# 9.0** (`SharedScripts/`, block-scoped namespaces), while Unity/Valheim runtime drivers, RPCs, ZDO persistence, and uGUI map overlays live in `VehicleCore` (with soft-dependency bridges via `ModUtils` for `VehicleRails`, `VehicleLogistics`, and `PowerSystem`).

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/)"]
        Sched["SharedScripts/Scheduling/\n(VehicleScheduleModels, VehicleScheduleEvaluator)"]
        Models["Waypoints/WaypointModels & Constants"]
        Terrain["Waypoints/ITerrainHeightSampler\n& WaypointReachabilityCore"]
        Pathfinder["Waypoints/WaypointPathfinderCore\n(Water A*, Land A*, Air Arc)"]
        Spline["Waypoints/WaypointSplineEvaluator\n& WaypointMotionTimeline"]
        Codec["Waypoints/WaypointRouteCodec"]
        ListCore["Waypoints/WaypointListCore"]
    end

    subgraph Core["VehicleCore Runtime (src/VehicleCore/)"]
        Config["WaypointConfig (ServerSync)"]
        Sim["WaypointSimulationController\n(Server-Authoritative Unloaded + Loaded Sim)"]
        Driver["WaypointMovementDriver\n(Deterministic Kinematic Pose + Clock)"]
        ZSync["VehicleZSyncTransform\n(Kinematic Autopilot Bypass)"]
        RPC["WaypointRPC"]
        MapBase["WorldMapTextureLoader\n& InteractiveWorldMapOverlayBase"]
        MapUI["VehicleWaypointMapOverlay"]
        PanelUI["VehicleWaypointUIPanel\n& VehicleUIPanel Integration"]
        Steering["SteeringWheelComponent\n(Manual Override / Handoff)"]
    end

    subgraph SoftDeps["Optional Soft Dependencies (via ModUtils)"]
        Rails["VehicleRails (IRailNetworkService)\nStation Poses & Shared Scheduling"]
        Logistics["VehicleLogistics (ILogisticsBridge)\nCargo Schedule Conditions"]
        Power["PowerSystem (IPowerService)\nOptional Autopilot Power/Fuel Draw"]
    end

    MapUI --> MapBase
    MapUI --> Pathfinder
    PanelUI --> ListCore
    PanelUI --> RPC
    RPC --> Sim
    Sim --> Pathfinder
    Sim --> Spline
    Sim --> Sched
    Sim --> Codec
    Pathfinder --> Terrain
    Driver --> Spline
    Driver --> ZSync
    Steering --> RPC
    Sim -.->|"IRailNetworkService"| Rails
    Sched -.->|"ILogisticsBridge"| Logistics
    Sim -.->|"IPowerService"| Power
```

### Key Design Decisions

#### 1. Shared Scheduling vs. Duplicated Scheduling (Architecture Trade-off)

The source plan notes two architectural paths for scheduling:
- **Option A (Recommended — Shared Lazy-Initialized Scheduling Core)**: Extract the pure C# scheduling data models and evaluation engine currently under `SharedScripts/RailSystem/Scheduling/` (`RailScheduleModels.cs`, `RailScheduleEvaluator.cs`, `IRailLogisticsQueryProvider.cs`) into a shared pure-C# 9.0 folder `SharedScripts/Scheduling/` (`VehicleScheduleModels.cs`, `VehicleScheduleEvaluator.cs`, `IVehicleLogisticsQueryProvider.cs`), referenced by `VehicleCore` and reused by `VehicleRails` (with thin type aliases/adapters in `VehicleRails` so existing serialized rail schedules remain 100% backward-compatible).
  - **Lazy initialization**: Runtime scheduling loops only allocate and tick when **either** `VehicleRails` scheduling or `WaypointConfig.EnableWaypointSystem` is active—zero overhead when neither is used.
  - **No duplication**: Complies with the repository's reuse standard and guarantees timetable loops, demand shuttles, cargo conditions (`OnboardCargoAtLeast`, `OnboardCargoEmpty`, `OnboardCargoFull`, `StationSupplyAvailable`, `StationDemandActive`), dwell timers, and dispatch cooldowns behave identically across Rail Cars, Water Rafts, Land Vehicles, and Airships.
- **Option B (Fallback — Isolated Waypoint Scheduling)**: Keep `RailSystem/Scheduling/` untouched and implement a separate `WaypointScheduleEvaluator` in `SharedScripts/Waypoints/`. Only choose this if schedule semantics diverge drastically from rail stops; otherwise it duplicates ~700 lines of tested scheduling logic and creates maintenance drift.

**Decision**: Proceed with **Option A** for pure C# scheduling + shared `WorldMapTextureLoader` / `InteractiveWorldMapOverlayBase`, while keeping **waypoint pathfinding, terrain validation, and free-space kinematic playback** cleanly separated from `RailNetworkSimulationCore` so running `VehicleRails` + Waypoints together has zero state or ZDO conflicts.

#### 2. Deterministic Kinematic Synchronization (Rail-Grade Multiplayer Stability)
- Dynamic physics sync (`VehicleZSyncTransform` owner simulation + non-owner Cubic Hermite buffering) can still exhibit jitter or ownership handoff pops on high-latency or multi-peer sessions.
- While a vehicle has an **active Waypoint Autopilot leg**, it switches to the same proven model as `RailCarMovementDriver`:
  - The server validates and compiles the route into an immutable, arc-length-parameterized spline (`WaypointRouteSpline`) stamped with `RouteRevision`, `DepartureTicks`, `CruiseSpeed`, and `TotalLength`.
  - Every peer (owner and non-owners alike) evaluates the exact same deterministic `pose = WaypointMotionTimeline.Evaluate(spline, smoothedServerTicks)` in `FixedUpdate` using a `SmoothedNetworkClock` (immune to `ZNet.RPC_NetTime` 2.0s jumps, matching `RailSmoothedClock`).
  - Both the root `Rigidbody` and `VehiclePiecesController.m_localRigidbody` move atomically via `Rigidbody.Move` with `isKinematic = true` and `RigidbodyInterpolation.Interpolate`, completely eliminating non-owner jitter and client-vs-server drift.
- When the vehicle arrives, is paused, or a player takes manual control at the helm (`SteeringWheelComponent`), the server transitions the vehicle cleanly back to normal `VehicleZSyncTransform` dynamic physics ownership.

#### 3. Server-Authoritative Validation & Unloaded-Zone Simulation
- All pathfinding validation, route acceptance/rejection, and schedule dispatch decisions run on the server (`ZNet.instance.IsServer()`). Clients may run a fast local preview on the map overlay, but the server re-validates before committing any route.
- Like `RailNetworkSimulationCore` + `RailTrackedZdoSyncController`, `WaypointSimulationController` advances active waypoint vehicles in unloaded zones by periodically updating their ZDO position/rotation (`ValheimVehicles_WaypointState` + `ZDO.SetPosition` / `SetRotation`), so cross-world voyages complete reliably even with no players nearby.

#### 4. WorldMap Force-Load Fix for Cloned Map Overlays
- Valheim's `Minimap` lazily generates `m_mapTexture`, `m_forestMaskTexture`, `m_heightTexture`, and `m_fogTexture`, and only binds/initializes `m_mapImageLarge.material` shader properties after the vanilla large world map has been opened at least once—causing cloned `RawImage` maps to render **empty/blank** on fresh sessions.
- Extract and harden the warmup logic from `RailInteractiveMapOverlay.EnsureMinimapTexturesLoaded` into a reusable `VehicleCore` service (`WorldMapTextureLoader` + `InteractiveWorldMapOverlayBase`) shared by both `RailInteractiveMapOverlay` and `VehicleWaypointMapOverlay`.

---

## Core Design

### 1. Vehicle Navigation Modes & Reachability Rules (`WaypointPathfinderCore`)

Every path request specifies `(VehiclePersistentId, VehicleVariant, VehicleHalfExtents, StartPose, TargetPointOrStation, AirAltitudeMode)`. All terrain queries go through a pure C# `ITerrainHeightSampler` interface so the entire pathfinder is 100% deterministic and unit-testable without Unity scenes.

| Vehicle Variant | Navigable Domain | Hard Rejection Conditions | Vertical Profile |
|---|---|---|---|
| **Water / Raft** (`Water`, `Sub`) | Navigable water only (`waterLevel - groundHeight >= draft + WaterClearanceMargin`) | Destination on land; enclosed inland lake/pond with no continuous water channel; channel narrower than inflated vehicle beam (`halfWidth + ShorelineMargin`); path exceeds `MaxRouteDistanceMeters` | Locked to `waterLevel + floatationOffset` (or configured submerge depth for `Sub`, clamped above seafloor) |
| **Land** (`Land`) | Continuous walkable/drivable land (`groundHeight >= waterLevel - MaxFordDepth` and segment slope `<= MaxLandSlopeDegrees`) | Destination in deep water; separated by ocean/river deeper than `MaxFordDepth`; blocked by unnavigable cliff wall (`> MaxLandSlopeDegrees`) with no detour within search budget | Tracks `groundHeight + chassisClearance`, vertically smoothed (`pitch`/`roll` level or gently clamped like `RailSplineEvaluator`) |
| **Air** (`Air`, or flying-capable `All`/Raft with flight enabled) | Full 3D airspace above terrain, water, and obstacles | Destination outside world radius (`> WorldBoundaryRadius`, ~`10,200m`), non-finite coordinates, or flight disabled on vehicle | Target altitude = **Current Flight Height** OR **Final Destination Height**; arcs smoothly over every terrain peak and obstacle along the corridor |

#### A. Water Vehicle Reachability & Pathfinding (Rejecting Enclosed Lakes)
- **Why straight-line checks fail**: A raft in the ocean told to travel to a point inside an inland lake has water at both start and end, yet cannot reach it without crossing land.
- **Solution — Multi-Resolution Water A\* with Connectivity Proof**:
  1. **Endpoint Pre-Check**: Verify both `start` and `target` satisfy `IsNavigableWater(x, z, requiredDepth, beamRadius)`. If `target` is on land or too shallow, immediately reject with `DestinationOnLand` or `InsufficientWaterDepth`.
  2. **Coarse-to-Fine Grid A\***:
     - Run A\* on a navigable water grid (default cell size `32m` for long routes `> 500m`, `12m` for short/coastal routes, configurable) with octile distance heuristic and **beam-clearance sampling** (checking center + 4/8 perimeter offsets at `vehicleHalfWidth + ShorelineMargin` so wide rafts never scrape shorelines).
     - If the open set exhausts without reaching the target cell, connectivity is mathematically disproved → reject with `WaypointRejectionReason.UnreachableEnclosedWater` (*"Error: Destination cannot be reached by water (blocked by land or enclosed lake)."*).
     - If the node budget (`MaxPathfinderNodes`, default `25,000`) is exceeded, reject cleanly with `WaypointRejectionReason.PathSearchBudgetExceeded` rather than freezing the main thread.
  3. **Path Smoothing with Water Re-Validation**:
     - Apply line-of-sight string-pulling (`Theta*`-style shortcutting) where a shortcut segment `A → C` is accepted **only** if densely sampled points (`every 4m` with beam-clearance checks) remain strictly in navigable water.
     - Fit an arc-length-parameterized spline (`WaypointSplineEvaluator`) and verify every baked spline sample passes `IsNavigableWater`; if any Catmull-Rom overshoot touches land, automatically tighten tension / insert guard knots until 100% water-safe.

#### B. Land Vehicle Reachability & Pathfinding
- Uses the same multi-resolution A\* engine parameterized with a `LandTraversabilityRule`:
  - Cell is traversable iff `groundHeight >= waterLevel - MaxFordDepth` (default `0.75m` shallow ford) and transition slope `atan2(|hB - hA|, horizDist) <= MaxLandSlopeDegrees` (default `32°`, configurable).
  - Applies vehicle half-width footprint checks so wide land vehicles route around steep embankments and boulders.
  - Rejects unreachable islands or cliff-walled plateaus with `WaypointRejectionReason.UnreachableByLand` / `WaypointRejectionReason.SlopeTooSteep`.
  - Connects cleanly to **Vehicle / Rail Stations** (using `IRailNetworkService.TryGetStationPose` when `VehicleRails` is installed, or `VehicleStation` ZDOs in `VehicleCore`), allowing land vehicles and rafts to travel between stations without requiring physical rail lines.

#### C. Air Vehicle Altitude Selection & Obstacle/Terrain Arcing
- **Waypoint Target Altitude (`AirWaypointAltitudeMode`)**:
  - `KeepCurrentHeight` (default for free map pins): target `y = max(start.y, terrainAtTarget + AirClearanceMargin)`.
  - `MatchDestinationHeight` (default when targeting a Station or explicit elevation pin): target `y = max(destination.y, terrainAtTarget + AirClearanceMargin)`.
  - Players can toggle the altitude mode per waypoint or globally in the Waypoint Map UI.
- **Terrain & Obstacle Arc Generator (`WaypointAirArcPlanner`)**:
  1. Sample the horizontal corridor from `start` to `end` at `AirSampleSpacingMeters` (default `8m`), checking center + left/right lateral offsets (`±(vehicleHalfWidth + AirLateralMargin)`) against:
     - `ITerrainHeightSampler.SampleGroundHeight(x, z)` (covers unloaded zones anywhere in the world via `WorldGenerator.instance.GetHeight`).
     - `waterLevel + AirWaterClearanceMargin`.
     - Any known loaded obstacle `Bounds` (`RailObstacleSnapshot` / structure colliders / Mistlands & Ashlands rock spires) expanded by `vehicleHalfExtents + AirObstacleClearance`.
  2. Build the **minimum safe altitude envelope** `minY[i]` at every corridor sample `i`.
  3. Apply a **bidirectional climb/descent slope pass** (`maxClimbSlope = tan(MaxAirClimbAngleDegrees)`, default `25°`):
     - Backward pass (`i = n-2 .. 0`): `envelope[i] = max(envelope[i], envelope[i+1] - stepDist * maxClimbSlope)` — guarantees the airship begins climbing *before* reaching a mountain or spire.
     - Forward pass (`i = 1 .. n-1`): `envelope[i] = max(envelope[i], envelope[i-1] - stepDist * maxDescentSlope)` — guarantees smooth, realistic descent after clearing a peak.
  4. Apply a light Savitzky-Golay / moving-maximum smoothing pass that **never lowers** any sample below `minY[i]`, producing a graceful, collision-free arc from `start.y` over all intervening terrain/obstacles to the final height.

---

### 2. WorldMap Force-Load Fix & Interactive Waypoint Map Overlay

#### A. Fixing Blank / Empty Cloned World Maps (`WorldMapTextureLoader`)
- **Root Cause**: When a mod creates a cloned `RawImage` map overlay using `Minimap.instance.m_mapTexture` before the player has pressed `M` to open Valheim's large world map, one or more of the following are uninitialized:
  1. `Minimap.instance.m_hasGenerated` is `false` → `m_mapTexture` is blank/default.
  2. `Minimap.instance.m_fogTexture` (explored areas) has not been loaded via `LoadMapData()` or uploaded (`Apply()`).
  3. `Minimap.instance.m_mapImageLarge.material` shader properties (`_MainTex`, `_MaskTex`, `_HeightTex`, `_FogTex`) have not been populated because `m_largeRoot` was never activated.
- **Fix (`src/VehicleCore/ValheimVehicles.UI/WorldMapTextureLoader.cs`)**:
  1. Ensure `WorldGenerator.instance != null` and `Minimap.instance != null`.
  2. If `!minimap.m_hasGenerated`, force `TryLoadMinimapTextureData(ZNet.m_world.m_seed)` with fallback to `minimap.GenerateWorldMap()`, followed by `minimap.LoadMapData()` and `minimap.m_hasGenerated = true`.
  3. Perform the single-frame `Minimap.MapMode.Large` warmup (`SetMapMode(Large)` → `CenterMap(centerPos)` → `Canvas.ForceUpdateCanvases()` → `finally` restore previous mode & player center) once per `Minimap` instance so there is zero visible flicker.
  4. Clone `minimap.m_mapImageLarge.material` (falling back to `m_mapImageSmall.material`) and explicitly bind `_MainTex = m_mapTexture`, `_MaskTex = m_forestMaskTexture`, `_HeightTex = m_heightTexture`, and `_FogTex = m_fogTexture` (optionally respecting `WaypointConfig.RevealUnexploredMapInWaypointOverlay` / vanilla fog of war).
  5. Refactor `RailInteractiveMapOverlay` to use this exact shared `WorldMapTextureLoader` and `InteractiveWorldMapOverlayBase` (pan, zoom, UV ↔ World coordinate projection via `WorldMapProjectionCore`, strict Z-layering, resizable panel, `ESC`/`JoyButtonB` close, `PanelInputBlockPolicy`).

#### B. Vehicle Waypoint Map Overlay (`VehicleWaypointMapOverlay`)
- **Entry Points**:
  - **Steering Wheel / Helm** (`SteeringWheelComponent` interaction or hotkey while piloting) → opens `VehicleWaypointMapOverlay` centered on the current vehicle.
  - **Vehicle Config UI (`VehicleUIPanel`)** → new **"Waypoints / Autopilot"** tab (or button launching the map overlay + route list).
  - **Vehicle Station UI (`VehicleStationUIPanel`)** → dispatch compatible docked/nearby Water, Land, or Air vehicles to another Station or Waypoint.
- **Map Interactions**:
  - **Left-Click on Map**: Place a waypoint marker (or append a stop in Multi-Stop Route mode). Immediately previews validation:
    - **Valid**: Draws smooth green/cyan route polyline with distance, ETA, and altitude profile summary (for Air).
    - **Rejected**: Flashes red marker with rejection reason toast (e.g. `"Error: Water vehicle cannot reach enclosed lake."`).
  - **Click a Station Icon**: Snaps waypoint to that Vehicle/Rail Station's approach/dock pose (`IRailNetworkService.TryGetStationPose` or `VehicleStation` ZDO), enabling seamless travel between rail stations and free-world waypoints.
  - **Right-Click / Remove**: Delete a waypoint marker from the pending route.
  - **Air Altitude Selector** (visible only for Air-capable vehicles): Toggle `Current Height` vs `Final Height` (with optional custom altitude slider clamped to `[MinAirClearance, MaxAirAltitude]`).
  - **Toolbar Controls**: `Go Now` (start autopilot), `Pause / Resume`, `Cancel Route`, `Loop Route`, `Schedule Settings`, `Save Route Preset`.

#### C. Waypoint Route & Schedule List Panel (`VehicleWaypointUIPanel`)
- Follows `.agents/rules/ui-panels.md`:
  - Reuses `VehicleGuiListComponent`, `GuiListState` (reset via `state.Reset(sortAscending: true)` on open/close), and `GuiListFilterCore` (via `WaypointListCore`).
  - Searchable list of **Stations & Saved Waypoints** with default sort `Distance (ASC — closest first)`, explicit `↑`/`↓` toggle, deterministic tie-breaking (`Name`, `Id`), and right-aligned primary actions (`Set Destination`, `Add Stop`, `Remove`).
  - Bottom toast/status bar: errors formatted as `"Error: <reason>"` in red; saves formatted as `"Saved"` in green (`#if DEBUG` detail only).
  - All user-facing strings localized via `ModTranslations` (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json` — **English JSON only**).

---

### 3. Deterministic Motion Timeline, Multiplayer Sync & ZDO Persistence

#### A. ZDO Keys (Canonical `ValheimVehicles_` Prefix)
Added to `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`:

| Constant | ZDO Key String | Type | Purpose |
|---|---|---|---|
| `WaypointRouteData` | `ValheimVehicles_WaypointRouteData` | `string` (compact JSON / base64) | Serialized active `WaypointRoutePlan` (control knots, variant, altitude mode, total length, revision) |
| `WaypointState` | `ValheimVehicles_WaypointState` | `string` (compact JSON) | Active `WaypointAutopilotState` (`Status`, `RouteRevision`, `DepartureTicks`, `StopProgressDistance`, `CruiseSpeed`, `CurrentLegIndex`, `LoopEnabled`) |
| `WaypointSchedule` | `ValheimVehicles_WaypointSchedule` | `string` (JSON) | Optional shared `VehicleSchedule` (timetable loop / demand shuttle stops, dwell timers, logistics conditions) |

#### B. Kinematic Pose Execution (`WaypointMovementDriver`)
- Attached to `VehicleManager` vehicles (or activated on-demand when a waypoint route starts).
- **When `Status == WaypointStatus.Moving` (or `Aligning` / `Docking`)**:
  - `VehicleZSyncTransform` checks `IsWaypointAutopilotActive()` (alongside `IsRailVehicle()`) and yields transform control so there is **zero conflict** between dynamic physics sync and deterministic waypoint playback.
  - `WaypointMovementDriver.FixedUpdate()` computes:
    1. `currentTicks = _smoothedClock.GetSmoothedServerTicks()` (eliminates `ZNet.RPC_NetTime` jitter).
    2. `progressDist = WaypointMotionTimeline.ComputeProgressDistance(state, currentTicks, out hasArrived)`.
    3. `spline.EvaluateAtDistance(progressDist, out pos, out tangent)`.
    4. Smooth yaw rotation toward `tangent` (`YawSmoothingSeconds`, pitch/roll = `0` for rider stability on water/land/air, optional gentle banking toggle disabled by default).
    5. Atomically moves root `m_syncRigidbody` and `VehiclePiecesController.m_localRigidbody` via `Rigidbody.Move(pos, rot)` with `isKinematic = true` and `RigidbodyInterpolation.Interpolate` (reusing the exact atomic move contract used by `RailCarMovementDriver` / `VehicleZSyncTransform`).
  - **Owner ZDO Heartbeat**: The authoritative server (or zone owner) stamps the vehicle ZDO's canonical position/rotation at a low cadence (`1 Hz` or on state transitions) so minimap pins, `ZDOMan` zone tracking, and late-joining peers always stay aligned.
- **Unloaded Zone Simulation (`WaypointSimulationController`)**:
  - Server maintains an in-memory dictionary of active autopilot vehicles keyed by `VehiclePersistentId` (`ZdoWatchController`).
  - On a staggered server tick (`0.5s`–`1.0s`), for any active vehicle whose Unity `GameObject` is **not** currently loaded in any peer's active zone, the server evaluates `WaypointMotionTimeline` and updates the vehicle's ZDO position/rotation directly (`zdo.SetPosition(pos)`, `zdo.SetRotation(rot)`), advancing legs and triggering arrival/schedule dwell states automatically.
- **Arrival, Pause & Manual Override**:
  - **On Arrival**: Server marks `Status = WaypointStatus.Arrived` (or advances to next stop / starts schedule dwell timer), syncs final pose, optionally engages anchor (`VehicleAnchorState`), and restores normal dynamic physics (`isKinematic = false` for owner).
  - **Manual Override**: If a player takes the steering wheel (`SteeringWheelComponent`) and applies throttle/rudder input (when `WaypointConfig.CancelAutopilotOnManualSteer` is `true`), client sends `RPC_Waypoint_Cancel(vehiclePersistentId)` and seamlessly regains dynamic control.
  - **Obstacle / World-Edge Safety Guard**: In loaded zones, an optional low-frequency non-alloc `Physics.OverlapBoxNonAlloc` / forward sweep checks for newly player-built structures blocking the path; if blocked, the vehicle halts safely (`Status = WaypointStatus.Blocked`) and notifies nearby riders rather than clipping through a player base.

#### C. Server-Authoritative RPCs (`src/VehicleCore/ValheimVehicles.RPC/WaypointRPC.cs`)
- `RPC_Waypoint_RequestRoute(vehiclePersistentId, targetPointsJson, airAltitudeMode, loopEnabled)` — Client → Server: validates permissions, vehicle variant, reachability, and builds spline.
- `RPC_Waypoint_RouteResult(vehiclePersistentId, accepted, rejectionReason, routeDataJson, stateJson)` — Server → Requesting Client (and broadcast to peers on acceptance).
- `RPC_Waypoint_SetControl(vehiclePersistentId, action: Pause | Resume | Cancel | SkipLeg)` — Client → Server → Broadcast.
- `RPC_Waypoint_SyncSchedule(vehiclePersistentId, scheduleJson)` — Client → Server → Broadcast.
- `RPC_Waypoint_RequestFullSync()` — Late-joining Client → Server: returns active waypoint routes for map rendering and immediate kinematic sync.

---

### 4. Configuration (`WaypointConfig`)

Create `src/VehicleCore/ValheimVehicles.BepInExConfig/WaypointConfig.cs` (`BepInExBaseConfig<WaypointConfig>`) and **wire `WaypointConfig.BindConfig(Config, ModConfigSync)` in `src/VehicleCore/ValheimVehiclesPlugin.cs`** (ServerSync `IsAdminOnly` for gameplay/balance settings, client-local for map UI preferences):

| Config Key | Type | Default | Description |
|---|---|---|---|
| `EnableWaypointSystem` | `bool` | `true` | Master toggle for vehicle waypoint autopilot & lazy scheduler init |
| `MaxRouteDistanceMeters` | `float` | `6000f` | Maximum single-leg route length (`<= 0` = unlimited) |
| `MaxPathfinderNodes` | `int` | `25000` | Node expansion cap per pathfinding request to bound CPU usage |
| `WaterPathGridSizeMeters` | `float` | `24f` | Coarse A\* grid cell size for Water/Raft pathfinding |
| `WaterDraftClearanceMeters` | `float` | `1.5f` | Extra water depth margin below vehicle draft |
| `WaterShorelineMarginMeters` | `float` | `4.0f` | Lateral clearance from shorelines for Water/Raft hulls |
| `LandPathGridSizeMeters` | `float` | `16f` | Coarse A\* grid cell size for Land vehicle pathfinding |
| `MaxLandSlopeDegrees` | `float` | `32f` | Maximum climbable terrain slope for Land vehicles |
| `MaxLandFordDepthMeters` | `float` | `0.75f` | Maximum water depth Land vehicles may ford |
| `AirTerrainClearanceMeters` | `float` | `18f` | Minimum vertical clearance above terrain/water when arcing |
| `AirObstacleClearanceMeters` | `float` | `10f` | Vertical/lateral clearance above detected obstacle bounds |
| `MaxAirClimbAngleDegrees` | `float` | `25f` | Maximum climb/descent angle for smooth airship arcs |
| `DefaultWaterCruiseSpeed` | `float` | `10f` | Autopilot cruise speed (m/s) for Water vehicles (clamped to vehicle propulsion) |
| `DefaultLandCruiseSpeed` | `float` | `12f` | Autopilot cruise speed (m/s) for Land vehicles |
| `DefaultAirCruiseSpeed` | `float` | `14f` | Autopilot cruise speed (m/s) for Air vehicles |
| `CancelAutopilotOnManualSteer` | `bool` | `true` | Automatically cancel autopilot when a player manually steers |
| `EnableLoadedZoneObstacleGuard` | `bool` | `true` | Halt cleanly if a newly built structure blocks the active path |
| `ShowWaypointRoutesOnWorldMap` | `bool` | `true` | Client-local toggle to display active waypoint pins on vanilla World Map |

---

## Phased Implementation Breakdown

### Phase 1: Shared Scheduling Extraction & Pure C# 9.0 Waypoint Core
- Extract pure C# scheduling (`VehicleScheduleModels.cs`, `VehicleScheduleEvaluator.cs`, `IVehicleLogisticsQueryProvider.cs`) into `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Scheduling/` (block-scoped namespaces, strict C# 9.0).
- Update `VehicleRails` to consume `SharedScripts/Scheduling/` with zero behavioral or serialization breaking changes.
- Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Waypoints/` (block-scoped namespaces, strict C# 9.0):
  - `WaypointModels.cs`: `WaypointStatus`, `WaypointRejectionReason`, `AirWaypointAltitudeMode`, `WaypointStop`, `WaypointRoutePlan`, `WaypointAutopilotState`.
  - `ITerrainHeightSampler.cs`: Pure terrain/water/obstacle sampling contract.
  - `WaypointReachabilityCore.cs`: Water draft/beam checks, Land slope/ford checks, Air boundary checks.
  - `WaypointPathfinderCore.cs`: Multi-resolution A\* for Water & Land (with enclosed-lake / disconnected-island proof), line-of-sight string-pulling with dense re-validation.
  - `WaypointAirArcPlanner.cs`: Corridor height & obstacle sampling, bidirectional climb/descent envelope, non-lowering arc smoothing, `KeepCurrentHeight` vs `MatchDestinationHeight`.
  - `WaypointSplineEvaluator.cs`: Arc-length-parameterized Catmull-Rom / piecewise-smooth spline evaluator (reusing math conventions from `RailSplineEvaluator`).
  - `WaypointMotionTimeline.cs`: Deterministic `ComputeProgressDistance(state, ticks)` with pause/resume/arrival/multi-leg transitions.
  - `WaypointRouteCodec.cs`: Compact JSON serialization/deserialization + validation for ZDO & RPC payloads.
  - `WaypointListCore.cs`: Search filter + `Distance (ASC)` / `Name` sorting with deterministic tie-breaking.
- Add `WaypointRouteData`, `WaypointState`, and `WaypointSchedule` constants to `VehicleZdoVars.cs`.

### Phase 2: WorldMap Force-Load Fix & Shared Interactive Map Base
- Create `src/VehicleCore/ValheimVehicles.UI/WorldMapTextureLoader.cs` and `InteractiveWorldMapOverlayBase.cs` (fixing blank/empty cloned maps when `Minimap` has never been opened, explicitly binding `_MainTex`, `_MaskTex`, `_HeightTex`, `_FogTex`).
- Create pure C# `WorldMapProjectionCore.cs` (`WorldToMapUv`, `MapUvToWorld`, zoom/pan clamp math).
- Migrate `RailInteractiveMapOverlay` to inherit/reuse `WorldMapTextureLoader` and `WorldMapProjectionCore` (verifying existing `RailMapPinCoreTests` continue to pass).

### Phase 3: Server-Authoritative Simulation, RPCs & Config
- Create `src/VehicleCore/ValheimVehicles.BepInExConfig/WaypointConfig.cs` and bind in `src/VehicleCore/ValheimVehiclesPlugin.cs`.
- Create `ValheimTerrainHeightSampler` adapter wrapping `WorldGenerator.instance.GetHeight(x, z)` + `ZoneSystem.instance.m_waterLevel` + loaded-zone `Heightmap` / collider snapshots.
- Create `src/VehicleCore/ValheimVehicles.Services/WaypointSimulationController.cs` (lazy-initialized only when `EnableWaypointSystem` is true; handles route validation, unloaded-zone ZDO progression, station pose resolution via `IRailNetworkService`, and shared schedule evaluation).
- Create `src/VehicleCore/ValheimVehicles.RPC/WaypointRPC.cs`.

### Phase 4: Deterministic Kinematic Movement Driver & `VehicleZSyncTransform` Integration
- Create `src/VehicleCore/ValheimVehicles.Controllers/WaypointMovementDriver.cs` (reusing smoothed network clock and atomic `Rigidbody.Move` on root + pieces rigidbodies).
- Update `VehicleZSyncTransform` to yield to `WaypointMovementDriver` while autopilot is active (`IsWaypointAutopilotActive`), preventing non-owner jitter and physics fighting.
- Wire `SteeringWheelComponent` manual-override handoff and anchor release/engage hooks.
- Add optional non-alloc loaded-zone obstacle guard (`Physics.OverlapBoxNonAlloc`) that pauses safely with `WaypointStatus.Blocked`.

### Phase 5: Waypoint Map Overlay, Route List UI & Localization
- Create `src/VehicleCore/ValheimVehicles.UI/VehicleWaypointMapOverlay.cs` (marker placement, station picking, green/red route preview, air altitude mode selector, live vehicle marker).
- Create `src/VehicleCore/ValheimVehicles.UI/VehicleWaypointUIPanel.cs` using `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore`.
- Integrate entry points into `VehicleUIPanel`, `SteeringWheelComponent`, and `VehicleStationUIPanel`.
- Add world-map pin rendering hook in `MapPinSync` / `Minimap_Patches.cs` (respecting `ShowWaypointRoutesOnWorldMap`).
- Add all user-facing strings to `ModTranslations` and `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` (**English JSON only**).

### Phase 6: Automated Testing & Documentation
- Implement unit and `NUnity` tests (see Testing & Verification Plan below).
- Add feature documentation guide and update mod README (see Documentation & Localization Checklist below).

---

## Testing & Verification Plan

All tests live under `tests/ValheimVehicles.Tests/Waypoints/` (and `tests/VehicleRails.Tests/` for shared scheduling regression parity), meeting the mandatory **90% hard minimum / 95%+ target / 100% ideal** changed-file line coverage gate with zero `[ExcludeFromCodeCoverage]` bypasses:

- **Reachability & Pathfinding (`WaypointPathfinderCoreTests.cs`)**:
  - **Water enclosed lake rejection**: Ocean start → inland lake surrounded by land ring → rejected with `UnreachableEnclosedWater` (never crosses land).
  - **Water shoreline & beam clearance**: Narrow channel narrower than vehicle width → rejected or routes around wider channel; wide ocean route with island → cleanly routes around island and string-pulled spline never clips land.
  - **Water destination on land / too shallow**: Rejected with `DestinationOnLand` / `InsufficientWaterDepth`.
  - **Land slope & ocean rejection**: Disconnected island → rejected (`UnreachableByLand`); steep cliff wall → routes around pass or rejects (`SlopeTooSteep`); shallow ford (`<= MaxFordDepth`) → accepted.
  - **Budget & degenerate inputs**: `NaN`/infinity coordinates, zero-length route, search budget cap → deterministic safe rejection.
- **Air Arcing (`WaypointAirArcPlannerTests.cs`)**:
  - `KeepCurrentHeight` vs `MatchDestinationHeight` target altitude resolution.
  - Mountain peak / Mistlands spire / obstacle `Bounds` between start and target → every spline sample maintains `y >= max(terrain, water) + clearance` and `y >= obstacle.max.y + obstacleClearance`.
  - Climb/descent slope limits honored; starts climbing before peaks and descends smoothly to final height.
- **Timeline & Spline (`WaypointMotionTimelineTests.cs`, `WaypointSplineEvaluatorTests.cs`)**:
  - Deterministic progress across identical server ticks on multiple simulated peers (zero drift).
  - Pause, resume, multi-leg transitions, arrival clamping, and `NaN`/zero-speed edge cases.
- **Shared Scheduling (`VehicleScheduleEvaluatorTests.cs`)**:
  - Parity tests ensuring both `VehicleRails` and Waypoint vehicles evaluate `TimetableLoop`, `DemandShuttle`, dwell times, cooldowns, and logistics cargo conditions identically.
- **WorldMap Force-Load (`WorldMapTextureLoaderTests.cs`, `WorldMapProjectionCoreTests.cs`)**:
  - `NUnity` tests verifying `WorldMapTextureLoader` triggers `GenerateWorldMap` / `LoadMapData` when `m_hasGenerated == false`, binds all shader textures onto the cloned material, and restores `Minimap.MapMode` cleanly even on exception.
- **Kinematic Sync & Handoff (`WaypointMovementDriverNUnityTests.cs`)**:
  - `NUnity` lifecycle & `FixedUpdate` tests verifying `isKinematic = true`, atomic root + pieces pose alignment, `VehicleZSyncTransform` yield while autopilot is active, and clean handoff back to dynamic physics on arrival or manual steer cancel.
- **Codec & UI List (`WaypointRouteCodecTests.cs`, `WaypointListCoreTests.cs`)**:
  - Round-trip ZDO/RPC serialization, corrupt JSON recovery, search filtering, `Distance (ASC)` default sort, and tie-breaking.
- **CI Parity Gate**:
  - Run `.\mod.ps1 test -CI` (both `Debug` and `Release`, full `origin/main...HEAD` + uncommitted diff, plus `UnityCSharp9CompatibilityTests`).

---

## Documentation & Localization Checklist

- **Localization**: Add all new UI labels, tooltips, rejection reasons, and toast messages to `ModTranslations.Shared.cs` / `ModTranslations.Integration.cs` and `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` (**English only**; sync other locales later via `.\mod.ps1 translations --fix`).
- **Feature Guide**: Add a dedicated guide (e.g., `docs/vehicle-waypoint-system.md`) linked from the `ValheimVehicles` README explaining Water/Land/Air reachability rules, Station-to-Station routing, Waypoint Map controls, and server config options, ensuring all Markdown remains parsable by `MarkdownDocumentParser`.
