# Unified Vehicle Docking Guide

**Vehicle Docking** lets you cleanly align, lock, and release any Water, Land, Air, or Submarine vehicle at a **Vehicle Station** — or tether vehicles directly to each other (including **Rail vehicles towing Land, Water, or Air vehicles**) — using a single deterministic, server-authoritative system built natively into `VehicleCore`.

## Overview

- **Parent–Child Invariant:** The **Parent** (Vehicle Station, Rail Vehicle, or designated Controller Vehicle) **never moves**. The **Child** always rotates in place first (**Phase 1: Rotating**) and then translates linearly into alignment (**Phase 2: Translating**) with zero lateral clipping.
- **Exact World Alignment at Stations:** Station docking snaps the vehicle's world yaw to **90°** (default) or **45°** with exact **0° pitch and 0° roll**, making building, loading, and unloading level and predictable.
- **Kinematic & Zero-Damage Lock:** Docked vehicles hold their pose kinematically and take/deal zero collision or ram damage while docked (configurable via `DisableDamageWhileStationDocked`), with automatic brief collision-ignore on undock for clean separation.
- **Logistics Integration:** Any vehicle docked at a Vehicle Station automatically registers with `VehicleLogistics` so Supply, Demand, Buffer, and Collector crates transfer items cleanly.
- **Standalone in `VehicleCore`:** Dock Clamps (`ValheimVehicles_DockAttachpoint`) are registered natively in `VehicleCore` — `VehicleTools` is no longer required for docking (when `VehicleTools` is installed, decorative mooring ropes attach automatically).

## Prefabs & Pieces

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
      <td><strong>Vehicle Station</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab; Plains tier: 3 Copper, 6 BlackMetal, 1 SurtlingCore). Land-placed Parent dock for universal vehicle docking, fabrication, scrapping, and logistics.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Dock Clamp</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/anchor_dock.png" width="64" alt="Vehicle Dock Clamp"/></td>
      <td>Prefab ID: <code>ValheimVehicles_DockAttachpoint</code> (<code>Structure</code> tab; 2 Iron, 4 IronNails). Place one or more clamps on vehicles (bow, port, starboard, stern) and optionally on piers near a Vehicle Station for exact clamp-to-clamp alignment.</td>
    </tr>
  </tbody>
</table>

## Setup & How to Use

### 1. Docking at a Vehicle Station

1. Place a **Vehicle Station** (`ValheimVehicles_VehicleStation`) at your harbor, garage, or airship tower.
2. *(Optional)* Place a **Vehicle Dock Clamp** (`ValheimVehicles_DockAttachpoint`) on your pier within `StationClampLinkRadiusMeters` (default `16m`) of the station — the station automatically links to the nearest pier clamp instead of using its default dock offset.
3. Place at least one **Vehicle Dock Clamp** on your vehicle (required by default via `RequireDockClampOnVehicle = true`). Vehicles with multiple clamps automatically pick the best clamp or let you pick an explicit clamp in the **Vehicle GUI > Docking** tab.
4. Pilot your vehicle within `StationDockRangeMeters` (default `25m`) of the station until the on-screen HUD prompt appears.
5. Press the **Dock Hotkey** (`Space` / Jump on keyboard, `Y` on gamepad) or use the **Vehicle GUI > Docking** tab to initiate docking.
6. The vehicle rotates level to the nearest 90°/45° world angle, then translates smoothly into the dock and locks kinematically until you explicitly undock.

### 2. Vehicle-to-Vehicle Tethering & Rail Towing

- Any non-Rail vehicle (`Water`, `Land`, `Air`, `Sub`) can dock to another vehicle as a **Child**, or act as a **Parent (Controller)** that pulls another vehicle in while staying stationary.
- **Rail vehicles are Parent-only:** A Rail vehicle cannot dock as a Child, but it can pull and tow `Land`, `Water`, or `Air` vehicles along your rail line and release them at any time.
- Open **Vehicle GUI > Docking** and choose either:
  - **Dock to Target (Target = Controller):** Your current vehicle moves as the Child to the selected vehicle.
  - **Pull Target (This = Controller):** Your current vehicle stays stationary as the Parent and pulls the target vehicle in as a Child.

