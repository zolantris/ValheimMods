# Unified Vehicle Docking (Station & Vehicle-to-Vehicle) — Technical Specification & Implementation Plan

## Goal

Build a **unified Parent–Child docking system** in `VehicleCore` supporting both **Vehicle-to-Station** docking and **Vehicle-to-Vehicle** tethering/docking (including two water vehicles, land vehicles, airships, and submarines) using **Vehicle Dock Clamps** (`ValheimVehicles_DockAttachpoint`) migrated from `VehicleTools` into `VehicleCore`.

Core invariants:
- **Parent–Child Rule**: **A Parent NEVER moves to dock with a Child; a Child ALWAYS moves to dock with its Parent.** A **Vehicle Station** and a **Rail Vehicle** are always **Parent-only** (stations are stationary; rail vehicles remain track-bound on splines and can **tow** Land, Water, or Air vehicles as docked Children). For free vehicle-to-vehicle docking, either the **Vehicle Hammer GUI** (`VehicleUIPanel`) or a configured **Mechanism Switch** sets who is the **Parent (Controller)** and who is the **Child**.
- **Two-Phase Docking**: Mirroring rail vehicles, the Child **rotates slowly in place first**, and only **translates toward the Parent's dock clamp** after rotation finishes — preventing hulls from swinging through bases or parent ships.
- **World-Angle Snapping at Stations**: When docking to a Vehicle Station, the Child snaps to the nearest **world-coordinate `45°` or `90°` angle** (player-customizable) with `0°` pitch/roll so players can build cleanly without `vehicle creative`.
- **Kinematic & Zero-Damage Docked State (Server-Synced)**: While docking or docked, the Child has **zero physics** (`isKinematic = true`) and deals **zero collision/ram damage** to anything around it (server-synced).
- **Controls & UI**:
  - Nearby-dock **HUD prompt** + customizable **keyboard (`Jump` / `Space`)** and **controller (`JoyButtonY`)** hotkeys.
  - **Vehicle Hammer GUI (`VehicleUIPanel`)** Docking tab for selecting nearest station or nearby vehicle, assigning **Controller (Parent) vs Child**, choosing world yaw snap (`45°` / `90°`), and releasing docks.
  - **Steering Wheel (`SteeringWheelComponent`)** per-vehicle **Release Dock / Undock** option.
  - **Mechanism Switch (`MechanismSwitch`)** updated GUI to configure docking relationship (**Parent** or **Child**) and bind to a specific **Vehicle Station**, with its **default action changed to `None` (Disabled)** so accidental clicks never pop open the Vehicle GUI.
  - **Vehicle Station** default recipe updated to **Copper (3) + Black Metal (6) + Surtling Core (1)** (Plains tier).

> **Source Plan**: [add-support-for-vehicle-docking-at-station.md](./add-support-for-vehicle-docking-at-station.md)

---

## Architecture Overview

Because Vehicle Stations (`VehicleStationComponent`), Vehicle Movement (`VehicleMovementController`), `VehicleUIPanel`, `InputsConfig`, and `Hud_Patch` already live in `VehicleCore`, migrating **Dock Clamps** (`ValheimVehicles_DockAttachpoint`) from `VehicleTools` into `VehicleCore` makes station docking a first-class `VehicleCore` capability that works **standalone** with zero dependency on `VehicleTools`, `VehicleRails`, `PowerSystem`, or `VehicleLogistics`, while automatically integrating with them via `ModUtils` registries when installed.

All pure math, alignment solver, proximity/eligibility rules, list filtering/sorting, and hotkey conflict resolution live in pure **C# 9.0** (`SharedScripts/Docking/`, block-scoped namespaces), while Unity/Valheim runtime components live in `src/VehicleCore/`.

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/Docking/)"]
        Models["StationDockModels & Constants"]
        AlignCore["StationDockAlignmentCore"]
        QueryCore["StationDockQueryCore"]
        ListCore["StationDockListCore"]
        HotkeyCore["StationDockHotkeyCore"]
    end

    subgraph Core["VehicleCore Runtime (src/VehicleCore/)"]
        ClampPrefab["DockClampPrefabs (Migrated from VehicleTools)"]
        ClampComp["VehicleDockClampComponent"]
        Station["VehicleStationComponent (Always Parent)"]
        Switch["MechanismSwitch (Default: None; Role & Station GUI)"]
        Wheel["SteeringWheelComponent (Release Dock Option)"]
        DockCtrl["VehicleDockController (Station + Vehicle-to-Vehicle)"]
        MoveCtrl["VehicleMovementController (Kinematic Approach & Parent Sync)"]
        RPC["VehicleDockRPC"]
        HudPrompt["VehicleDockHudPrompt (via Hud_Patch)"]
        Panel["VehicleUIPanel (Docking Tab: Stations, Vehicles & Controller Role)"]
        Config["DockingConfig & InputsConfig & PrefabRecipeConfig"]
    end

    subgraph SoftIntegrations["Optional Soft Integrations (via ModUtils)"]
        Tools["VehicleTools (Optional Rope Visuals via IToolsService)"]
        Logistics["VehicleLogistics (LogisticsBridgeRegistry Docked Provider)"]
        Power["PowerSystem (Station Power / Charging Proximity)"]
        Swivels["SwivelStationTriggerDispatcher (OnDock / OnUndock)"]
    end

    ClampPrefab --> ClampComp
    ClampComp --> DockCtrl
    Station --> QueryCore
    QueryCore --> HudPrompt
    QueryCore --> Panel
    ListCore --> Panel
    HotkeyCore --> HudPrompt
    HotkeyCore --> DockCtrl
    Switch --> DockCtrl
    Wheel --> DockCtrl
    DockCtrl --> AlignCore
    DockCtrl --> RPC
    RPC --> MoveCtrl
    DockCtrl -->|"RegisterDockedVehicleProvider"| Logistics
    DockCtrl -.->|"Optional Rope Bridge"| Tools
    DockCtrl -.->|"Station Events"| Swivels
    Station -.->|"Nearby Power"| Power
