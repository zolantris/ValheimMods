# Submarines & Dry Underwater Building

Build watertight submarines and ocean-floor bases using **Water Mask Cubes**, the 8-point **Water Mask Creator**, the **WaterZone Editor GUI**, ballast depth controls, and depth-aware underwater rendering.

**Owning packages:** `zolantris-VehicleUnderwater` & `zolantris-VehicleCore`

---

## Prefabs & Items

All underwater building tools are located in the Vehicle Hammer **Tools** tab.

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
      <td><b>Water Mask Creator</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket.png" width="64" alt="Water Mask Creator"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterMaskCreator</code>. Place 8 corner points to generate a custom cubic water-displacement zone that hides water inside structures or submarines.</td>
    </tr>
    <tr>
      <td><b>Water Mask Cubes (2x2 &amp; 4x4)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket.png" width="64" alt="Water Mask Cube"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterMaskCube_2x2</code> and <code>ValheimVehicles_CustomWaterMaskCube_4x4</code>. Snap-friendly ready-made dry interior volumes.</td>
    </tr>
    <tr>
      <td><b>Water Mask Edit Mode Toggle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_mask_settings.png" width="64" alt="Water Mask Edit Mode Toggle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_WaterMaskEditModeToggle</code>. Reveals water mask colliders as color-coded overlays and opens the <b>WaterZone Editor GUI</b>.</td>
    </tr>
    <tr>
      <td><b>Water Mask Eraser</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket_reset.png" width="64" alt="Water Mask Eraser"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipWaterMaskEraser</code>. Removes custom water displacement meshes intersecting the eraser box.</td>
    </tr>
    <tr>
      <td><b>Nautilus (Experimental)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/nautilus.png" width="64" alt="Nautilus Experimental"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehiclePresets_Nautilus</code>. Requires <code>AllowExperimentalPrefabs</code> in <code>VehicleCore</code>. Early preview hull not yet balanced for survival play.</td>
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
      <td><b>1. Place Water Masks Inside Hull</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/docs/assets/underwater/underwater_01_place_water_masks.png" width="320" alt="Place Water Mask Cubes"/></td>
      <td>Build an enclosed ship hull or seafloor base room. Place snap-friendly <b>Water Mask Cubes</b> (2x2 or 4x4) or place 8 corner points with the <b>Water Mask Creator</b> to carve out dry space.</td>
    </tr>
    <tr>
      <td><b>2. Reveal Mask Overlays</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/docs/assets/underwater/underwater_02_edit_mode_overlays.png" width="320" alt="Water Mask Edit Mode Overlays"/></td>
      <td>Place a <b>Water Mask Edit Mode Toggle</b> (or run <code>vehicle colliderEditMode</code>) to reveal active water mask volumes as color-coded translucent boxes for easy inspection.</td>
    </tr>
    <tr>
      <td><b>3. Edit Masks in WaterZone Editor</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/docs/assets/underwater/underwater_03_waterzone_editor_ui.png" width="320" alt="WaterZone Editor Panel UI"/></td>
      <td>Open the <b>WaterZone Editor</b> to see every active mask with matching color swatches (auto-selects the mask you are standing in). Toggle <b>Hide Water</b> vs <b>Water Zone Only</b> or delete unwanted zones.</td>
    </tr>
    <tr>
      <td><b>4. Submerge with Ballast Control</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/docs/assets/underwater/underwater_04_submarine_submerged.png" width="320" alt="Submerged Submarine Exterior"/></td>
      <td>Pilot your vessel beneath the surface using submarine ballast depth controls. Depth-aware underwater shaders, shell distortion, and lit porthole windows activate automatically.</td>
    </tr>
    <tr>
      <td><b>5. Enjoy Dry Underwater Interiors</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleUnderwater/docs/assets/underwater/underwater_05_dry_interior.png" width="320" alt="Dry Underwater Interior View"/></td>
      <td>Walk inside your submerged cabin or seafloor outpost — water remains cleanly displaced outside your porthole windows while inside stays dry.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Toggle Overlay Edit Mode:** Interact with `Water Mask Edit Mode Toggle` or run `vehicle colliderEditMode`.
- **WaterZone Editor (`WaterZoneEditorPanel`):** Select any active mask by color swatch, switch modes (`Hide Water` / `Water Zone Only`), or delete zones.
- **Eraser Tool:** Place `Water Mask Eraser` intersecting any custom water mask you want removed.
- **Video Demo:** [Watch Video: Water Overhaul Demo (YouTube)](https://www.youtube.com/watch?v=qlB_sWbFfEA)

---

## Key Config Options

- Tune underwater shaders, overlay render queues, shell distortion, blur, and test prefabs in `WaterConfig` and `CustomMeshConfig` via BepInEx Configuration Manager.
- `AllowExperimentalPrefabs` (in `VehicleCore`): Enables the experimental `Nautilus` preset hull.

---

## Troubleshooting & Multiplayer Notes

- **Water still visible inside room:** Turn on Edit Mode (`vehicle colliderEditMode`) to inspect gaps between Water Mask Cubes or switch the mask mode to hide water properly.
- **Cannot remove a mask:** Either delete it directly in **WaterZone Editor** or place a **Water Mask Eraser** overlapping its bounds.

---

## Further Reading

- [Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_AdvancedBuilding.md)
- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md)
