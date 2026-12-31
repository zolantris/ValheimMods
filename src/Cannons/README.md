# Cannons

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/Thunderstore/icon.png" width="128" alt="Cannons"/>

**Cannons** adds ship-mounted and base-mounted cannons, a handheld cannon, solid and explosive cannonballs, powder barrels, directional firing groups, and a targeting control center to the **ValheimVehicles v7** modular suite.

## Features

- **Fixed Cannons:** Mount on ships, land vehicles, or bases and fire individually or in synchronized directional groups.
- **Handheld Cannon:** Two-handed portable cannon with crossbow-style reload and full multiplayer support.
- **Two Ammo Types:** Solid bronze cannonballs for penetration and blackmetal explosive cannonballs for area blasts.
- **Cannon Control Center:** Placeable telescope station for coordinating off-vehicle base cannons in 4 directional groups.
- **Powder Barrels:** Placeable explosive barrels that detonate immediately when damaged.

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
      <td><strong>Cannon (Handheld)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_handheld.png" width="64" alt="Handheld Cannon"/></td>
      <td>Crafted at a Forge. Two-handed mobile cannon using solid or explosive cannonballs with full multiplayer sync.</td>
    </tr>
    <tr>
      <td><strong>Cannonball (Solid)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_bronze.png" width="64" alt="Solid Cannonball"/></td>
      <td>Crafted at a Forge (batch of 10). Heavy bronze shot that penetrates materials. Usable in handheld and fixed cannons.</td>
    </tr>
    <tr>
      <td><strong>Cannonball (Explosive)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_blackmetal.png" width="64" alt="Explosive Cannonball"/></td>
      <td>Crafted at a Forge. Blackmetal shot that detonates on impact with an area blast. Usable in handheld and fixed cannons.</td>
    </tr>
  </tbody>
</table>

## Prefabs

All buildable cannon pieces are located in the Vehicle Hammer **Tools** tab.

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
      <td><strong>Cannon (Fixed)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_fixed.png" width="64" alt="Fixed Cannon"/></td>
      <td>Mountable manual cannon for vehicles and bases. Controlled from the vehicle steering wheel or a nearby Cannon Control Center.</td>
    </tr>
    <tr>
      <td><strong>Cannon Control Center</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_control_center.png" width="64" alt="Cannon Control Center"/></td>
      <td>Telescope controller for aiming and firing off-vehicle fixed cannons in 4 directional groups (Forward, Back, Left, Right).</td>
    </tr>
    <tr>
      <td><strong>Powder Barrel</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/powder_barrel.png" width="64" alt="Powder Barrel"/></td>
      <td>Explosive barrel (250 HP base) that detonates on incoming damage for traps, ammo depots, or naval warfare.</td>
    </tr>
  </tbody>
</table>

## Cannon Controls & Firing Groups

While using a vehicle **Steering Wheel** or a **Cannon Control Center**:

- **Tap Block:** Fire the currently selected cannon group.
- **Hold Block + W / S:** Tilt all cannons in the active group downward / upward.
- **Hold Block + A / D:** Cycle between the 4 directional groups (Forward, Left, Right, Back), determined by the wheel or control center orientation.

## Configuration

Toggle cannons, tune reload times, and adjust cannonball inventory weight via [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/) (`CannonPrefabConfig` / `CannonConfig`).

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Packaging Note:** Install [ValheimVehiclesFull](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md) for the complete suite, or combine this add-on with `ValheimRAFT` and `VehicleCore`. Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Guides & Links

- [Cannons & Naval Combat Guide](https://github.com/zolantris/ValheimMods/blob/main/src/Cannons/docs/tutorials/Tutorial_Cannons.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
