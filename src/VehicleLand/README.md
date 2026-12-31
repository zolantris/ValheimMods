# VehicleLand

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLand/Thunderstore/icon.png" width="128" alt="VehicleLand"/>

**VehicleLand** adds buildable tracked land vehicles with auto-fitted treads and wheels to the **ValheimVehicles v7** modular suite. Optionally integrates with [PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) for Eitr-powered driving and charging — running in free-energy fallback mode when `PowerSystem` is not installed.

## Features

- **Buildable Land Chassis:** Build custom land crawlers, cargo haulers, and mobile bases using Valheim pieces on top of `ValheimVehicles_VehicleLand`.
- **Auto-Fitted Treads & Wheels:** Automatically attaches moving tread and wheel assemblies matching your vehicle footprint.
- **Slope & Grounding Physics:** Dedicated `LandMovementProvider` handles terrain contact, climbing, steering, and speed control.
- **Vehicle Dock Compatibility:** Load and drop land vehicles from water ships or airships using the Vehicle Dock from [VehicleTools](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/README.md).
- **Optional Eitr Power Integration:** Uses onboard Eitr power when `PowerSystem` is installed; runs without Eitr consumption otherwise.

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
      <td><strong>Land Vehicle</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_land.png" width="64" alt="Land Vehicle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleLand</code>. Found in the Vehicle Hammer <code>Vehicles</code> tab. Place on terrain, add a Steering Wheel from <code>VehicleCore</code>, and build your land vehicle on top.</td>
    </tr>
    <tr>
      <td><strong>Treads &amp; Wheels</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/wheel_single.png" width="64" alt="Land Vehicle Wheel"/></td>
      <td>Automatically fitted beneath the land vehicle chassis and animated with movement velocity and steering.</td>
    </tr>
  </tbody>
</table>

## Quick Start

1. Open the **Vehicle Hammer** and select the **Vehicles** tab.
2. Place a **Land Vehicle** chassis on flat ground.
3. Place a **Steering Wheel** (`VehicleCore`) facing your desired forward direction.
4. Build floors, storage, cannons, or logistics crates onto the chassis.
5. Interact with the steering wheel to drive.

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Optional integration:**

- [zolantris-PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) — enables Eitr-powered driving and onboard charging.

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Guides & Links

- [Land Vehicles Tutorial](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLand/docs/tutorials/Tutorial_LandVehicles.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Video: Vehicle Dock (Land to Water)](https://youtu.be/iJSqmvJZlzo)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Auto-generated Config Reference](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