## Controls & UI

- **Nearby-Dock HUD Prompt & Hotkey:** Appears near the bottom of the screen when piloting within range of an eligible dock (or while aligning/docked). Pressing the hotkey triggers Dock / Cancel / Undock and suppresses Jump/Ascend on that frame.
  - **Keyboard default:** Valheim's `Jump` binding (`Space`) — customizable in `InputsConfig`.
  - **Gamepad default:** `JoyButtonY` (`Y` / Triangle) — customizable in `InputsConfig` (supports chords like `JoyLTrigger+JoyButtonY`).
- **Vehicle GUI (`Docking` Tab):** Shows current dock status, quick **Dock at Nearest / Undock / Release All** action, World Yaw Snap dropdown (**Auto (Nearest 90°)**, **Auto (Nearest 45°)**, or explicit **0° / 45° / 90° / 135° / 180° / 225° / 270° / 315°**) + **Re-Align** button, multi-clamp selector (**Auto (Nearest)** or **Clamp #1..N**), and a searchable, sortable list of Vehicle Stations and nearby vehicles.
- **Vehicle Station UI:** When a vehicle is docked at a station, the Station Overview displays a **Manage Docked Vehicle** button that opens the Vehicle GUI directly to that vehicle's **Docking** tab.
- **Steering Wheel Alt-Interact:** Looking at the steering wheel while docked (or while hosting docked children) displays `[Alt + E] Release Dock (<Target>)` or `[Alt + E] Release Docked Vehicle(s) (<N>)`.
- **Mechanism Toggle Switch:** New switches default to **Disabled (`None`)** so accidental `[E]` presses do nothing until configured. In **Vehicle Dock** mode, configure **Dock Role** (`Child` vs `Parent`) and optionally bind an exact **Target Vehicle Station** (or leave on **Auto (Nearest)**).

## Config Options

Configure under `[Docking]`, `[Docking: Client]`, and `[Inputs]` via BepInEx Configuration Manager:

- `EnableStationDocking` (`true`): Master toggle for unified vehicle docking.
- `RequireDockClampOnVehicle` (`true`): Require at least one `ValheimVehicles_DockAttachpoint` on vehicles before docking.
- `DisableDamageWhileStationDocked` (`true`): Prevent collision and ram damage while docked (synced to all clients).
- `StationDockWorldYawSnapDegrees` (`-90`): World yaw snap mode for station docking (`-90` = Auto nearest 90°, `-45` = Auto nearest 45°, or explicit `0`, `45`, `90`, `135`, `180`, `225`, `270`, `315` degrees).
- `StationDockRangeMeters` (`25`): Maximum range to discover and initiate docking.
- `StationClampLinkRadiusMeters` (`16`): Search radius around a Vehicle Station for linking a pier-mounted Dock Clamp.
- `DockClampClearanceMeters` (`0.5`): Clearance gap kept between opposing clamp attach points.
- `StationDockYawTurnSpeedDegPerSec` (`25`) & `StationDockApproachSpeed` (`3`): Phase 1 turn speed and Phase 2 linear approach speed.
- `MaxWaterDockVerticalDelta` (`3.5`): Maximum vertical offset a Water vehicle can deviate from equilibrium water height when docking.
- `ShowStationDockHudPrompt` (`true`) & `AllowDockHotkeyWhileOnboardNotPiloting` (`false`): Client HUD prompt and onboard hotkey behavior.
- `StationDockKeyboardShortcut`, `StationDockGamepadShortcut`, `StationDockUseValheimJumpBinding`: Custom keyboard and gamepad bindings in `InputsConfig`.

## Multiplayer & Safety

- All dock, tether, and undock requests run **server-authoritatively** via `VehicleDockRPC` and persist to ZDO (`ValheimVehicles_DockedStationId`, `ValheimVehicles_DockedClampIndex`, `ValheimVehicles_DockedWorldYaw`, `ValheimVehicles_StationDockedNoDamage`) so docked vehicles stay locked across relogs and restarts.
- If a station or parent vehicle is destroyed, or if a docking approach times out (`StationDockApproachTimeoutSeconds`), the vehicle automatically undocks cleanly so it is never stranded.