```

### Key Design Decisions

1. **Migrate Dock Clamps (`ValheimVehicles_DockAttachpoint`) into `VehicleCore` Without Breaking Saves**:
   - Keep the exact canonical prefab name `ValheimVehicles_DockAttachpoint` (`PrefabNames.DockAttachpoint`) so all existing worlds, vehicles, and blueprints load identically.
   - Move prefab registration out of `src/VehicleTools/VehicleTools.Prefabs/ToolsPrefabs.cs` into `src/VehicleCore/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/DockClampPrefabs.cs`.
   - Move `anchor_dock.prefab` into the core vehicle asset bundle (with fallback lookup to `valheim-vehicles-tools` during transition so Unity bundle rebuilds cannot break loading).
   - Introduce `VehicleDockClampComponent` in `VehicleCore` as the native clamp component (`AttachPoint`, `ClampForward`, `ClampUp`, parent vehicle registration, hover text).
   - Keep `VehicleTools` rope visuals cleanly optional: when `VehicleTools` is installed, it binds rope attachment behavior onto `VehicleDockClampComponent` via `IToolsService` rather than owning the prefab.
   - Update `LegacyPrefabCatalogDefaults.cs` so `PrefabNames.DockAttachpoint` is owned by `VehicleCore`.
2. **Unified Parent–Child Model (Stations, Rail Towing & Vehicle-to-Vehicle)**:
   - **Invariant**: **A Parent NEVER moves to dock with a Child; a Child ALWAYS moves to dock with its Parent.**
   - **Vehicle Station = Always Parent**: A station is always stationary and always the Parent; the docking vehicle is always the Child and snaps to the nearest **world-coordinate `45°` or `90°` angle** (player-customizable) with `0°` pitch/roll so players can build without `vehicle creative`.
   - **Rail Vehicle = Always Parent (Towing Land / Water / Air Vehicles)**: A Rail vehicle (`VehicleVariant.Rail`) remains track-bound under `RailCarMovementDriver` and can **never** be docked as a Child, but **can act as a Parent** to tow docked Land, Water, or Air vehicles attached to its Dock Clamps (`VehicleDockClampComponent`). Because the Child is kinematically locked (`FrozenRigidbodySync`) with zero collision/ram damage, towed vehicles follow smoothly along rail splines, turns, and station stops without damaging tracks or bases.
   - **Free Vehicle-to-Vehicle Tethering (e.g., Two Water Vehicles, Land-to-Ship)**: Either vehicle can be designated as **Parent (Controller)** or **Child** via the **Vehicle Hammer GUI** (`VehicleUIPanel`) or a **Mechanism Switch** (`DockRole`: `Parent` vs `Child`). The Parent retains normal physics and steering; the Child executes the exact same two-phase rotate-first-then-translate clamp alignment onto the Parent's Dock Clamp, locks kinematically relative to the Parent (`FrozenRigidbodySync`), and moves with the Parent without dealing collision damage.
   - **Cycle & Chain Prevention**: Server validation rejects circular parenting (`A -> B -> A`), self-docking, docking a Rail vehicle as a Child, and docking a vehicle that is currently fabricating/scrapping.
3. **Two-Phase Rotate-First Docking, Kinematic Lock & Zero-Damage Safety (Server-Synced)**:
   - Mirror the proven rail docking sequence (`RailMotionTimeline.ComputeDockingPhaseProgress`): **Phase 1 slowly rotates the Child in place** to its target level yaw; **Phase 2 translates it linearly into the Parent's dock clamp** only after rotation completes, preventing hulls from sweeping through bases or parent vessels.
   - Docking/undocking intents route through `VehicleDockRPC` so the server (or authoritative ZDO owner) validates range, occupancy, cycle guards, and fabrication/scrap locks, persists `ValheimVehicles_DockedStationId` / `MBParentId` and `ValheimVehicles_StationDockedNoDamage` on the Child ZDO, and keeps the Child **purely kinematic with zero ram/collision damage** (server-synced across all peers).
   - Support Water/Raft, LandVehicle, Airship, and Submarine vehicles as Children (and Rail vehicles as Parent-only towers).
4. **Replace Legacy Land-to-Ship Docking (No Parallel Old Feature)**:
   - The legacy VehicleLand-to-Ship docking paths are **removed and refactored** into this unified system rather than kept alongside it:
     - Remove collision-triggered auto-nesting (`VehicleMovementController.TryAddVehicleWithinBoat` and its call in `OnCollisionEnter`).
     - Replace `VehicleMovementController.TryUpdateVehicleDockPosition()` (simultaneous lerp+slerp with single `m_dockAnchor`) with the new two-phase `StationDockAlignmentCore` + `VehicleDockController` pipeline.
     - Replace `MechanismSwitch.TriggerDockSequence()`'s upward box-cast/sphere-cast auto-docking with the unified Parent–Child `VehicleDockController` request honoring `DockRole` (`Parent` / `Child`) and `TargetStationId`.
     - Replace single `VehiclePiecesController.m_dockAnchor` and `IToolsService` dock-anchor ownership (`IsDockAnchor`, `TryGetDockAttachPoint`) with native `VehicleCore` `VehicleDockClampComponent` (`m_dockClamps`), keeping only optional rope visuals in `VehicleTools` when installed.
     - Remove the legacy `VehicleCustomConfig.ForceDocked` (`vehicle_forceDocked`) special-case flag in favor of the unified `VehicleDockController` state + `ValheimVehicles_StationDockedNoDamage` / `ValheimVehicles_DockedStationId` / `MBParentId` ZDO state (migrating/ignoring stale `vehicle_forceDocked` cleanly on load so existing saves don't break).
5. **Automatic Soft-Dependency Synergy**:
   - Register a docked-vehicle provider with `LogisticsBridgeRegistry.RegisterDockedVehicleProvider(...)` (`src/ModUtils/Zolantris.ModUtils.Interfaces/ILogisticsBridge.cs`) so any land/water/air vehicle docked at a station automatically enables `VehicleLogistics` crate transfers.
   - Reuse `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore` for the Vehicle GUI Docking list (default `Sort: Distance ASC`).
   - Reuse `VehicleHammerHotkeyCore` gamepad/keyboard chord parsing for customizable docking hotkeys.

---

## Core Design

### 1. Migrating Dock Clamps (`ValheimVehicles_DockAttachpoint`) to `VehicleCore`

Currently, `PrefabNames.DockAttachpoint` is registered in `src/VehicleTools/VehicleTools.Prefabs/ToolsPrefabs.cs` (`RegisterAnchorDockingAttachment`) and attaches `RopeAnchorComponent` (from `VehicleTools`), forcing `VehicleCore` to call `ToolsServiceRegistry.Current.IsDockAnchor` and `TryGetDockAttachPoint`.

#### Migration Changes
- **New `VehicleCore` Component**: `src/VehicleCore/ValheimVehicles.Components/VehicleDockClampComponent.cs`:
  - Resolves `AttachPoint` (`transform.Find("attachpoint") ?? transform`).
  - Tracks `ParentPiecesController` (`VehiclePiecesController`) and `ParentStation` (if placed on/near a stationary base/station).
  - Exposes `WorldAttachPosition`, `WorldAttachForward`, `WorldAttachUp`, and `LocalOffsetFromVehicleRoot`.
  - Maintains a lightweight static active registry (`ActiveStationClamps`) for non-vehicle clamps placed near stations so stations can snap directly to a physical dock clamp without `FindObjectsOfType` scans.
- **New `VehicleCore` Prefab Registry**: `src/VehicleCore/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/DockClampPrefabs.cs`:
  - Registers `PrefabNames.DockAttachpoint` (`ValheimVehicles_DockAttachpoint`) under `VehicleHammerTableCategories.Structure`.
  - Resolves `anchor_dock.prefab` from `LoadValheimVehicleAssets._bundle` with fallback to `AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools")`.
  - Uses `PrefabRecipeConfig.GetRequirements(PrefabNames.DockAttachpoint)` (default: `Iron x2`, `IronNails x4`, matching current recipe).
- **`VehiclePiecesController` Tracking**:
  - Replace the legacy single `internal Component? m_dockAnchor;` with a tracked list `internal readonly List<VehicleDockClampComponent> m_dockClamps = new();` plus a `PrimaryDockClamp` property.
  - Vehicles with **multiple clamps** (e.g., port + starboard clamps on a raft, or front + rear clamps on a land vehicle) automatically pick the clamp best oriented/closest to the target parent (or the player-selected clamp in the Dock GUI).
