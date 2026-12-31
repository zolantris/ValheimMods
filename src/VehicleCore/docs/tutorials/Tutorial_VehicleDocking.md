# Unified Vehicle Docking & Towing

**Vehicle Docking** lets you cleanly align, lock, and release any Water, Land, Air, or Submarine vehicle at a **Vehicle Station** — or tether vehicles directly to each other (including **Rail vehicles towing Land, Water, or Air vehicles**) — using a deterministic, server-authoritative system built natively into `VehicleCore`.

**Owning package:** `zolantris-VehicleCore` *(decorative mooring ropes added automatically when `zolantris-VehicleTools` is installed)*

---

## Overview

- **Parent-Child Invariant:** The **Parent** (Vehicle Station, Rail Vehicle, or designated Controller Vehicle) **never moves**. The **Child** always rotates in place first (**Phase 1: Rotating**) and then translates linearly into alignment (**Phase 2: Translating**) with zero lateral clipping.
- **Exact World Alignment at Stations:** Station docking snaps the vehicle's world yaw to **90°** (default) or **45°** with exact **0° pitch and 0° roll**.
- **Kinematic & Zero-Damage Lock:** Docked vehicles hold pose kinematically and take/deal zero collision or ram damage while docked (`DisableDamageWhileStationDocked`), with brief collision-ignore on undock.
- **Logistics Integration:** Docked vehicles automatically register with `VehicleLogistics` so Supply, Demand, Buffer, and Collector crates transfer items cleanly.

---

## Prefabs & Items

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
      <td><b>Vehicle Station</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab; Plains tier: 3 Copper, 6 BlackMetal, 1 SurtlingCore). Land-placed Parent dock for docking, fabrication, scrapping, and logistics.</td>
    </tr>
    <tr>
      <td><b>Vehicle Dock Tie-Off</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/dock_tie_off.png" width="64" alt="Vehicle Dock Tie-Off"/></td>
      <td>Prefab ID: <code>ValheimVehicles_DockAttachpoint</code> (<code>Structure</code> tab; 8 Core Wood). Place one or more clamps on vehicles (bow, port, starboard, stern) and optionally on piers near a Vehicle Station for exact clamp-to-clamp alignment. Also supports hand-hauling via <code>Shift + E</code>.</td>
    </tr>
    <tr>
      <td><b>Mechanism Toggle Switch</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_switch.png" width="64" alt="Mechanism Toggle Switch"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_ToggleSwitch</code> (<code>Power</code> tab). Configure to <b>Vehicle Dock</b> mode to trigger docking/undocking with a button press.</td>
    </tr>
  </tbody>
</table>

---

## Step-by-Step Guide

