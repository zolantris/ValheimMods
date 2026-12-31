# VehicleUnderwater

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/Thunderstore/icon.png" width="128" alt="VehicleUnderwater"/>

**VehicleUnderwater** adds submarine ballast depth control, custom water-displacement masks, dry underwater building zones, depth-aware underwater shaders, and camera/shell effects to the **ValheimVehicles v7** modular suite.

## Features

- **Submarine Ballast Provider:** Control target depth, underwater buoyancy, and submerged navigation on compatible vehicles.
- **Dry Underwater Rooms:** Displace water inside submarines and ocean-floor bases using either ready-made cubes or the 8-point Water Mask Creator.
- **WaterZone Editor GUI:** Toggle edit mode to reveal mask colliders and resize or tune zones live.
- **Underwater Rendering:** Depth-aware underwater shaders, shell distortion, and configurable blur effects.
- **Experimental Nautilus Asset:** Bundled support for the Nautilus preset when `AllowExperimentalPrefabs` is enabled in `VehicleCore`.

## Prefabs

All underwater building tools are found in the Vehicle Hammer **Tools** tab.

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
      <td><strong>Water Mask Creator</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket.png" width="64" alt="Water Mask Creator"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterMaskCreator</code>. Place 8 corner points to generate a custom cubic water-displacement zone that hides water inside structures or submarines.</td>
    </tr>
    <tr>
      <td><strong>Water Mask Cubes (2x2 &amp; 4x4)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket.png" width="64" alt="Water Mask Cube"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterMaskCube_2x2</code> and <code>ValheimVehicles_CustomWaterMaskCube_4x4</code>. Snap-friendly ready-made water displacement volumes.</td>
    </tr>
    <tr>
      <td><strong>Water Mask Edit Mode Toggle</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_mask_settings.png" width="64" alt="Water Mask Edit Mode Toggle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_WaterMaskEditModeToggle</code>. Reveals water mask colliders as blue overlays so you can inspect, edit, or delete zones (also accessible via <code>vehicle colliderEditMode</code>).</td>
    </tr>
    <tr>
      <td><strong>Water Mask Eraser</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket_reset.png" width="64" alt="Water Mask Eraser"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipWaterMaskEraser</code>. Removes custom water displacement meshes intersecting the eraser box.</td>
    </tr>
    <tr>
      <td><strong>Nautilus (Experimental)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/nautilus.png" width="64" alt="Nautilus"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehiclePresets_Nautilus</code> (requires <code>AllowExperimentalPrefabs</code> in <code>VehicleCore</code>). Early preview hull inspired by Jules Verne's Nautilus; assets gifted by RacerX. Not balanced for serious survival play yet.</td>
    </tr>
  </tbody>
</table>

## Quick Start

1. Build an enclosed ship hull or underwater base room.
2. Place **Water Mask Cubes** (2x2 or 4x4) or place 8 points with the **Water Mask Creator** to clear water inside the interior.
3. Place a **Water Mask Edit Mode Toggle** (or run `vehicle colliderEditMode`) to inspect zones and interact to open the **WaterZone Editor GUI**.
4. Use the **Water Mask Eraser** to remove any unwanted displacement zones.

## Configuration

Tune underwater visual shaders, overlay render queues, shell distortion, blur, and optional test prefabs in `WaterConfig` and `CustomMeshConfig` via [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/).

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Links & Support

- [Submarines & Dry Underwater Building Tutorial](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleUnderwater/docs/tutorials/Tutorial_Underwater.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Video: Water Overhaul Demo](https://www.youtube.com/watch?v=qlB_sWbFfEA)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
