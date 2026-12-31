# VehicleRails

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleRails/Thunderstore/icon.png" width="128" alt="VehicleRails"/>

**VehicleRails** adds automated Eitr-powered rail networks, relay pylon towers, onboard controllers, schedules, an interactive rail map overlay, and customizable Rail Platform cars to the **ValheimVehicles v7** modular suite.

Pairs with `VehicleCore`'s **Vehicle Station** (`ValheimVehicles_VehicleStation`) and optionally integrates with [PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) and [Logistics](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/README.md).

## Features

- **Elevated Eitr Rail Lines:** Link terrain-placed Vehicle Stations using Rail Pylon Towers that channel dual Eitr lightning guide beams along the route.
- **Customizable Rail Platforms:** Spawn a Rail Platform chassis from any Vehicle Station and build chests, seats, roofs, or Logistics Buffer Crates right on top.
- **Automation & Scheduling:** Configure routes, stop schedules, docking offsets, and summon/ETA requests via the Rail UI.
- **Interactive Rail Map Overlay:** Inspect stations, connected lines, and active trains directly on the map.
- **Optional Integrations:** Uses `PowerSystem` networks to charge docked rail cars (free-energy fallback when absent) and `Logistics` crates for automated cargo loading/unloading.

## Prefabs

Rail pieces are found in the Vehicle Hammer **RailSystem** tab.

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
      <td><strong>Rail Pylon Tower</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/pylon_tower_icon.png" width="64" alt="Rail Pylon Tower"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailRelaySpire</code>. Must be placed on terrain/land (not on vehicles). Waypoint tower that links stations and projects dual Eitr lightning beams along routes.</td>
    </tr>
    <tr>
      <td><strong>Rail Controller</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rail_vehicle_controls.png" width="64" alt="Rail Controller"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailController</code>. Onboard console for Rail Platforms providing Stop/Continue, destination selection, and optional local wood fuel.</td>
    </tr>
    <tr>
      <td><strong>Rail Platform</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_rail.png" width="64" alt="Rail Platform"/></td>
      <td>Prefab ID: <code>ValheimVehicles_RailVehicle</code>. Spawned from a Vehicle Station rather than placed directly with the hammer. Buildable rail car chassis.</td>
    </tr>
    <tr>
      <td><strong>Vehicle Station (from VehicleCore)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab in <code>VehicleCore</code>). Land-placed dock for spawning, charging, scheduling, and docking Rail Platforms.</td>
    </tr>
  </tbody>
</table>

## Quick Start

```mermaid
flowchart LR
  ST1["Origin\nVehicle Station"]
  PYL["Rail Pylon Tower"]
  CAR["Rail Platform\n& Controller"]
  ST2["Destination\nVehicle Station"]
  PS["PowerSystem"]
  LG["Logistics"]

  ST1 --> PYL
  PYL --> CAR
  CAR --> ST2
  ST1 -. optional .-> PS
  CAR -. optional .-> LG
```

1. Place a **Vehicle Station** (`VehicleCore`) on terrain at each destination.
2. Connect stations by placing **Rail Pylon Towers** along the route on land.
3. Open a Vehicle Station UI and spawn a **Rail Platform**, then build your car and add a **Rail Controller**.
4. Use the **Rail UI** to set schedules, docking offsets, summon/ETA, and inspect the network map overlay.

## Configuration

Customize beam counts, route-specific beam colors, travel speeds, station charging, and piece enable toggles in `RailConfig` via [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/).

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Optional integrations:**

- [zolantris-PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) — powers station charging networks (free-energy fallback when absent).
- [zolantris-Logistics](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/README.md) — loads and unloads Buffer Crates at stations.

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Links & Support

- [Automated Rail Networks Tutorial](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
