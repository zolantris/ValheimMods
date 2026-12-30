# VehicleCore

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/Thunderstore/icon.png" width="128" alt="VehicleCore"/>

**VehicleCore** is the shared core framework for `ValheimRAFT` and all **ValheimVehicles v7** modular add-ons. It provides the V2 vehicle physics and convex hull engine, the Vehicle Hammer piece table, the Vehicle GUI (Docs, Changelog, Mod Messages, Validation, Snapshots), the Vehicle Station, swivels and toggle switches, rams, piers, dirt floors, legacy v6 save preservation stubs, and cross-mod extension registries.

`ConvexHullLib` and [DynamicLocations](https://github.com/zolantris/ValheimMods/blob/main/src/DynamicLocations/README.md) are bundled inside this package.

> [!NOTE]
> Players normally receive `VehicleCore` automatically when installing [ValheimRAFT](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md) or [ValheimVehiclesFull](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md).

## Contents

- [Features](#features)
- [Items](#items)
- [Prefabs](#prefabs)
- [Vehicle Build Modes](#vehicle-build-modes)
- [Console Commands](#console-commands)
- [Legacy v6 Save Preservation](#legacy-v6-save-preservation)
- [Dependencies](#dependencies)
- [Configuration & Tutorials](#configuration-and-tutorials)
- [Community, Issues & Support](#community-issues-and-support)

## Features

### Core Ecosystem Topology

```mermaid
flowchart TD
  MU["ModUtils"]
  VC["VehicleCore\n(Core & DynamicLocations)"]
  PS["PowerSystem\n(Optional)"]
  VT["VehicleTools"]
  VR["ValheimRAFT"]
  VL["VehicleLand"]
  CN["Cannons"]
  LG["Logistics"]
  RL["VehicleRails"]
  UW["VehicleUnderwater"]

  MU --> VC
  MU --> PS
  VC -. optional .-> PS
  VC --> VT
  VT --> VR
  VC --> VL
  VC --> CN
  VC --> LG
  VC --> RL
  VC --> UW
```

- **V2 Vehicle Physics & Convex Hull Engine:** Stable onboard collision, chunk boundaries, custom floatation markers, and `ConvexHullLib` mesh generation.
- **Vehicle Edge Grab & Convex-Hull Climbing:** Swimming players can grab the outer convex-hull edge of any vehicle (`Water`, `Land`, `Air`, `Sub`, `Rail`), climb 360° around the perimeter, and mantle onto the deck ([Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/vehicle-edge-climb.md)).
- **Vehicle Hammer & Custom Categories:** Centralized piece table shared across all VehicleCore add-ons.
- **Vehicle GUI:** In-game panel with **Docs** (embedded per-mod README reader), **Changelog**, **Announcements / Mod Messages**, **Upcoming Changes**, **Binary Validation** (dependency & version health), and **Vehicle Snapshots**.
- **Vehicle Station & Unified Vehicle Docking:** Land-placed Plains-tier dock (`Copper x3`, `BlackMetal x6`, `SurtlingCore x1`) for universal two-phase world-aligned docking (`90°`/`45°` yaw snap, kinematic zero-damage lock, HUD hotkey, `Docking` tab, and Rail/Vehicle towing) plus fabrication, scrapping, and logistics ([Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/vehicle-docking.md)).
- **Swivels & Mechanism Toggles:** Rotate or move linked prefabs remotely with configurable power requirements (falls back to free power when `PowerSystem` is not installed).
- **Rams, Piers & Dirt Floors:** Ramming stakes/blades, ocean-floor extending piers, and cultivatable dirt floors.
- **ServerSync Config & PlanBuild Support:** Server-synced configuration via BepInEx and optional PlanBuild local-position blueprint fixes (`fixPlanBuildPositionIssues`).

## Items

<table>
  <thead>
    <tr>
      <th>Name</th>
      <th>Icon</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Vehicle Hammer</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_hammer.png" width="64" alt="Vehicle Hammer"/></td>
      <td>Main build tool for ValheimVehicles and ValheimRAFT. Opens the custom Vehicle Hammer build menu containing tabs populated by all installed vehicle modules.</td>
    </tr>
  </tbody>
</table>

## Prefabs

<table>
  <thead>
    <tr>
      <th>Name</th>
      <th>Icon</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Water Vehicle Base</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_water.png" width="64" alt="Water Vehicle Base"/></td>
      <td>Prefab ID: <code>ValheimVehicles_WaterVehicleShip</code> (<code>Vehicles</code> tab). Core floating chassis for building custom ships and rafts.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Station</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab, 3 Copper, 6 BlackMetal, 1 SurtlingCore). Land-placed station for universal vehicle docking, fabrication, scrapping, snapshots, logistics, and rail integration.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Dock Tie-Off</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/dock_tie_off.png" width="64" alt="Vehicle Dock Tie-Off"/></td>
      <td>Prefab ID: <code>ValheimVehicles_DockAttachpoint</code> (<code>Structure</code> tab, 8 Core Wood). Unified dock tie-off cleat for deterministic two-phase docking, vehicle-to-vehicle tethering (<code>E</code> / <code>USE</code>), and hand-hauling undocked/unanchored vehicles (<code>Shift + E</code> / <code>Run + USE</code>).</td>
    </tr>
    <tr>
      <td><strong>Steering Wheel</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/steering_wheel.png" width="64" alt="Steering Wheel"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipSteeringWheel</code> (<code>Propulsion</code> tab, 10 Wood). Controls vehicle heading and speed. Its forward direction sets the ship's sailing direction.</td>
    </tr>
    <tr>
      <td><strong>Swivel</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/swivel.png" width="64" alt="Swivel"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_Swivel</code> (<code>Power</code> tab, 10 BronzeNails, 1 Bronze). Rotates or translates any attached prefab when triggered by a Mechanism Toggle Switch.</td>
    </tr>
    <tr>
      <td><strong>Mechanism Toggle Switch</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_switch.png" width="64" alt="Mechanism Toggle Switch"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_ToggleSwitch</code> (<code>Power</code> tab). Defaults to Disabled (<code>None</code>) until configured. Connects to swivels or triggers Vehicle Docking (Child/Parent role + optional Target Station binding). Alt-use opens Connection settings; hold-use opens Swivel Config.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Build Mode Toggle</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/construction.png" width="64" alt="Vehicle Build Mode Toggle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_BuildModeToggle</code> (<code>Tools</code> tab). Cycles a vehicle between <strong>Expandable</strong>, <strong>Fixed</strong>, and <strong>Disabled</strong> build modes.</td>
    </tr>
    <tr>
      <td><strong>Custom Floatation Marker</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/sailing_boat_float.png" width="64" alt="Custom Floatation Marker"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterFloatation</code> (<code>Tools</code> tab). Sets the exact floatation height on a vessel when using <code>Custom</code> floatation mode.</td>
    </tr>
    <tr>
      <td><strong>Boundary Chunk Addition</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/border_all.png" width="64" alt="Boundary Chunk Addition"/></td>
      <td>Tools tab (2x2, 4x4, 8x8, 16x16 sizes). Constrains a vehicle's collision hull to the placed box regions. Pieces outside the boxes can phase through terrain.</td>
    </tr>
    <tr>
      <td><strong>Boundary Chunk Eraser</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/border_clear.png" width="64" alt="Boundary Chunk Eraser"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipChunkBoundaryEraser</code> (<code>Tools</code> tab). Removes intersecting Boundary Chunk Addition boxes.</td>
    </tr>
    <tr>
      <td><strong>Sail Eraser</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/remove_sails.png" width="64" alt="Sail Eraser"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipSailEraser</code> (<code>Tools</code> tab). Removes intersecting sails from a vehicle.</td>
    </tr>
    <tr>
      <td><strong>Ram Stakes (Wood &amp; Iron)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier1_1x2.png" width="64" alt="Ram Stake Wood 1x2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier1_2x4.png" width="64" alt="Ram Stake Wood 2x4"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier3_1x2.png" width="64" alt="Ram Stake Iron 1x2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier3_2x4.png" width="64" alt="Ram Stake Iron 2x4"/>
      </td>
      <td>Structure tab (1x2 and 2x4 Wood/Iron variants). Deals piercing impact damage to rocks, ships, and creatures on collision.</td>
    </tr>
    <tr>
      <td><strong>Ram Blades (Iron)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_top.png" width="64" alt="Ram Blade Top"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_left.png" width="64" alt="Ram Blade Left"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_right.png" width="64" alt="Ram Blade Right"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_bottom.png" width="64" alt="Ram Blade Bottom"/>
      </td>
      <td>Structure tab (top, bottom, left, right variants; 10 Bronze, 70 BronzeNails, 2 Iron). Wide-area armor blades for crushing rocks and ramming enemies.</td>
    </tr>
    <tr>
      <td><strong>Dirt Floor (1x1 &amp; 2x2)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/dirtfloor_icon.png" width="64" alt="Dirt Floor"/></td>
      <td>Prefab ID: <code>MBDirtFloor_1x1</code> / <code>MBDirtFloor_2x2</code> (<code>Structure</code> tab, 1 or 4 Stone). Cultivatable soil pieces for growing vanilla crops aboard vehicles.</td>
    </tr>
    <tr>
      <td><strong>Ocean-Floor Piers</strong></td>
      <td>Vanilla icon</td>
      <td>Prefab ID: <code>MBPier_Pole</code> (4 RoundLog) and <code>MBPier_Stone</code> (12 Stone) in <code>Structure</code> tab. Automatically extends segments downward to reach the seabed.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Deletion Chest</strong></td>
      <td>Vanilla icon</td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleDeletionChest</code>. Automatically spawned when a vehicle self-destructs to hold refunded build materials and onboard loot.</td>
    </tr>
  </tbody>
</table>

## Vehicle Build Modes

Defined by `VehicleBuildMode` and toggled with **Vehicle Build Mode Toggle**:

- **Expandable:** Pieces can be added or removed freely.
- **Fixed:** Structure is locked and cannot be expanded.
- **Disabled:** Vehicle cannot be modified or expanded.

## Console Commands

All commands begin with `vehicle`. [Server DevCommands](https://thunderstore.io/c/valheim/p/JereKuusela/Server_devcommands/) is recommended for autocomplete.

| Command | Access | Description |
| --- | --- | --- |
| `vehicle help` | Everyone | Shows command help text. |
| `vehicle debug` | Admin | Opens the vehicle debug menu and visualizers. |
| `vehicle destroy` | Admin | Deletes the nearby vehicle and all attached pieces. |
| `vehicle recover` | Everyone | Recovers nearby vehicles and pieces within recovery range. |
| `vehicle report-info` | Everyone | Prints a diagnostic report for bug reports. |
| `vehicle move x y z` | Admin | Moves the vehicle by a relative offset (e.g. `vehicle move 0 0 -50`). |
| `vehicle moveUp offset` | Admin | Moves the vehicle vertically by the provided offset. |
| `vehicle rotate` | Admin | Resets tilt or rotates using explicit Euler angles. |
| `vehicle toggleOceanSway` | Everyone | Toggles ocean sway for the nearby vehicle. |
| `vehicle creative` | Everyone | Toggles creative build mode and stabilizes the vessel. |
| `vehicle colliderEditMode` | Everyone | Toggles collider and water-mask edit mode. |
| `vehicle resetLocalOwnership` | Everyone | Takes local network ownership of the nearby vehicle. |
| `vehicle clearBoundaryChunkData` | Everyone | Clears boundary chunk data and rebuilds bounds. |
| `vehicle fixAllVehiclePositions` | Admin | Fixes positions of all vehicles worldwide (optional `minHeight maxHeight`). |
| `vehicle fixNearbyVehiclePositions` | Everyone | Fixes vehicles near the player (optional `radiusX radiusZ minHeight maxHeight`). |

## Legacy v6 Save Preservation

When loading a v6 save with only a subset of v7 add-ons installed, `VehicleCore` registers temporary placeholder stubs for moved prefabs so the server never deletes missing pieces or their saved ZDO data (storage contents, settings, ownership). Hover text names the package to install, and pieces restore automatically once that package is added.

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)

**Optional integration:**

- [zolantris-PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) — when absent, swivels and mechanisms run in free-energy fallback mode.

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Configuration and Tutorials

- [Auto-generated Config Reference](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)
- [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/vehicle-edge-climb.md)
- [Unified Vehicle Docking Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/vehicle-docking.md)
- [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/)
- [Vehicle Commands Interface](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleCommandsInterface.md)
- [Vehicle Storage & Saving](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleStorage.md)
- [Video: Swivels Tutorial](https://youtu.be/wtnUCGz2zek)

## Community, Issues & Support

- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
