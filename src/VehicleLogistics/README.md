# Logistics

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/Thunderstore/icon.png" width="128" alt="Logistics"/>

**Logistics** adds automated Eitr-animated item storage and transfer crates (Supply, Demand, Buffer, and Collector) for bases, ships, land vehicles, and trains in the **ValheimVehicles v7** modular suite.

Optionally integrates with [PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) (free-energy fallback when absent) and [VehicleRails](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/README.md) (automated loading/unloading at docked stations).

## Features

- **Automated Base-to-Vehicle Transfers:** Push and pull configured items with animated `EitrTransferBeam` visuals and built-in loop protection.
- **Ground Item Vacuuming:** Collector crates automatically pull nearby dropped ground items into storage and export them like Supply crates.
- **Logistics UI & Presets:** Interact (`Shift+E`) with any crate to configure rules, item search filters, min reserves, export caps, and reusable presets.
- **Dual Filtering on Collectors:** Configure **Pull Filter** (`Allow All`, `Allow List`, or `Exclude List`) from crate contents, player inventory, or item search, plus separate Supply export rules.

## Prefabs

All logistics crates are found in the Vehicle Hammer **Storage** tab.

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
      <td><strong>Logistics Supply Crate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-supply.png" width="64" alt="Logistics Supply Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Supply</code>. Exports configured items (respecting <code>MinReserve</code> and optional export cap) to nearby Demand and docked Buffer crates.</td>
    </tr>
    <tr>
      <td><strong>Logistics Demand Crate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-demand.png" width="64" alt="Logistics Demand Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Demand</code>. Requests configured target quantities from nearby Supply, Collector, and docked Buffer crates.</td>
    </tr>
    <tr>
      <td><strong>Logistics Buffer Crate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-buffer.png" width="64" alt="Logistics Buffer Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Buffer</code>. Transit storage for vehicles and Rail Platforms. Loads from Supply/Collector crates at origins and unloads to Demand crates at destinations.</td>
    </tr>
    <tr>
      <td><strong>Logistics Collector Crate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-collector.png" width="64" alt="Logistics Collector Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Collector</code>. Vacuums nearby ground items using Eitr transfer beams with configurable Pull Filters, and acts as a Supply crate by default.</td>
    </tr>
  </tbody>
</table>

## Workflow

```mermaid
flowchart LR
  COL["Collector / Supply Crate"]
  BUF["Buffer Crate\n(Vehicle / Rail)"]
  DEM["Demand Crate"]

  COL -->|export| BUF
  BUF -->|unload| DEM
  COL -. direct .-> DEM
```

1. Place a **Supply Crate** (or **Collector Crate**) at your source base.
2. Place a **Demand Crate** at your destination base.
3. For long-distance routes, place a **Buffer Crate** on a ship, land vehicle, or Rail Platform.
4. Press `Shift+E` on any crate to open the **Logistics UI**, configure item rules, and save reusable presets.

## Configuration

Tune transfer ranges, container dimensions, vacuum radius, beam visuals, and `RequireBothCratesPowered` in `LogisticsConfig` via [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/).

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Optional integrations:**

- [zolantris-PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) — powers crates from connected Eitr networks (free-energy fallback when absent).
- [zolantris-VehicleRails](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/README.md) — automates cargo loading and unloading for docked trains.

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Links & Support

- [Automated Logistics Crates Tutorial](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
