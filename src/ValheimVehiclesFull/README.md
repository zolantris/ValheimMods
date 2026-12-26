# ValheimVehiclesFull (Complete Suite)

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimVehiclesFull/Thunderstore/icon.png" width="128" alt="ValheimVehiclesFull"/>

**ValheimVehiclesFull** is the official code-free Thunderstore and Hexium.gg metapackage for the **ValheimVehicles v7** modular suite. Install this single package to get the complete experience — water vehicles, land vehicles, cannons, Eitr power networks, automated logistics, rail networks, tools, and underwater building.

## Included Packages

### Suite Architecture & Dependencies

```mermaid
flowchart TD
  MU["ModUtils\n(Contracts & ZdoWatcher)"]
  VC["VehicleCore\n(Physics, UI & Hubs)"]
  PS["PowerSystem\n(Standalone Eitr Grid)"]
  VT["VehicleTools"]
  VR["ValheimRAFT\n(Lite Water)"]
  VL["VehicleLand"]
  CN["Cannons"]
  LG["Logistics"]
  RL["VehicleRails"]
  UW["VehicleUnderwater"]

  MU --> VC
  MU --> PS
  VC --> VT
  VT --> VR
  VC --> VL
  VC --> CN
  VC --> LG
  VC --> RL
  VC --> UW
  VL -. optional .-> PS
  LG -. optional .-> PS
  RL -. optional .-> PS
  RL -. optional .-> LG
```

Installing `zolantris-ValheimVehiclesFull` automatically pulls all modular packages below (plus their shared dependencies `zolantris-VehicleCore` and `zolantris-ModUtils`):

| Package | Role | Docs |
| --- | --- | --- |
| `zolantris-ValheimRAFT` | Lite water-vehicle package: sails, masts, rudders, anchors, boarding ramps, and V4 ship hulls | [README](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md) |
| `zolantris-VehicleLand` | Tracked land vehicles, auto-fitted treads, and wheels | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLand/README.md) |
| `zolantris-Cannons` | Fixed cannons, handheld cannon, cannonballs, powder barrels, and targeting | [README](https://github.com/zolantris/ValheimMods/blob/main/src/Cannons/README.md) |
| `zolantris-PowerSystem` | Standalone Eitr power network: generators, storage, conduits, and pylons | [README](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) |
| `zolantris-Logistics` | Automated Eitr logistics storage crates (Supply, Demand, Buffer, Collector) | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/README.md) |
| `zolantris-VehicleRails` | Automated rail networks, pylon routes, schedules, and Rail Platforms | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/README.md) |
| `zolantris-VehicleTools` | Player harness, rope anchors, rope ladders, dock points, fabrication, and scrap | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/README.md) |
| `zolantris-VehicleUnderwater` | Submarines, ballast depth control, water masks, and dry underwater zones | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleUnderwater/README.md) |

Core dependencies installed automatically:

- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md) — shared vehicle physics, Vehicle Hammer, Vehicle GUI, swivels, mechanisms, Vehicle Station, and bundled `ConvexHullLib` + `DynamicLocations`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md) — shared utilities, cross-mod interface contracts, and `ZdoWatcher`

## Upgrading from ValheimRAFT v6 to v7

- **Want everything you had in v6?** Install `zolantris-ValheimVehiclesFull`.
- **Want a lighter raft-only install?** Keep `zolantris-ValheimRAFT` and optionally add only the modules you want.
- **Your worlds and builds stay safe.** Existing `ValheimVehicles_*` prefab names and saved ZDO keys are unchanged. If a piece belongs to a module you have not installed yet, it is preserved as a placeholder telling you which package to install, and restores automatically once that package is added.
- **Always keep a world backup** before any major mod update.
- **In-game notices:** Equip the hammer and check **Mod Info > Mod Messages**. Per-client seen state is stored in `BepInEx/config/zolantris-ValheimRAFT/ClientState.json`.

## Installation & Packaging

1. Install via a Thunderstore/Hexium mod manager (recommended: [r2modman](https://thunderstore.io/package/ebkr/r2modman/)) so all dependencies resolve automatically.
2. On multiplayer servers, install the **exact same packages and versions** on both the server and all clients.
3. For preview/beta builds, use **ValheimVehicles-Beta** (monolith-only beta listing). `ValheimRAFTBETA` is deprecated after v7.

> [!WARNING]
> Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same mod profile.

## Dependencies

- `zolantris-ValheimRAFT`
- `zolantris-VehicleLand`
- `zolantris-Cannons`
- `zolantris-PowerSystem`
- `zolantris-Logistics`
- `zolantris-VehicleRails`
- `zolantris-VehicleTools`
- `zolantris-VehicleUnderwater`

## Tutorials & Guides

- [Valheim RAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Vehicle Storage & Saving](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleStorage.md)
- [Vehicle Commands Interface](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleCommandsInterface.md)
- [Cannons Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Cannons.md)
- [Power System Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_PowerSystem.md)

## Community, Issues & Support

- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (always attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