<table>
  <thead>
    <tr>
      <th>Step</th>
      <th>Screenshot</th>
      <th>Instructions</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><b>1. Build Station &amp; Optional Pier Clamp</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_01_station_and_pier_clamp.png" width="320" alt="Vehicle Station and Pier Clamp"/></td>
      <td>Place a <b>Vehicle Station</b> at your harbor, garage, or airship tower. Optionally place a <b>Vehicle Dock Tie-Off</b> on your pier within <code>StationClampLinkRadiusMeters</code> (default <code>16m</code>) so the station links directly to that pier point.</td>
    </tr>
    <tr>
      <td><b>2. Place Dock Tie-Off on Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_02_vehicle_clamp.png" width="320" alt="Vehicle Dock Tie-Off on Vehicle"/></td>
      <td>Place at least one <b>Vehicle Dock Tie-Off</b> on your vehicle (required by default via <code>RequireDockClampOnVehicle = true</code>). Multi-clamp vehicles automatically pick the best clamp or let you choose explicitly.</td>
    </tr>
    <tr>
      <td><b>3. Approach &amp; Watch HUD Prompt</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_03_hud_prompt.png" width="320" alt="Docking HUD Prompt"/></td>
      <td>Pilot within <code>StationDockRangeMeters</code> (default <code>25m</code>) of the station until the bottom-screen HUD prompt appears. Press <b>Space</b> (Jump) on keyboard or <b>Y</b> on gamepad to initiate docking.</td>
    </tr>
    <tr>
      <td><b>4. Two-Phase Alignment &amp; Lock</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_04_docked_aligned.png" width="320" alt="Docked and World Aligned"/></td>
      <td>The vehicle rotates level to the nearest 90°/45° world angle, then translates linearly into place and locks kinematically with zero collision damage. If <code>VehicleTools</code> is installed, decorative mooring ropes appear automatically.</td>
    </tr>
    <tr>
      <td><b>5. Use Vehicle GUI &gt; Docking Tab</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_05_docking_tab_ui.png" width="320" alt="Vehicle GUI Docking Tab"/></td>
      <td>Open <b>Vehicle GUI &gt; Docking</b> to view dock status, pick World Yaw Snap (<b>Auto 90°</b>, <b>Auto 45°</b>, or explicit 0°–315°), click <b>Re-Align</b>, pick a specific clamp (<code>Clamp #1..N</code>), or select <b>Dock to Target</b> / <b>Pull Target</b>.</td>
    </tr>
    <tr>
      <td><b>6. Vehicle/Rail Towing &amp; Undock</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/docking/docking_06_towing_and_undock.png" width="320" alt="Towing and Undocking"/></td>
      <td>Rail vehicles are <b>Parent-only</b> and can tow Land, Water, or Air vehicles along rail lines. Release anytime via the Dock hotkey, the Docking tab, or <b>Alt + E</b> on the Steering Wheel.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Nearby-Dock Hotkey:** `Space` / Valheim `Jump` binding (keyboard) or `JoyButtonY` (gamepad). Triggers Dock, Cancel, or Undock and suppresses Jump/Ascend on that frame.
- **Vehicle Station UI:** Displays a **Manage Docked Vehicle** button opening the Vehicle GUI directly to that vehicle's **Docking** tab.
- **Steering Wheel Alt-Interact:** Shows `[Alt + E] Release Dock (<Target>)` or `[Alt + E] Release Docked Vehicle(s) (<N>)`.
- **Mechanism Toggle Switch:** New switches default to **Disabled (`None`)**. In **Vehicle Dock** mode, configure **Dock Role** (`Child` vs `Parent`) and optionally bind a specific **Target Vehicle Station**.

---

## Key Config Options

Configure under `[Docking]`, `[Docking: Client]`, and `[Inputs]` via BepInEx Configuration Manager:

- `EnableStationDocking` (`true`): Master toggle for unified vehicle docking.
- `RequireDockClampOnVehicle` (`true`): Require at least one `ValheimVehicles_DockAttachpoint` on vehicles.
- `DisableDamageWhileStationDocked` (`true`): Prevent collision and ram damage while docked (synced).
- `StationDockWorldYawSnapDegrees` (`-90`): `-90` = Auto nearest 90°, `-45` = Auto nearest 45°, or explicit `0`–`315`.
- `StationDockRangeMeters` (`25`): Discovery and docking initiation range.
- `StationClampLinkRadiusMeters` (`16`): Search radius for linking a pier-mounted clamp to a station.
- `DockClampClearanceMeters` (`0.5`): Clearance gap between opposing clamp attach points.
- `StationDockYawTurnSpeedDegPerSec` (`25`) & `StationDockApproachSpeed` (`3`): Phase 1 turn speed and Phase 2 approach speed.
- `MaxWaterDockVerticalDelta` (`3.5`): Maximum vertical deviation from equilibrium water height for water docking.
- `ShowStationDockHudPrompt` (`true`) & `AllowDockHotkeyWhileOnboardNotPiloting` (`false`): Client HUD/hotkey settings.

---

## Troubleshooting & Multiplayer Notes

- All dock, tether, and undock requests run **server-authoritatively** via `VehicleDockRPC` and persist in ZDOs across relogs and restarts.
- If a station or parent vehicle is destroyed, or an approach times out (`StationDockApproachTimeoutSeconds`), the vehicle automatically undocks cleanly.

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Vehicle Station: Fabrication & Scrapping](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md)
- [Automated Rail Networks](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md)
- [Automated Logistics Crates](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