- **`VehicleTools` Cleanup & Compatibility**:
  - Remove `RegisterAnchorDockingAttachment()` from `src/VehicleTools/VehicleTools.Prefabs/ToolsPrefabs.cs` to prevent duplicate prefab registration.
  - Remove dock-anchor ownership methods from `IToolsService` (`IsDockAnchor`, `TryGetDockAttachPoint`) since `VehicleCore` owns `VehicleDockClampComponent` directly; keep only optional rope-visual hooks (`AddDockPoint` / `RemoveAllRopes`) when `VehicleTools` is loaded.
  - Update `src/VehicleCore/ValheimVehicles.Prefabs/LegacyPrefabCatalogDefaults.cs` entry for `PrefabNames.DockAttachpoint` to point to `VehicleCore`.

---

### 2. Vehicle Station Recipe Change (Plains Tier)

Supports: *"change vehicle station recipe to require blackmetal and surtling cores"*

- Update `src/VehicleCore/ValheimVehicles.BepInExConfig/PrefabRecipeConfig.cs` default requirements for `PrefabNames.VehicleStation`:
  - **Before**: `Copper x6`, `BlackMetal x6`, `Eitr x4` (Mistlands-gated).
  - **After**:
    - `Copper` — Amount `3`, `Recover = true`
    - `BlackMetal` — Amount `6`, `Recover = true`
    - `SurtlingCore` — Amount `1`, `Recover = true`
- Keeps full user/server override support through `PrefabRecipeConfig` (`[RecipeConfig] ValheimVehicles_VehicleStation`).
- Aligns cleanly with `docs/plans/qol/vehicle-station-fallback-power.md` so stations are craftable and usable in the Plains biome without requiring Eitr or `PowerSystem`.

---

### 3. Unified Parent–Child Docking Alignment & Physics (`StationDockAlignmentCore` + `VehicleDockController`)

#### Parent–Child Role Resolution
Every docking operation resolves to an authoritative `(Parent, Child)` pair:
- **Target is a Vehicle Station**: `Parent = Station`, `Child = Vehicle` (always; stations never move; Rail vehicles cannot use free-vehicle station docking).
- **Target is a Rail Vehicle (or initiated from a Rail Vehicle)**: `Parent = RailVehicle`, `Child = Land / Water / Air Vehicle` (always; Rail vehicles are **Parent-only** and tow docked Children along splines via `FrozenRigidbodySync`).
- **Target is another Free Vehicle** (e.g., two water vehicles tethering, or land-to-ship):
  - Initiated as **`Child`** (default on hotkey or switch set to `Child`): `Parent = TargetVehicle`, `Child = CurrentVehicle` → **CurrentVehicle** rotates and moves to dock with **TargetVehicle**.
  - Initiated as **`Parent`** (via Mechanism Switch set to `Parent` or Vehicle Hammer GUI setting CurrentVehicle as Controller): `Parent = CurrentVehicle`, `Child = TargetVehicle` → **CurrentVehicle stays put**, and **TargetVehicle** rotates and moves to dock with **CurrentVehicle**.
- **Rule**: **A Parent NEVER moves to dock with a Child.** Only the Child enters `Rotating` → `Translating` → `Docked`.

#### Target Dock Pose Resolution Priority
- **When Parent is a `VehicleStationComponent`**:
  1. **Station-Side Dock Clamp (Priority 1)**: If a non-vehicle `VehicleDockClampComponent` is placed within `StationClampLinkRadiusMeters` (default `16f`) of the station, use that clamp's `AttachPoint` (`position`, `forward`, `up`).
  2. **Station Configured Dock Pose (Priority 2)**: Otherwise, compute `station.transform.TransformPoint(station.DockOffset)` and yaw `station.transform.eulerAngles.y + station.DockYawOffset`.
  3. **World-Coordinate Yaw Snapping (`45°` / `90°`, Player-Customizable)**: Snap the Child's target world yaw to the nearest configured world increment (`90°` or `45°`) with exact `0°` pitch and `0°` roll so players can build cleanly on the docked vehicle without `vehicle creative`.
- **When Parent is a `VehicleManager` (Vehicle-to-Vehicle)**:
  1. Select the Parent vehicle's best/closest `VehicleDockClampComponent` `AttachPoint` (facing the Child).
  2. Align the Child's selected `VehicleDockClampComponent` `AttachPoint` to face directly into the Parent's clamp (`LookRotationSafe(-parentClamp.forward, parentClamp.up)`) plus `DockClampClearanceMeters` (default `0.5f`), leveled (`0°` pitch/roll relative to Parent).
  3. Once `Docked`, lock the Child's local offset and rotation relative to the Parent via `VehicleManager.AddVehicleParent(parent, child, isForceDocked: true)` + `FrozenRigidbodySync` so the Child moves seamlessly with the Parent (e.g., two tethered water vessels sailing together), while optional rope visuals render if `VehicleTools` is installed.

#### Vehicle-Side Clamp Selection, World-Angle Snapping & Alignment Math (`StationDockAlignmentCore`)
Given the vehicle's `m_dockClamps` (or vehicle root fallback when `RequireDockClampOnVehicle = false`):
1. **Clamp Selection**:
   - If the player selected a specific clamp index in the Dock GUI, use it (if still valid).
   - Otherwise, score each vehicle clamp by a weighted combination of world distance to the target dock point and facing alignment (`Vector3.Dot(clampForward, -targetForward)`), picking the closest well-aligned clamp.
2. **World-Coordinate Yaw Snapping (`45°` / `90°`, Player-Customizable)**:
   - Compute the raw desired world yaw so the vehicle clamp faces into the station dock target (`targetFacing * Quaternion.Inverse(clampWorldRotation) * vehicleBodyRotation`).
   - Snap that desired **world-space yaw** to the nearest configured increment (`StationDockYawSnapMode`: **`90°`** → `0°, 90°, 180°, 270°`, or **`45°`** → `0°, 45°, 90°, 135°, ...`, player-customizable in both `DockingConfig` and the Vehicle Dock GUI; also persists the chosen snapped world yaw on the ZDO so all peers agree).
   - Force pitch = `0°` and roll = `0°`: `desiredWorldRotation = Quaternion.Euler(0f, snappedWorldYaw, 0f)`.
   - This guarantees the docked vehicle sits square to world coordinates (`45°`/`90°`) with zero tilt — enabling clean survival vehicle building without needing `vehicle creative`.
3. **Desired World Position**:
   - Compute `rotationDelta = desiredWorldRotation * Quaternion.Inverse(vehicleBodyRotation)`.
   - Compute `anchorWorldOffset = clampWorldPos - vehicleBodyPosition`.
   - Compute `desiredWorldPosition = targetWorldAnchorPos - (rotationDelta * anchorWorldOffset)`.
4. **Variant-Aware Vertical Clamping**:
   - **Water / Raft**: Preserve water surface equilibrium height (`waterLevel + hullDraftOffset`) clamped within `MaxWaterDockVerticalDelta` of the station dock Y so rafts never float mid-air or get forced underwater during high waves.
   - **LandVehicle**: Align X/Z + yaw; snap Y smoothly to the higher of `stationDockY` or terrain/collider ground clearance so treads/wheels rest cleanly without clipping.
   - **Airship / Submarine**: Full 3D position alignment to `desiredWorldPosition`.

