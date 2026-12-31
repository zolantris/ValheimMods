# Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks

Take your ship and airship engineering further with **V4 Hull sets**, custom floatation markers, collision boundary chunks, vehicle build-mode locks, ramming prows, ocean-floor piers, onboard farming, and flight mode.

**Owning packages:** `zolantris-ValheimRAFT` & `zolantris-VehicleCore`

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
      <td><b>V4 Hull Sets (Wood &amp; Iron)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_center_wood.png" width="64" alt="V4 Hull Bow"/></td>
      <td>Bows, aft sterns, side ribs, expanders, 2x2/4x4 floors, keels, walls, seals, railings, and reinforced iron porthole windows (<code>Hull</code> tab).</td>
    </tr>
    <tr>
      <td><b>Custom Floatation Marker</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/sailing_boat_float.png" width="64" alt="Custom Floatation Marker"/></td>
      <td>Prefab ID: <code>ValheimVehicles_CustomWaterFloatation</code> (<code>Tools</code> tab). Overrides waterline height when <code>HullFloatationColliderLocation = Custom</code>.</td>
    </tr>
    <tr>
      <td><b>Boundary Chunk Addition &amp; Eraser</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/border_all.png" width="64" alt="Boundary Chunk Addition"/></td>
      <td><code>2x2</code>, <code>4x4</code>, <code>8x8</code>, and <code>16x16</code> boxes (<code>Tools</code> tab) plus <code>ValheimVehicles_ShipChunkBoundaryEraser</code> to constrain collision hulls.</td>
    </tr>
    <tr>
      <td><b>Vehicle Build Mode Toggle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/construction.png" width="64" alt="Vehicle Build Mode Toggle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_BuildModeToggle</code> (<code>Tools</code> tab). Cycles a vehicle between <b>Expandable</b>, <b>Fixed</b>, and <b>Disabled</b>.</td>
    </tr>
    <tr>
      <td><b>Ram Stakes &amp; Ram Blades</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_top.png" width="64" alt="Ram Blade"/></td>
      <td>Wood/Iron Ram Stakes (1x2, 2x4) and Iron Ram Blades (top, bottom, left, right) in <code>Structure</code> tab for piercing and crushing collisions.</td>
    </tr>
    <tr>
      <td><b>Dirt Floor (1x1 &amp; 2x2)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/dirtfloor_icon.png" width="64" alt="Dirt Floor"/></td>
      <td>Prefab ID: <code>MBDirtFloor_1x1</code> / <code>MBDirtFloor_2x2</code> (<code>Structure</code> tab). Cultivatable soil for growing crops aboard vehicles.</td>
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
      <td><b>1. Assemble a V4 Hull</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_01_v4_hull_assembly.png" width="320" alt="V4 Hull Assembly"/></td>
      <td>Start with centerline <b>Keels</b> and <b>Floors</b>, add <b>Ribs</b> and <b>Expanders</b> to shape width, seal bow/stern with <b>Bows</b>, <b>Aft</b>, and <b>Seals</b>, and finish with <b>Iron Porthole Windows</b> for protected visibility.</td>
    </tr>
    <tr>
      <td><b>2. Set Custom Floatation Height</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_02_custom_floatation_marker.png" width="320" alt="Custom Floatation Marker"/></td>
      <td>If using <code>HullFloatationColliderLocation = Custom</code>, place the <b>Custom Floatation Marker</b> at the deck level you want sitting at the waterline.</td>
    </tr>
    <tr>
      <td><b>3. Shape Collision with Boundary Chunks</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_03_boundary_chunks.png" width="320" alt="Boundary Chunks"/></td>
      <td>Place <b>Boundary Chunk Addition</b> boxes to constrain which sections generate collision hulls. Pieces outside these boxes can phase through terrain. Use the <b>Boundary Chunk Eraser</b> to remove boxes.</td>
    </tr>
    <tr>
      <td><b>4. Lock Structure with Build Mode Toggle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_04_build_mode_toggle.png" width="320" alt="Build Mode Toggle"/></td>
      <td>Place and interact with the <b>Vehicle Build Mode Toggle</b> to switch between <b>Expandable</b> (freely build), <b>Fixed</b> (structure locked), and <b>Disabled</b> (no edits allowed).</td>
    </tr>
    <tr>
      <td><b>5. Fit Rams, Piers &amp; Dirt Floors</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_05_rams_piers_dirt.png" width="320" alt="Rams Piers and Dirt Floors"/></td>
      <td>Mount <b>Ram Stakes</b> or <b>Ram Blades</b> on your bow to smash rocks and creatures. Place <b>Ocean-Floor Piers</b> (<code>MBPier_Pole</code> / <code>MBPier_Stone</code>) at harbors and <b>Dirt Floors</b> aboard ships for mobile farms.</td>
    </tr>
    <tr>
      <td><b>6. Airship &amp; Flight Mode</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/advanced_building/build_06_airship_flight.png" width="320" alt="Airship Flight Mode"/></td>
      <td>When flight mode is enabled in config/vehicle controls, ascend above terrain and water from the helm. Flight always allows stopping immediately without an anchor.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Creative Build Mode:** Run `vehicle creative` (or toggle it in `VehicleUIPanel > Local Settings`) to freeze pitch/roll and build accurately.
- **Clear Boundary Chunks:** Run `vehicle clearBoundaryChunkData` to reset boundary chunk boxes and rebuild the convex hull.
- **Floatation Mode (`HullFloatationColliderLocation`):**
  - `Fixed` (default): Locked at <code>0</code> for maximum stability.
  - `Average`: Average height of all attached pieces.
  - `AverageVehiclePieces`: Average height of hull pieces only (ignores tall masts).
  - `Center`: Midpoint between highest and lowest hull pieces.
  - `Custom`: Uses the placed <b>Custom Floatation Marker</b>.

---

## Key Config Options

- `HullFloatationColliderLocation` (`Fixed` default): Global floatation height mode for V2 WaterVehicles.
- `fixPlanBuildPositionIssues`: Enables local-position compatibility when pasting PlanBuild blueprints onto moving vehicles.
- See [ValheimRAFT_AutoDoc.md](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md) for all hull, flight, and ram config entries.

---

## Troubleshooting & Multiplayer Notes

- **Ship sinks after adding hull pieces:** Switch `HullFloatationColliderLocation` back to `Fixed` and add/remove one piece to trigger recalculation.
- **Legacy Iron Hull Slabs:** Old V2/V3 hull slabs remain temporarily under the `Deprecated` tab for save compatibility. Prefer V4 Hull Floors on new builds.
- **Large ships near shoreline buildings:** Waves can briefly tilt hulls as zones load; leave clearance near docks or lock the vessel via [Unified Vehicle Docking](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md).

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Submarines & Dry Underwater Building](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleUnderwater/docs/tutorials/Tutorial_Underwater.md)
- [Vehicle GUI, Commands & Blueprint Snapshots](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md)
- [Cannons & Naval Combat](https://github.com/zolantris/ValheimMods/blob/main/src/Cannons/docs/tutorials/Tutorial_Cannons.md)
