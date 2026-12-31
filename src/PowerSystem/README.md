# PowerSystem

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/Thunderstore/icon.png" width="128" alt="PowerSystem"/>

**PowerSystem** is a **100% standalone** Eitr power network mod for Valheim. Generate, store, distribute, and consume Eitr energy across bases and contraptions with **zero dependency on `VehicleCore`**.

When used alone, pieces appear in the vanilla Hammer **Misc** tab. When installed alongside [VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md) or any **ValheimVehicles v7** module, it integrates automatically into the Vehicle Hammer **Power** tab and supplies power to swivels, land vehicles, rail stations, and logistics crates.

## Features

- **Zero Vehicle Dependency:** Runs cleanly on vanilla Valheim worlds and bases.
- **Eitr Generation & Storage:** Convert Refined Eitr into network energy and buffer it in Eitr Power Storage nodes.
- **Power Pylons & Visual Arcs:** Extend power grids across long distances with visible electrical arcs and network inspection overlays.
- **Charge & Drain Conduit Plates:** Charge the player with Eitr from your network, or drain player Eitr regen back into storage.
- **Power Settings UI:** Configure network behavior, inspect connected nodes, and toggle debug views.
- **Automatic Suite Integration:** Seamlessly powers `VehicleCore` swivels, `VehicleLand`, `VehicleRails`, and `Logistics` via `ModUtils` service contracts.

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
      <td><strong>Eitr Power Generator</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_source_eitr.png" width="64" alt="Eitr Power Generator"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Source_Eitr</code>. Converts Refined Eitr into network energy at a configurable rate.</td>
    </tr>
    <tr>
      <td><strong>Eitr Power Storage</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_storage_eitr.png" width="64" alt="Eitr Power Storage"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Storage_Eitr</code>. Stores network energy. Required for charge/drain conduit plates and powered consumers.</td>
    </tr>
    <tr>
      <td><strong>Eitr Charge Plate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_activator_plate.png" width="64" alt="Eitr Charge Plate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Conduit_Charge_Plate</code>. Charges a standing player with Eitr drawn from network storage (default 10 Eitr/s per 1 energy).</td>
    </tr>
    <tr>
      <td><strong>Eitr Drain Plate</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_activator_plate.png" width="64" alt="Eitr Drain Plate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Conduit_Drain_Plate</code>. Drains player Eitr regen to charge the connected power network.</td>
    </tr>
    <tr>
      <td><strong>Power Pylon</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_pylon.png" width="64" alt="Power Pylon"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Pylon</code>. Extends grid connection range with visible electrical arcs and lets you inspect network info when interacted with.</td>
    </tr>
  </tbody>
</table>

## Quick Start

```mermaid
flowchart LR
  GEN["Eitr Generator"]
  STR["Eitr Storage"]
  PYL["Power Pylon"]
  PLT["Charge / Drain Plates"]
  ADD["Vehicles / Rails / Logistics"]

  GEN --> STR
  STR --> PYL
  PYL --> PLT
  PYL -. optional .-> ADD
```

1. Place an **Eitr Power Generator** and load it with Refined Eitr.
2. Place **Eitr Power Storage** nearby to store generated energy.
3. Add **Power Pylons** to extend the network between buildings or docks.
4. Connect **Charge/Drain Conduit Plates** to transfer Eitr between players and storage.
5. Interact with a pylon to show or hide live network info.

## Configuration

Use [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/) to tune pylon connection range, Eitr conversion rates, simulation distance, visual arc rendering, and consumer power requirements.

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Guides & Links

- [Eitr Power System Guide](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