#### Two-Phase Docking Lifecycle State Machine (`StationDockPhase`)
Follows the same rotate-first-then-translate timeline principle as rail vehicles (`RailMotionTimeline.ComputeDockingPhaseProgress`):
- `Undocked`: Normal vehicle physics, ram/impact damage, and player steering.
- `Rotating` (**Phase 1 — Rotate in Place Slowly**):
  - Sets `m_body.isKinematic = true`, `m_body.useGravity = false`, zeros linear/angular velocity, and activates **zero-damage mode** immediately.
  - Holds `startPosition` fixed while smoothly easing yaw (and leveling pitch/roll to `0°`) toward `desiredWorldRotation` at `StationDockYawTurnSpeedDegPerSec` (default `25°/s`, smoothstep ease-in-out).
  - Prevents the vehicle hull from swinging through nearby base walls, piers, or station structures during alignment.
- `Translating` (**Phase 2 — Linear Approach into Dock**):
  - Begins only after `Rotating` completes (`yawDelta <= 0.5°` and level).
  - Smoothly translates `m_body.Move(lerpedPos, desiredWorldRotation)` in `FixedUpdate` at `StationDockApproachSpeed` (default `3 m/s`, smoothstep ease-in-out) from `startPosition` to `desiredWorldPosition`, with a hard timeout safety (`StationDockApproachTimeoutSeconds`, default `12f`) that snaps if within `StationDockSnapDistanceMeters` (`0.25f`) or cleanly aborts if blocked.
- `Docked`:
  - **Zero Physics (Kinematic)**: Vehicle stays strictly kinematic (`m_body.isKinematic = true`, `m_body.useGravity = false`, zero velocity), unaffected by waves, wind, buoyancy, tread/wheel forces, or collisions — acting as a stable world-aligned build platform without `vehicle creative`.
  - **Zero Surrounding Damage (Server-Synced)**:
    - Server sets `ValheimVehicles_StationDockedNoDamage = true` on the vehicle ZDO (controlled by ServerSync config `DisableDamageWhileStationDocked`, default `true`).
    - `VehicleMovementController.OnCollisionEnter`, `VehicleRamAoe.OnCollisionEnterHandler`, and `DamageColliders` check `IsStationDockedNoDamageActive` (synced from ZDO on server and all clients) and return immediately with **zero damage** dealt to nearby structures, stations, players, or creatures.
  - Persists `ValheimVehicles_DockedStationId` (`string`), `ValheimVehicles_DockedClampIndex` (`int`), `ValheimVehicles_DockedWorldYaw` (`float`), and `ValheimVehicles_StationDockedNoDamage` (`bool`) on the vehicle ZDO so docking survives zone unload/reload and multiplayer sync.
  - Registers vehicle persistent ID as docked in `VehicleStationDockRegistry` (exposed via `LogisticsBridgeRegistry.RegisterDockedVehicleProvider`) so `VehicleLogistics` crates transfer cargo while docked.
  - Players remain free to walk on/off the vehicle, build/repair pieces on the world-aligned grid, open station UI, or leave the helm.
