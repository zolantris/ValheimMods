# Land Vehicles

Build custom tracked land crawlers, cargo haulers, and mobile overland bases with auto-fitted animated treads and wheels. Optionally integrate with **PowerSystem** for Eitr-powered driving and load onto water or rail carriers using **Unified Vehicle Docking**.

**Owning packages:** `zolantris-VehicleLand` & `zolantris-VehicleCore` *(optional: `zolantris-PowerSystem`, `zolantris-Logistics`, `zolantris-Cannons`)*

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
      <td><b>Land Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_land.png" width="64" alt="Land Vehicle"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleLand</code> (<code>Vehicles</code> tab). Terrain-driving chassis supporting Valheim building pieces, storage, cannons, and logistics crates.</td>
    </tr>
    <tr>
      <td><b>Treads &amp; Wheels</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/wheel_single.png" width="64" alt="Land Vehicle Wheel"/></td>
      <td>Automatically fitted beneath the land vehicle chassis based on your footprint and animated with steering and velocity.</td>
    </tr>
    <tr>
      <td><b>Steering Wheel (from VehicleCore)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/steering_wheel.png" width="64" alt="Steering Wheel"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipSteeringWheel</code> (<code>Propulsion</code> tab). Required to drive; its forward direction sets the vehicle front.</td>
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
      <td><b>1. Place Land Vehicle Chassis</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLand/docs/assets/land/land_01_place_chassis.png" width="320" alt="Place Land Vehicle Chassis"/></td>
      <td>Equip the <b>Vehicle Hammer</b>, open the <b>Vehicles</b> tab, and place a <b>Land Vehicle</b> (<code>ValheimVehicles_VehicleLand</code>) on flat terrain.</td>
    </tr>
    <tr>
      <td><b>2. Build Body &amp; Auto-Fitted Treads</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLand/docs/assets/land/land_02_treads_and_build.png" width="320" alt="Land Vehicle Treads and Build"/></td>
      <td>Add floors, walls, storage, cannons, or logistics crates plus a <b>Steering Wheel</b> facing forward. Treads and wheels automatically resize and fit underneath your hull footprint.</td>
    </tr>
    <tr>
      <td><b>3. Drive Overland &amp; Climb Slopes</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLand/docs/assets/land/land_03_driving_terrain.png" width="320" alt="Driving Land Vehicle Overland"/></td>
      <td>Press <b>E</b> on the Steering Wheel to drive. Use <b>W / S</b> for speed tiers and <b>A / D</b> to turn across terrain, hills, and biome trails.</td>
    </tr>
    <tr>
      <td><b>4. Eitr Power &amp; Carrier Docking (Optional)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLand/docs/assets/land/land_04_eitr_and_carrier.png" width="320" alt="Eitr Power and Carrier Docking"/></td>
      <td>With <code>PowerSystem</code> installed, add an <b>Eitr Power Storage</b> / generator onboard for Eitr-powered driving (free-energy fallback when absent). Add a <b>Vehicle Dock Tie-Off</b> to load your crawler onto ships or rail cars.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Driving:** Same Steering Wheel controls as water vehicles (`W` / `S` speed tiers, `A` / `D` turn, `E` enter/exit helm).
- **Docking & Transport:** Mount a `Vehicle Dock Tie-Off` (`ValheimVehicles_DockAttachpoint`) to dock at a Vehicle Station or tether onto a carrier ship / Rail Platform.
- **Video Demo:** [Watch Video: Vehicle Dock — Land to Water (YouTube)](https://youtu.be/iJSqmvJZlzo)

---

## Key Config Options

- Tune slope handling, driving speeds, and optional Eitr power requirements in BepInEx Configuration Manager (see [ValheimRAFT_AutoDoc.md](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)).

---

## Troubleshooting & Multiplayer Notes

- **Stuck on steep terrain or uneven ground:** Reposition using a **Vehicle Dock Tie-Off** (`Shift + E` hand-hauling) or run `vehicle creative` / `vehicle fixNearbyVehiclePositions` to recover.
- **No `PowerSystem` installed:** Land vehicles drive normally with zero Eitr cost.

---

## Further Reading

- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Eitr Power System](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
- [Automated Logistics Crates](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
