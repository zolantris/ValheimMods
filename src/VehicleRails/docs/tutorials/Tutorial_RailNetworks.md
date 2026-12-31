# Automated Rail Networks

Build elevated Eitr-powered rail lines connecting terrain-placed **Vehicle Stations** with **Rail Pylon Towers**, spawn customizable **Rail Platform** cars, automate routes and stop schedules with dwell/logistics conditions, and track active trains on an interactive map overlay.

**Owning packages:** `zolantris-VehicleRails` & `zolantris-VehicleCore` *(optional: `zolantris-PowerSystem` for station charging, `zolantris-Logistics` for automated cargo loading/unloading)*

---

## Network Architecture

```mermaid
flowchart LR
  ST1["Origin Vehicle Station"]
  PYL["Rail Pylon Towers"]
  CAR["Rail Platform & Controller"]
  ST2["Destination Vehicle Station"]
  PS["PowerSystem (Optional)"]
  LG["Logistics (Optional)"]

  ST1 --> PYL
  PYL --> CAR
  CAR --> ST2
  ST1 -. charge .-> PS
  CAR -. cargo .-> LG
```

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
      <td><b>Vehicle Station (from VehicleCore)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab). Land-placed hub for spawning, charging, scheduling, and docking Rail Platforms.</td>
    </tr>
    <tr>
      <td><b>Rail Pylon Tower</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/pylon_tower_icon.png" width="64" alt="Rail Pylon Tower"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailRelaySpire</code> (<code>RailSystem</code> tab). Must be placed on terrain/land (not on vehicles). Projects dual Eitr lightning beams along connected routes.</td>
    </tr>
    <tr>
      <td><b>Rail Platform</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_rail.png" width="64" alt="Rail Platform"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailVehicle</code>. Spawned from a Vehicle Station rather than placed directly with the hammer. Buildable rail car chassis.</td>
    </tr>
    <tr>
      <td><b>Rail Controller</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rail_vehicle_controls.png" width="64" alt="Rail Controller"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailController</code> (<code>RailSystem</code> tab). Onboard console providing Stop/Continue, destination picker, and optional local wood fuel.</td>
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
      <td><b>1. Place Origin &amp; Destination Stations</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_01_stations_placed.png" width="320" alt="Vehicle Stations Placed"/></td>
      <td>Place a <b>Vehicle Station</b> on terrain at each stop (harbor, mine, farm, main base). Rename each station in the <b>Overview</b> tab for easy scheduling.</td>
    </tr>
    <tr>
      <td><b>2. Link with Rail Pylon Towers</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_02_pylon_beams.png" width="320" alt="Rail Pylon Towers and Beams"/></td>
      <td>Place <b>Rail Pylon Towers</b> on land between stations to form a connected route. Linked segments display dual Eitr lightning guide beams.</td>
    </tr>
    <tr>
      <td><b>3. Configure Routes &amp; Rail IDs</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_03_routes_ui.png" width="320" alt="Rail UI Routes Tab"/></td>
      <td>Open <b>RailUIPanel &gt; Routes</b> (and <b>RailIds</b>) to link stations automatically or manually, assign Rail IDs to pylons, and choose direction (<code>BiDirectional</code>, <code>Outbound</code>, or <code>Inbound</code>).</td>
    </tr>
    <tr>
      <td><b>4. Spawn &amp; Build Rail Platform</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_04_rail_car_built.png" width="320" alt="Built Rail Platform Car"/></td>
      <td>Spawn a <b>Rail Platform</b> from a Vehicle Station, build decks/roofs/chests or <b>Logistics Buffer Crates</b> on top, and place a <b>Rail Controller</b> onboard.</td>
    </tr>
    <tr>
      <td><b>5. Configure Schedules &amp; Conditions</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_05_schedules_ui.png" width="320" alt="Rail UI Schedules Tab"/></td>
      <td>Open <b>Schedules</b> to add stops, set Min/Max Dwell timers, enable <i>Require Logistics Idle</i> or item-quantity departure conditions, and save/copy schedule presets.</td>
    </tr>
    <tr>
      <td><b>6. Interactive Rail Map Overlay</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_06_interactive_map.png" width="320" alt="Interactive Rail Map Overlay"/></td>
      <td>Use the <b>Map</b> tab (<code>RailInteractiveMapOverlay</code>) to inspect stations, colored routes, live train positions, and trigger Summon/ETA requests.</td>
    </tr>
    <tr>
      <td><b>7. Ride &amp; Onboard Controller</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/docs/assets/rails/rails_07_onboard_travel.png" width="320" alt="Onboard Rail Travel Controls"/></td>
      <td>Board the train and interact with the <b>Rail Controller</b> to open <b>Car &gt; Travel</b> mode for Stop/Continue controls, manual destination selection, and travel status.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Station Tabs (`RailUIPanel`):** `Overview`, `Vehicles`, `Schedules`, `Routes`, `RailIds`, `Builder`, `Map`.
- **Car Tabs:** `Travel`, `Options`.
- **Pole Tabs:** `AssignRailId`, `Info`.
- **Controller Support:** Full mouse and gamepad D-pad/stick navigation (`JoyButtonA` select, `JoyButtonB` / `Esc` close).
- **Towing Vehicles:** Rail Platforms are **Parent-only** in Unified Vehicle Docking and can tow Land, Water, or Air vehicles along your network.

---

## Key Config Options

- Tune beam counts, route-specific beam colors, travel speeds, station charging, and piece enable toggles in `RailConfig` via BepInEx Configuration Manager.

---

## Troubleshooting & Multiplayer Notes

- **Cannot place Rail Pylon Tower on a vehicle:** Pylon towers are terrain-only anchors.
- **No `PowerSystem` installed:** Stations charge rail cars in free-energy fallback mode.
- **Swivel triggers on arrival:** With `SwivelMechanisms` installed, swivels can open gates or ramps automatically when a train docks.

---

## Further Reading

- [Automated Logistics Crates](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Eitr Power System](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
- [Swivel Mechanisms & Mechanism Toggle Switches](https://github.com/zolantris/ValheimMods/blob/main/src/SwivelMechanisms/docs/tutorials/Tutorial_Swivels.md)
