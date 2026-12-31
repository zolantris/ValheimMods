# SwivelMechanisms

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/swivel.png" width="128" alt="SwivelMechanisms"/>

**SwivelMechanisms** adds rotating and translating mechanical swivels to *Valheim* via **ValheimVehicles v7**. Place swivels on vehicles or directly in the world to build rotating turrets, sliding ramps, drawbridges, elevators, and animated doors.

## Features

- **Rotation, Movement & Wind Tracking**: Rotate, move linearly, rotate & move together, or track wind direction.
- **Custom Start Pose & Parametric Motion**: Configure start position/rotation and unwind cleanly across full `180°–360°` arcs without shortest-path snapping.
- **Looping & Turnaround Delays**: Supports `Off`, `Infinite`, and `Max Loops` with `Instant` or `Delayed` turnaround pauses.
- **Optional PowerSystem Integration**: Hard-depends only on `VehicleCore`. When **PowerSystem** is installed, swivels participate in the Eitr power network according to `PowerSystem` config. When **PowerSystem** is absent, swivels operate on **free power**.
- **Save Compatibility**: Preserves the canonical `ValheimVehicles_Mechanism_Swivel` prefab name and ZDO keys.

## Prefabs

| Prefab | Icon | Description |
| --- | --- | --- |
| `ValheimVehicles_Mechanism_Swivel` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/swivel.png" width="48" alt="Swivel"/> | Rotating/moving mechanism swivel (default recipe: 10 Bronze Nails, 1 Bronze; customizable via `PrefabRecipeConfig`). |

## Dependencies

- **Required**: `denikson-BepInExPack_Valheim`, `ValheimModding-Jotunn`, `zolantris-ModUtils`, `zolantris-VehicleCore`
- **Optional**: `zolantris-PowerSystem` (Eitr power consumption), `zolantris-VehicleRails` (station dock triggers)

## Guides & Links

- [Swivel Mechanisms & Mechanism Toggle Switches](https://github.com/zolantris/ValheimMods/blob/main/src/SwivelMechanisms/docs/tutorials/Tutorial_Swivels.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
