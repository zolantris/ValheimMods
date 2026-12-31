# ValheimRAFT — Basics

A quick-start guide to installing **ValheimVehicles v7**, building your first water vehicle, steering with sails or engine overrides, using anchors, and hauling with dock tie-offs.

---

## Requirements & Installation

- Valheim (Deep North `1.0.15`+)
- [BepInEx 5.x](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/)
- [Jotunn](https://thunderstore.io/c/valheim/p/ValheimModding/Jotunn/)
- **ValheimRAFT** (lite water-vehicle package — automatically installs `VehicleCore` and `VehicleTools`)
  - Want every v7 add-on (Land, Cannons, PowerSystem, Logistics, Rails, Underwater, Swivels)? Install [ValheimVehiclesFull](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md) instead.

> [!TIP]
> Install everything through [r2modman](https://thunderstore.io/package/ebkr/r2modman/) (or Hexium.gg). On multiplayer servers, install the exact same modular packages and versions on both server and clients.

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
      <td><b>Vehicle Hammer</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_hammer.png" width="64" alt="Vehicle Hammer"/></td>
      <td>Primary build tool for all ValheimVehicles pieces. Craft at a Workbench and right-click to open modular tabs.</td>
    </tr>
    <tr>
      <td><b>Water Vehicle Base</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_water.png" width="64" alt="Water Vehicle Base"/></td>
      <td>Prefab ID: <code>ValheimVehicles_WaterVehicleShip</code> (<code>Vehicles</code> tab). Physics anchor placed on the water surface.</td>
    </tr>
    <tr>
      <td><b>Steering Wheel</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/steering_wheel.png" width="64" alt="Steering Wheel"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipSteeringWheel</code> (<code>Propulsion</code> tab). Controls heading and speed; its facing direction sets forward.</td>
    </tr>
    <tr>
      <td><b>Rudders &amp; Sails</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/raftmast.png" width="64" alt="Raft Sail"/></td>
      <td>Add rudders (<code>rudder_basic</code>, advanced single/twin) and sails (<code>Raft</code>, <code>Karve</code>, <code>Viking</code>, <code>Drakkal</code>, or <code>Custom Sail</code>) from the <code>Propulsion</code> tab.</td>
    </tr>
    <tr>
      <td><b>Ship Anchor</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/anchor_full_wood.png" width="64" alt="Ship Anchor"/></td>
      <td>Prefab ID: <code>ValheimVehicles_ShipAnchor_Wood</code> (<code>Propulsion</code> tab). Physically holds position when lowered to terrain or seabed.</td>
    </tr>
    <tr>
      <td><b>Boarding Ramp</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/boarding_ramp.png" width="64" alt="Boarding Ramp"/></td>
      <td>Prefab ID: <code>MBBoardingRamp</code> / <code>MBBoardingRamp_Wide</code> (<code>Structure</code> tab). Extendable plank bridge resting on water or shoreline.</td>
    </tr>
    <tr>
      <td><b>Vehicle Dock Tie-Off</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/dock_tie_off.png" width="64" alt="Vehicle Dock Tie-Off"/></td>
      <td>Prefab ID: <code>ValheimVehicles_DockAttachpoint</code> (<code>Structure</code> tab). Used for docking, tethering (<code>E</code>), and hand-hauling (<code>Shift + E</code>).</td>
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
      <td><b>1. Craft &amp; Open Vehicle Hammer</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_01_vehicle_hammer_menu.png" width="320" alt="Vehicle Hammer Menu"/></td>
      <td>Craft the <b>Vehicle Hammer</b> at a Workbench, equip it, and right-click to open the modular build menu (<code>Vehicles</code>, <code>Hull</code>, <code>Propulsion</code>, <code>Structure</code>, <code>Tools</code>, and installed add-on tabs).</td>
    </tr>
    <tr>
      <td><b>2. Place Water Vehicle Base</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_02_place_water_base.png" width="320" alt="Place Water Vehicle Base"/></td>
      <td>Find open water and place a <b>Water Vehicle Base</b> (<code>ValheimVehicles_WaterVehicleShip</code>) on the water surface. Every ship piece attaches to this core.</td>
    </tr>
    <tr>
      <td><b>3. Build Deck, Wheel &amp; Sail</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_03_first_raft_built.png" width="320" alt="First Raft Built"/></td>
      <td>Place hull floor pieces from the <b>Hull</b> tab, add a <b>Steering Wheel</b> facing the direction you want to sail, and place at least one sail mast.</td>
    </tr>
    <tr>
      <td><b>4. Take the Helm &amp; Sail</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_04_sailing_controls_hud.png" width="320" alt="Sailing Controls HUD"/></td>
      <td>Press <b>E</b> on the Steering Wheel to take the helm. Use <b>W / S</b> to step between stopped, slow, half, and full speed, and <b>A / D</b> to steer.</td>
    </tr>
    <tr>
      <td><b>5. Custom 3/4-Point Sail (Optional)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_05_custom_sail_points.png" width="320" alt="Custom Sail Points"/></td>
      <td>Select the 3- or 4-corner <b>Custom Sail</b> and click corner points on your masts. Sail power scales with area. Drop custom <code>.png</code> logos in the plugin <code>Assets</code> folder.</td>
    </tr>
    <tr>
      <td><b>6. Anchor &amp; Boarding Ramp</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_06_anchor_and_ramp.png" width="320" alt="Anchor and Boarding Ramp"/></td>
      <td>Place a <b>Ship Anchor</b> to hold position on water and a <b>Boarding Ramp</b> for easy loading and shore access. Interact with either piece using <b>E</b>.</td>
    </tr>
    <tr>
      <td><b>7. Dynamic Bed Spawn (Optional)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/basics/basics_07_dynamic_bed_spawn.png" width="320" alt="Dynamic Bed Spawn"/></td>
      <td><b>DynamicLocations</b> (bundled inside <code>VehicleCore</code>) automatically tracks claimed beds and logout spots on moving ships so you respawn aboard even after the vessel moves.</td>
    </tr>
  </tbody>
</table>

---

## Propulsion Options

<table>
  <thead>
    <tr>
      <th>Option</th>
      <th>BepInEx Config</th>
      <th>Values</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><b>Wind (Sails)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/engine_speed_config_default.png" width="320" alt="Default Wind Config"/></td>
      <td><code>Rudder Slow Speed = 5</code><br/><code>Rudder Half Speed = 0</code><br/><code>Rudder Full Speed = 0</code></td>
      <td>Default mode. Place sails to harness wind power. Larger and more numerous sails increase speed.</td>
    </tr>
    <tr>
      <td><b>Engine (Rudder Override)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/engine_speed_config_overrides.png" width="320" alt="Engine Rudder Override Config"/></td>
      <td><code>Rudder Slow Speed = 5</code><br/><code>Rudder Half Speed = 30</code><br/><code>Rudder Full Speed = 15</code></td>
      <td>Set non-zero half/full rudder speeds in config to add engine-like thrust against the wind. Additive with sail force.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

<table>
  <thead>
    <tr>
      <th>Input</th>
      <th>Action</th>
    </tr>
  </thead>
  <tbody>
    <tr><td><code>W</code> / <code>S</code></td><td>Increase / decrease speed tier (stopped, slow, half, full)</td></tr>
    <tr><td><code>A</code> / <code>D</code></td><td>Turn left / right (faster turn response at lower speeds)</td></tr>
    <tr><td><code>E</code> on Wheel</td><td>Board / leave the helm</td></tr>
    <tr><td><code>Shift + E</code> on Dock Tie-Off</td><td>Grab and haul an undocked/unanchored vehicle by hand</td></tr>
  </tbody>
</table>

### Map and Minimap Pins

All vehicles appear on the minimap with type-specific icons (<code>V:&lt;name&gt;</code> or <code>V:Unnamed</code>). Configure the vehicle name, floatation height, ocean sway, and snapshots in the unified **Vehicle UI Panel** — see the [Vehicle GUI & Snapshots Guide](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md).

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/vehicle_map_pins_all.png" width="400" alt="Vehicle Map Pins"/>

<table>
  <thead>
    <tr>
      <th>Vehicle Type</th>
      <th>Icon</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><b>Water Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_water.png" width="40" alt="Water Vehicle Icon"/></td>
      <td>Ships and rafts sailing on the ocean surface.</td>
    </tr>
    <tr>
      <td><b>Air Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_air.png" width="40" alt="Air Vehicle Icon"/></td>
      <td>Flying vessels operating above terrain and water.</td>
    </tr>
    <tr>
      <td><b>Land Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_land.png" width="40" alt="Land Vehicle Icon"/></td>
      <td>Tracked/wheeled vehicles traveling overland (requires <code>VehicleLand</code>).</td>
    </tr>
  </tbody>
</table>

---

## Vehicle Hauling (Dock Tie-Off)

Hauling lets you drag an undocked, unanchored vehicle short distances on land or near shore using a **Vehicle Dock Tie-Off** (`ValheimVehicles_DockAttachpoint`, formerly Rope Anchor hauling). Hauling drains stamina while moving; stop moving to regenerate stamina before hitting zero.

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
      <td><b>1. Start Hauling</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/haul1_start.png" width="260" alt="Start Hauling"/></td>
      <td>Walk up to a <b>Vehicle Dock Tie-Off</b> on the vehicle and hold <b>Shift + E</b> to grab the haul line.</td>
    </tr>
    <tr>
      <td><b>2. Pull Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/haul2_pull_vehicle.png" width="260" alt="Pull Vehicle"/></td>
      <td>Walk in the direction you want the vehicle to move while watching your stamina bar.</td>
    </tr>
    <tr>
      <td><b>3. Stop &amp; Rest</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/docs/assets/haul3_stop.png" width="260" alt="Stop and Rest"/></td>
      <td>Stop moving near the vehicle to let stamina recover. Release <b>Shift + E</b> to drop the rope.</td>
    </tr>
  </tbody>
</table>

---

## Key Config Options

- `HullFloatationColliderLocation` (`Fixed` default): Controls how hull pieces influence floatation height.
- `VisibleVehicleRadius` (`75` default): Distance at which vehicle pins appear on the minimap.
- `ServerRaftUpdateZoneInterval`: Server zone-check frequency (tune higher on low-spec servers).
- `fixPlanBuildPositionIssues`: Enables PlanBuild coordinate fix patches.
- Full reference: [ValheimRAFT_AutoDoc.md](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md).

---

## Troubleshooting & Multiplayer Notes

- **Vehicle looks like a box:** Verify `ValheimRAFT`, `VehicleCore`, `VehicleTools`, and `Jotunn` are installed via r2modman. Run `vehicle recover` near legacy rafts.
- **Vehicle sank underground or split apart on zone load:** Stand nearby and run `vehicle fixNearbyVehiclePositions`. Admins can run `vehicle fixAllVehiclePositions 30 1000`.
- **Use Creative Mode when building with rotation mods:** Run `vehicle creative` to hold the ship stationary while placing pieces.
- **Dedicated Servers:** Keep server and all clients on matching v7 package versions.

---

## Further Reading

- [Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_AdvancedBuilding.md)
- [Vehicle GUI, Commands & Blueprint Snapshots](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