- `Undocking`:
  - Temporarily ignores physics collisions between vehicle colliders and station/nearby clamp colliders for `1.5s` (reusing the `IgnoreCollisionWhileUndocking` pattern) while keeping zero-damage active until the release window finishes.
  - Clears `ValheimVehicles_DockedStationId` and `ValheimVehicles_StationDockedNoDamage` on ZDO, unregisters from `VehicleStationDockRegistry`, restores `m_body.isKinematic = false` (or active movement controller's default mode) and normal ram/impact damage behavior.

#### Vehicle ZDO Keys (`VehicleZdoVars.cs`)
Add canonical `ValheimVehicles_`-prefixed constants in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`:
- `public const string DockedStationId = "ValheimVehicles_DockedStationId";` (`string`, empty = not docked)
- `public const string DockedClampIndex = "ValheimVehicles_DockedClampIndex";` (`int`, `-1` = auto / root)
- `public const string DockedWorldYaw = "ValheimVehicles_DockedWorldYaw";` (`float`, locked world-snapped yaw in degrees)
- `public const string StationDockedNoDamage = "ValheimVehicles_StationDockedNoDamage";` (`bool`, server-synced zero-damage guard while docking/docked)

---

### 4. Customizable Hotkeys & Conflict-Free Input (`InputsConfig` + `StationDockHotkeyCore`)

Supports: *"Add hotkey (customizable) defaults to pressing Y on controller or Jump to dock vehicle while nearby a vehicle station."*

#### Client-Local Config Entries (`src/VehicleCore/ValheimVehicles.BepInExConfig/InputsConfig.cs`)
Bound with `ShouldSkipSyncOnBind = true` (player preference, never server-forced):

| Config Key | Type | Default | Description |
|---|---|---|---|
| `StationDockKeyboardShortcut` | `KeyboardShortcut` | `new KeyboardShortcut(KeyCode.Space)` | Keyboard shortcut to dock/undock when near a Vehicle Station. Defaults to `Space` (`Jump`). Set to `None` to disable. |
| `StationDockGamepadShortcut` | `string` | `"JoyButtonY"` | Gamepad button or chord (e.g. `JoyButtonY`, `JoyLTrigger+JoyButtonY`, `JoystickButton3`) to dock/undock near a Vehicle Station. Set to `None` to disable. |
| `StationDockUseValheimJumpBinding` | `bool` | `true` | When `StationDockKeyboardShortcut` is at its default (`Space`), also match Valheim's remapped `"Jump"` `ZInput` binding automatically. |

#### Input Conflict Resolution (`StationDockHotkeyCore`)
Reuses `VehicleHammerHotkeyCore.ParseGamepadShortcut`, `IsKeyboardShortcutPressed`, and `IsGamepadShortcutPressed`:
- **Active Context**: Fires only when:
  1. No blocking UI/chat/console/panel is open (`!isUiBlockingInput`).
  2. The local player is **piloting** a non-rail vehicle (`player.IsAttached()` to a vehicle steering wheel/controls) — or optionally onboard when `AllowDockHotkeyWhileOnboardNotPiloting` is enabled (default `false` so players jumping around on deck while moored near a station don't accidentally undock the ship!).
  3. Either the vehicle is **currently docked at a station** (press to **Undock**) **or** a valid eligible station is within `StationDockRangeMeters` (press to **Dock**).
- **Suppressing `Jump` / Ascend on Dock Press**:
  - In `VehicleMovementController.GetAscendKeyPress` (and `UpdateControls`), check `StationDockController.ShouldSuppressJumpInputThisFrame`: when the dock hotkey triggers on this frame, suppress flight/ballast ascend for that frame so airships/submarines dock cleanly without jumping upward.
  - When no dockable station is in range and the vehicle is not docked, `Space` / `Jump` and `JoyButtonY` pass through completely untouched.

---

### 5. Nearby Dock Available Popup HUD (`VehicleStationDockHudPrompt`)

Supports: *"Add popup gui to show dock is available"*

- **Lifecycle & Parenting**:
  - Created cleanly alongside `VehicleHudAnchorIndicator` in `src/VehicleCore/ValheimVehicles.Patches/Hud_Patch.cs` (`Hud.Awake` postfix) as `ValheimVehicles_StationDockHudPrompt` under `Hud.m_rootObject` (positioned cleanly above the Ship HUD / bottom-center action area without overlapping Valheim's crosshair, stamina bar, or `AnchorHud`).
  - Toggleable via `DockingConfig.ShowStationDockHudPrompt` (`bool`, default `true`).
- **Throttled Zero-GC Proximity Query**:
  - Polls `VehicleStationComponent.ActiveById` every `0.25s` (no per-frame allocations, `sqrMagnitude` distance check) while the local player is piloting or onboard a non-rail vehicle.
  - Evaluates eligibility via pure C# `StationDockQueryCore`:
    - `Available`: Nearest unoccupied station within `StationDockRangeMeters` + clamp requirement met → shows **`[<KeyBadge>] Dock at <StationName> (<Dist>m)`** (highlighted accent).
    - `Rotating` / `Translating`: Shows **`Aligning to <StationName>...`** / **`Docking at <StationName>...`** with cancel hint.
    - `Docked`: Shows **`Docked at <StationName> — [<KeyBadge>] Undock`**.
    - `MissingClamp`: When within range and `RequireDockClampOnVehicle = true` but vehicle has 0 clamps → shows subtle warning **`<StationName> (<Dist>m) — Place a Dock Clamp to dock`**.
    - `Occupied`: When nearest station is occupied by another vehicle → shows **`<StationName> — Dock Occupied`**.
    - `OutOfRange` / not on vehicle → HUD prompt hidden (`SetActive(false)`).
- **Dynamic Keybind Badge**:
  - Automatically displays the active input device's binding (`[Space]` or remapped key on keyboard, `[Y]` or custom chord on gamepad via `ZInput.IsGamepadActive()`).

---

### 6. Vehicle Hammer GUI (`VehicleUIPanel`), Steering Wheel & Mechanism Switch Controls

#### 6A. Vehicle Hammer GUI — Docking Tab (`VehicleUIPanel`)
Supports: *"There should be a dock GUI for Vehicle GUI allowing selecting nearest dock"* and *"The vehicle hammer GUI could set who is the controller."*

Follows `.agents/rules/ui-panels.md` and `AGENTS.md`:

- **Entry Point**:
  - Add a **`Docking`** tab (`VehicleGuiTab.Docking`) to `VehicleUIPanel` (and `VehicleGuiLabels.TabOrder` in `SharedScripts/VehicleGui/`), visible whenever a target vehicle is bound (onboard, piloting, or targeted with the Vehicle Hammer).
  - Also accessible directly from a quick button in `VehicleStationUIPanel` Overview ("Manage Docked Vehicle").
- **Header & Quick-Action Bar**:
  - Displays current vehicle status:
    - **Dock State & Role**: `Docked as Child at <ParentName> (Kinematic · No Damage)` / `Parent Controller (<N> Docked Child(ren))` / `Rotating to Align...` / `Moving to Dock...` / `Not Docked`
    - **World Yaw Snap Selector (Station Docking, Player-Customizable)**: Toggle/dropdown between **`90°` (`0° / 90° / 180° / 270°`)** and **`45°` (`0° / 45° / 90° / ...`)** world-coordinate alignment (synced to `DockingConfig.StationDockWorldYawSnapDegrees` and applied immediately on next dock or via a **"Re-Align"** action while docked at a station).
    - **Installed Dock Clamps**: count (`Clamps: 2`) + optional clamp selector (`Auto (Nearest)` or `Clamp #1`, `Clamp #2`) when multiple clamps exist.
  - Primary quick-action button on the right:
    - When undocked & a target is in range: **`Dock at Nearest (<TargetName>)`**
    - When docked as Child (or approaching): **`Undock`**
    - When acting as Parent with docked Child(ren): **`Release All Docked Vehicles`**
- **Searchable & Sortable Targets List (Stations + Nearby Vehicles)**:
  - Built using `VehicleGuiListComponent.CreateListControls`, `CreateHorizontalRow`, `AddActionSpacer`, `GuiListState` (`state.Reset(sortAscending: true)` on open/close), and `GuiListFilterCore` via pure C# `StationDockListCore`.
  - **Default Sort**: `Sort: Distance` (`ASC` — closest first), with explicit `↑` / `↓` toggle and secondary `Sort: Name`, deterministic tie-breaking (`Name`, then `Id`).
  - **Search Input**: Filters by station/vehicle name, type (`Station`, `Water`, `Land`, `Air`), and status.
  - **Station Rows** (always Parent):
    - Left: Station Name, `[Station]`, live distance (`14m`), status badge (`In Range`, `Docked Here`, `Occupied`, `Out of Range`, `Fabricating`).
    - Right (`AddActionSpacer`): **`Dock`** / **`Undock`**.
  - **Vehicle Rows** (Vehicle-to-Vehicle Tethering & Rail Towing — Controller Selection):
    - Left: Vehicle Name, variant (`[Water]`, `[Land]`, `[Air]`, `[Rail]`), live distance (`18m`), clamp status, and current Parent/Child relationship badge (`Controller (Parent)` / `Child`).
    - Right (`AddActionSpacer`):
      - **`Dock to Target (Target = Controller)`**: Current vehicle becomes **Child** and moves to dock with target vehicle (works for towing onto `[Rail]` parents too; hidden when current vehicle is `[Rail]`).
      - **`Pull Target (This = Controller)`**: Current vehicle stays put as **Parent (Controller)** and forces target vehicle (as **Child**) to rotate and dock to this vehicle (the only dock action available when current vehicle is `[Rail]`, disabled if target is `[Rail]`).
      - **`Release`** (when currently linked).
- **Toast / Status Bar**:
  - Errors: `"Error: <clear reason>"` in red error accent.
  - Success: `"Saved"` / `"Docked at <TargetName>"` / `"Released dock"` in green success accent.

#### 6B. Steering Wheel (`SteeringWheelComponent`) — Per-Vehicle Release Dock Option
Supports: *"And the vehicle wheel per vehicle would have an option to release the dock."*

- In `src/VehicleCore/ValheimVehicles.Propulsion/Rudder/SteeringWheelComponent.cs`:
  - When the vehicle is currently **docked as a Child** (to a station or parent vehicle) **or** is a **Parent** with one or more docked Children:
    - Hover text appends a localized release prompt: e.g. `[Shift + E] Release Dock (<TargetName>)` (when Child) or `[Shift + E] Release Docked Vehicle(s) (<Count>)` (when Parent).
    - Alt-interacting (`Interact(user, hold: false, alt: true)`) on the steering wheel triggers `VehicleDockController.RequestUndockOrReleaseAll()`, cleanly releasing the dock without needing to open the Vehicle Hammer GUI or take the helm first.
    - While piloting at the wheel, pressing the customizable Dock hotkey (`Space` / `JoyButtonY`) also toggles Dock/Release directly.

#### 6C. Mechanism Switch (`MechanismSwitch`) — Default Disabled & Docking Relationship GUI
Supports: *"And the mechanism switch would be used to dock the vehicle to the other vehicle and set the relationship. EG Parent or Child... Mechanism switch can be used on a vehicle to initiate the dock with that exact vehicle station. The GUI must be updated on the mechanism switch. By default it should be set to disabled/nothing state so mechanism switch is not opening the vehicle GUI for accidental interaction clicks."*

- **Default Action Changed to `MechanismAction.None` (Disabled)**:
  - Update `MechanismSwitch._selectedMechanismAction`, `MechanismSwitchCustomConfig` default `SelectedAction`, `MechanismSwitchCore.ResolveIntendedAction`, and `VehiclePowerConfigBridge.MechanismSwitchDefaultAction` so newly placed `MechanismSwitch` pieces default to **`MechanismAction.None` (`Disabled / Nothing`)** instead of `MechanismAction.CommandsHud`.
  - Pressing `[E]` on an unconfigured switch does **nothing** (never accidentally opens `VehicleUIPanel`). Hover text clearly indicates `Disabled — [Alt + E] Configure Switch`.
- **Mechanism Switch Docking Config (`MechanismSwitchCustomConfig` + `MechanismSwitchConfigSync`)**:
  - Add persisted fields on `MechanismSwitchCustomConfig` (synced via ZDO):
    - `DockRole` (`VehicleDockRole`: `Child` [default] or `Parent`):
      - **`Child`**: Flipping the switch docks *this* vehicle (as Child) to the target Parent (either the bound Vehicle Station or the nearest eligible Parent vehicle/station).
      - **`Parent`**: Flipping the switch keeps *this* vehicle stationary as **Parent (Controller)** and pulls/forces the nearest eligible nearby vehicle (as Child) to rotate and dock to *this* vehicle. (Disabled/ignored when a Vehicle Station is bound, since stations are always Parent.)
    - `TargetStationId` (`string`, default `""` = Auto Nearest):
      - Allows binding this switch to a **specific `VehicleStationComponent`** so flipping the switch initiates docking specifically with that exact station (validating range & occupancy).
- **Updated Mechanism Switch GUI**:
  - Shows `None (Disabled)` explicitly at the top of the Action selector.
  - When `SelectedAction == MechanismAction.VehicleDock`:
    - Displays **Dock Relationship** selector: **`Child (Dock to Parent)`** vs **`Parent (Pull Other Vehicle to Dock)`**.
    - Displays **Target Station** selector (`Auto (Nearest Vehicle / Station)` or list of nearby/known stations with distance to bind this switch to an exact station).
- **Localization**:
  - All user-facing strings localized via `ModTranslations` (`ModTranslations.Shared.cs` + `ModTranslations.Integration.cs`) and added **only** to `src/ValheimRAFT/Assets/Translations/English/valheimraft.json`.

---

### 7. Balance & Configuration (`src/VehicleCore/ValheimVehicles.BepInExConfig/DockingConfig.cs`)

Wired in `src/VehicleCore/ValheimVehiclesPlugin.cs` via `DockingConfig.BindConfig(Config, ModConfigSync)`:

| Config Key | Type | Default | Sync | Description |
|---|---|---|---|---|
| `EnableStationDocking` | `bool` | `true` | ServerSync | Master toggle for docking vehicles at Vehicle Stations |
| `DisableDamageWhileStationDocked` | `bool` | `true` | ServerSync | Server-synced flag guaranteeing docked/docking vehicles deal zero collision/ram damage to surrounding structures, stations, players, and creatures |
| `RequireDockClampOnVehicle` | `bool` | `true` | ServerSync | Require at least one `ValheimVehicles_DockAttachpoint` on a vehicle to dock at a station (when `false`, falls back to vehicle root/bounds) |
| `StationDockWorldYawSnapDegrees` | `int` (`45` or `90`) | `90` | Client (sent with dock request) | Player-customizable world-coordinate yaw snap angle (`45°` or `90°`) for docked vehicles so players can build cleanly without `vehicle creative` |
| `StationDockRangeMeters` | `float` | `20f` | ServerSync | Maximum distance (meters) from a station dock point to allow initiating docking |
| `StationClampLinkRadiusMeters` | `float` | `16f` | ServerSync | Radius around a station to auto-link a placed station-side Dock Clamp as the alignment target |
| `DockClampClearanceMeters` | `float` | `0.5f` | ServerSync | Forward clearance distance between opposing dock clamp attachpoints |
| `StationDockYawTurnSpeedDegPerSec` | `float` | `25f` | ServerSync | Slow Phase-1 rotation speed (degrees/sec) before translation begins (matches `RailCarMovementDriverCore.DefaultDockingYawTurnSpeed`) |
| `StationDockApproachSpeed` | `float` | `3f` | ServerSync | Phase-2 linear translation speed (m/s) into the station dock after rotation completes (matches `RailCarMovementDriverCore.DefaultDockingLinearSpeed`) |
| `StationDockSnapDistanceMeters` | `float` | `0.25f` | ServerSync | Distance threshold to lock into `Docked` state |
| `StationDockApproachTimeoutSeconds` | `float` | `12f` | ServerSync | Max combined rotate+translate duration before snapping (if close) or safely aborting |
| `MaxWaterDockVerticalDelta` | `float` | `3.5f` | ServerSync | Max vertical adjustment allowed when docking water vehicles so rafts remain floated |
| `AllowDockHotkeyWhileOnboardNotPiloting` | `bool` | `false` | Client | Allow dock hotkey when standing on deck without piloting |
| `ShowStationDockHudPrompt` | `bool` | `true` | Client | Show the on-screen popup prompt when near a dockable station |

---

## Phased Implementation Breakdown

### Phase 1: Pure C# 9.0 Docking Core (`SharedScripts/Docking/`)
- Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Docking/` (strict C# 9.0, **block-scoped namespaces** `namespace ValheimVehicles.SharedScripts.Docking { ... }`):
  - `StationDockModels.cs`: `StationDockPhase`, `StationDockFailureReason`, `StationDockCandidate`, `StationDockPose`, `DockClampPose`, `StationDockAlignmentResult`.
  - `StationDockAlignmentCore.cs`: Best-clamp selection (scoring distance + facing), clamp-to-clamp and clamp-to-station pose solver, **world-coordinate `45°` / `90°` yaw snapping** with level `0°` pitch/roll, **two-phase rotate-first-then-translate timeline** (matching `RailMotionTimeline.ComputeDockingPhaseProgress`), variant-aware vertical clamping (`Water`, `Land`, `Air`, `Submarine`), and NaN/infinity/degenerate-vector guards.
  - `StationDockQueryCore.cs`: Nearest-station proximity query, eligibility evaluation (`Available`, `Docked`, `MissingClamp`, `Occupied`, `Fabricating`, `OutOfRange`), HUD prompt state model.
  - `StationDockListCore.cs`: Search filter + `Sort: Distance` (`ASC` default) & `Sort: Name` with deterministic tie-breaking (`Name`, `StationId`).
  - `StationDockHotkeyCore.cs`: Context gate (piloting vs onboard, UI block check, station-in-range/docked check, `Jump`/ascend suppression decision).
- Add `VehicleZdoVars.DockedStationId`, `VehicleZdoVars.DockedClampIndex`, `VehicleZdoVars.DockedWorldYaw`, and `VehicleZdoVars.StationDockedNoDamage` in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`.
- Add `VehicleGuiTab.Docking` to `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/VehicleGui/Core/VehicleGuiState.cs` and `VehicleGuiLabels`.

### Phase 2: Migrate Dock Clamps to `VehicleCore`, Remove Legacy Land-to-Ship Docking & Update Station Recipe
- Create `src/VehicleCore/ValheimVehicles.Components/VehicleDockClampComponent.cs`.
- Create `src/VehicleCore/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/DockClampPrefabs.cs` and register in `VehicleCore` prefab startup.
- Replace `VehiclePiecesController.m_dockAnchor` with native `List<VehicleDockClampComponent> m_dockClamps`.
- Remove duplicate `RegisterAnchorDockingAttachment()` from `src/VehicleTools/VehicleTools.Prefabs/ToolsPrefabs.cs` and simplify `IToolsService` to optional rope visuals only.
- **Refactor / Remove Legacy Land-to-Ship Docking**:
  - Remove `VehicleMovementController.TryAddVehicleWithinBoat` (and its `OnCollisionEnter` hook) and legacy `TryUpdateVehicleDockPosition()`.
  - Refactor `VehicleManager.AddVehicleParent` / `RemoveVehicleParent` and `MechanismSwitch.TriggerDockSequence()` to route exclusively through the new unified Parent–Child `VehicleDockController` pipeline (no legacy box-cast auto-dock or `ForceDocked` dual-path).
  - Cleanly ignore/retire stale `vehicle_forceDocked` ZDO data on load without breaking existing saves.
- Update `src/VehicleCore/ValheimVehicles.Prefabs/LegacyPrefabCatalogDefaults.cs` so `PrefabNames.DockAttachpoint` belongs to `VehicleCore`.
- Update `src/VehicleCore/ValheimVehicles.BepInExConfig/PrefabRecipeConfig.cs` default `PrefabNames.VehicleStation` recipe to `Copper x3` + `BlackMetal x6` + `SurtlingCore x1`.

### Phase 3: Config, Server-Authoritative RPC & Unified Docking Controller
- Create `src/VehicleCore/ValheimVehicles.BepInExConfig/DockingConfig.cs` and wire `DockingConfig.BindConfig(Config, ModConfigSync)` in `src/VehicleCore/ValheimVehiclesPlugin.cs`.
- Add `StationDockKeyboardShortcut`, `StationDockGamepadShortcut`, and `StationDockUseValheimJumpBinding` to `src/VehicleCore/ValheimVehicles.BepInExConfig/InputsConfig.cs`.
- Create `src/VehicleCore/ValheimVehicles.Services/VehicleStationDockRegistry.cs` (tracks active station occupancy & docked vehicle persistent IDs, registers with `LogisticsBridgeRegistry.RegisterDockedVehicleProvider`).
- Create `src/VehicleCore/ValheimVehicles.RPC/VehicleDockRPC.cs` (`RPC_Dock_RequestStationDock`, `RPC_Dock_RequestVehicleTether`, `RPC_Dock_RequestUndock`, `RPC_Dock_SyncState`) enforcing the Parent–Child invariant (Parent never moves; cycle/self-dock rejection; zero-damage ZDO sync).
- Create `src/VehicleCore/ValheimVehicles.Controllers/VehicleDockController.cs` (attached/managed per `VehicleManager`), driving two-phase rotate-first-then-translate kinematics in `VehicleMovementController`, Parent–Child `FrozenRigidbodySync` locking for vehicle-to-vehicle tethering, ZDO persistence/restore on load, collision-ignore on undock, zero-damage guards in `VehicleMovementController.OnCollisionEnter` & `VehicleRamAoe`, and hotkey `Jump` suppression.

### Phase 4: HUD Prompt, Vehicle GUI, Steering Wheel & Mechanism Switch Updates
- Create `src/VehicleCore/ValheimVehicles.UI/VehicleDockHudPrompt.cs` and wire initialization/updates in `src/VehicleCore/ValheimVehicles.Patches/Hud_Patch.cs`.
- Add `RenderDockingTab()` to `src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs` using `VehicleGuiListComponent`, `GuiListState`, `GuiListFilterCore`, and `StationDockListCore` (supporting both Stations and nearby Vehicles with Parent/Controller role selection and `45°`/`90°` world yaw snap).
- Add per-vehicle **Release Dock / Undock** hover + alt-interact option to `src/VehicleCore/ValheimVehicles.Propulsion/Rudder/SteeringWheelComponent.cs`.
- Update `MechanismSwitch`, `MechanismSwitchCore`, `MechanismSwitchCustomConfig`, `MechanismSwitchConfigSync`, and the Mechanism Switch GUI:
  - Change default `SelectedAction` to **`MechanismAction.None`** (disabled; no accidental Vehicle GUI opens).
  - Add **`DockRole`** (`Parent` vs `Child`) and **`TargetStationId`** binding for `MechanismAction.VehicleDock`.
- Add all localization keys to `ModTranslations.Shared.cs`, `ModTranslations.Integration.cs`, and **English only** `src/ValheimRAFT/Assets/Translations/English/valheimraft.json`.

### Phase 5: Automated Testing & Mod Documentation
- Add comprehensive unit and `NUnity` tests (see Testing & Verification Plan below).
- Update mod documentation and prefab tables (see Documentation & Localization Checklist below).

---

## Testing & Verification Plan

All tests live under `tests/ValheimVehicles.Tests/Docking/` (and `tests/VehicleTools.Tests/` for rope-bridge compatibility):

- `StationDockAlignmentCoreTests.cs`:
  - Best-clamp selection with 1 vs multiple clamps (port/starboard/bow/stern) and explicit user clamp index override.
  - World-coordinate yaw snapping for both `90°` (`0/90/180/270`) and `45°` (`0/45/90/...`) modes, wraparound near `±180°`, and exact `0°` pitch/roll leveling.
  - Two-phase rotate-first-then-translate invariants: position remains strictly at `startPosition` throughout Phase 1 (`Rotating`), and rotation remains strictly locked at `desiredWorldRotation` throughout Phase 2 (`Translating`).
  - Clamp-to-clamp alignment (`-targetForward`, clearance offset) vs clamp-to-station pose (`DockOffset` + `DockYawOffset`).
  - Variant-aware vertical handling: Water/Raft stays floated within `MaxWaterDockVerticalDelta`, LandVehicle stays upright at ground/dock height, Airship/Submarine aligns in 3D.
  - Edge cases: `NaN`/infinity inputs, zero forward vectors, missing clamp fallback (`RequireDockClampOnVehicle = false`).
- `StationDockQueryCoreTests.cs`:
  - Nearest target selection, range boundary checks, occupancy rejection, fabrication/scrap lock rejection, missing-clamp warning state, Rail-vehicle Parent-only rule (Rail can tow Land/Water/Air Children, never dock as a Child), already-docked state.
- `StationDockListCoreTests.cs`:
  - Search filtering by station name/status, default `Sort: Distance` (`ASC`), `Sort: Name`, `DESC` toggle, deterministic tie-breaking (`Name`, `StationId`).
- `StationDockHotkeyCoreTests.cs`:
  - Default `Space` / Valheim `"Jump"` binding and `JoyButtonY` gamepad binding.
  - Custom keyboard/gamepad chords and `None` disable.
  - `Jump`/ascend suppression ONLY when dock hotkey fires in valid docking context; zero interference when away from stations or when UI blocks input.
- `DockClampMigrationTests.cs` (`NUnity`):
  - `VehicleDockClampComponent` lifecycle, `AttachPoint` resolution, `VehiclePiecesController` multi-clamp registration/unregistration without `VehicleTools` loaded, and station-clamp registry cleanup on destroy.
  - `PrefabRecipeConfig` default verification for `PrefabNames.VehicleStation` (`Copper x3`, `BlackMetal x6`, `SurtlingCore x1`, no `Eitr`).
- `VehicleDockControllerTests.cs` (`NUnity`):
  - Full state machine (`Undocked` → `Rotating` → `Translating` → `Docked` → `Undocking` → `Undocked`) for Station docking, Vehicle-to-Vehicle tethering (including two water vehicles), and Rail-vehicle towing of Land and Water vehicles.
  - Parent–Child invariant tests: Parent never moves or becomes kinematic; Child always rotates then translates; Stations and Rail vehicles are Parent-only; circular parent chains rejected.
  - Zero-damage suppression in `VehicleMovementController.OnCollisionEnter` / `VehicleRamAoe` synced via `StationDockedNoDamage` ZDO flag, timeout safety, ZDO persistence/reload restoration, `LogisticsBridgeRegistry.IsVehicleDocked` integration, and station/parent destruction auto-undock.
- `SteeringWheelDockReleaseTests.cs` (`NUnity`):
  - Hover text displays release prompt only when docked (as Child) or hosting docked Child(ren) (as Parent); alt-interact releases dock cleanly.
- `MechanismSwitchDockingTests.cs` (`NUnity`):
  - Newly placed `MechanismSwitch` defaults to `MechanismAction.None` (clicking `[E]` does NOT open `VehicleUIPanel`).
  - `VehicleDock` with `DockRole = Child` moves current vehicle to target Parent; `DockRole = Parent` keeps current vehicle stationary and pulls target vehicle as Child; bound `TargetStationId` initiates docking specifically with that station.
- `VehicleDockHudPromptTests.cs` (`NUnity`):
  - Prompt visibility, keyboard vs gamepad keybind badge formatting, throttled updates, missing-clamp/occupied/docked text states.
- `VehicleUIPanelDockingTabTests.cs` (`NUnity`):
  - `Docking` tab rendering for both Stations and nearby Vehicles, Controller (Parent/Child) selection actions, `45°`/`90°` world yaw snap toggle, nearest-target ordering, search/sort reset on open/close, error/success toast feedback.

**Mandatory CI Gate**:
```powershell
.\mod.ps1 test -CI
```
- Confirm **zero failures** across both `Debug` and `Release`.
- Confirm **≥ 95% line coverage** (100% target on pure C# cores, hard 90% minimum) on every changed `.cs` file.
- Confirm `UnityCSharp9CompatibilityTests` passes for all files under `SharedScripts/Docking/`.
- Do **not** add `[ExcludeFromCodeCoverage]` to bypass logic, orchestration, or `MonoBehaviour` testing — extend `NUnity` if a Unity API is missing.

---

## Documentation & Localization Checklist

Per `.agents/rules/mod-documentation.md`:
- Update `ValheimVehicles_VehicleStation` recipe/description in `README.md` (reflecting `Copper x3` + `BlackMetal x6` + `SurtlingCore x1` and universal vehicle docking support).
- Ensure `ValheimVehicles_DockAttachpoint` is documented in the `VehicleCore` / `ValheimRAFT` `README.md` prefab table with its canonical `<code>` ID and locally verified GitHub `main` icon URL (under 500 KB).
- Document station docking controls, clamp alignment, and config options in the Station / Vehicles feature guide (compatible with `MarkdownDocumentParser`).
- Update **only English** translation JSON (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json`); run `.\mod.ps1 translations --fix` only when requested.

---

## Resolved Decisions & Open Questions

### Resolved Decisions
- **Vehicle Station Default Recipe**: `Copper x3` + `BlackMetal x6` + `SurtlingCore x1` (all `Recover = true`, replacing `Eitr` to bring Vehicle Stations down to Plains tier).
- **Unified Parent–Child Docking (Stations, Rail Towing & Vehicle-to-Vehicle)**: A **Parent never moves** to dock with a Child; a **Child always moves** to dock with its Parent. **Vehicle Stations** and **Rail Vehicles** are always **Parent-only** (Rail vehicles can tow docked Land, Water, and Air vehicles along splines while remaining track-bound). Supports two water vehicles (and other free vehicle combinations) tethering with Controller/Parent role selection in `VehicleUIPanel` and `MechanismSwitch`, plus per-vehicle **Release Dock** on `SteeringWheelComponent`.
- **Mechanism Switch Defaults & Docking GUI**: Newly placed `MechanismSwitch` defaults to **`MechanismAction.None` (Disabled)** so accidental clicks never open the Vehicle GUI. When set to `VehicleDock`, its updated GUI configures **Parent vs Child** relationship and optional **exact target Vehicle Station** binding.
- **Two-Phase Rotate-First-Then-Translate Docking**: Matches rail docking (`RailMotionTimeline.ComputeDockingPhaseProgress`): slowly rotate in place first (`25°/s`), then translate linearly into the dock (`3 m/s`) so vehicles never swing through bases or parent ships.
- **World-Coordinate Angle Snapping (`45°` / `90°`)**: Station-docked vehicles snap to the nearest `45°` or `90°` world yaw (player-customizable) with `0°` pitch/roll, enabling clean physics-free vehicle building in survival without `vehicle creative`.
- **Kinematic & Zero-Damage Docked State (Server-Synced)**: Docked/docking Child vehicles are strictly kinematic (`m_body.isKinematic = true`, no physics) and deal zero collision/ram damage (`ValheimVehicles_StationDockedNoDamage` ZDO + `DisableDamageWhileStationDocked` ServerSync config).
- **Replace Legacy Land-to-Ship Docking (No Old Parallel Feature)**: Refactor and remove legacy `TryAddVehicleWithinBoat`, `TryUpdateVehicleDockPosition`, `ForceDocked` dual-path, and upward box-cast `TriggerDockSequence` so all Land-to-Ship, Water-to-Water, and Vehicle-to-Station docking runs through one unified Parent–Child `VehicleDockController` pipeline.

### Open Questions for Alignment
1. **Dock Clamp Requirement**: Should a `ValheimVehicles_DockAttachpoint` on the vehicle be **required** by default (`RequireDockClampOnVehicle = true`) to dock at a station, or **optional** (falling back to the vehicle's center/bounds when no clamp is placed, while still using clamps whenever present)?
2. **Throttle-to-Undock**: When a vehicle is docked at a station, should pressing forward/reverse throttle (`W`/`S`) stay locked until the player explicitly presses the Undock hotkey / UI button (recommended, prevents accidental undocking), or should holding throttle auto-undock?
3. **Vehicle GUI Placement**: Should the Station Docking list be a dedicated **`Docking`** top-level tab in `VehicleUIPanel`, or a collapsible section inside **`Local Settings`**?
