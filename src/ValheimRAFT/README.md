# ValheimRAFT

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/Thunderstore/icon.png" width="128" alt="ValheimRAFT"/>

**ValheimRAFT** is the lite **water-vehicle package** of the **ValheimVehicles v7** modular suite. Build custom sailing ships and rafts on the water using Valheim's building pieces, V4 ship hulls, sails, masts, rudders, anchors, and boarding ramps.

This package automatically installs `zolantris-VehicleCore` (shared physics, Vehicle Hammer, Vehicle GUI, swivels, mechanisms, and Vehicle Station) and `zolantris-VehicleTools` (classic ropes, ladders, harness, and dock points).

## v7 Modular Release

In **v7.0.0**, the monolithic mod was split into independent packages so players can install only what they want:

- **ValheimRAFT (this package)** is the **lite raft and water-vehicle experience**.
- **Want everything you had in v6?** Install [ValheimVehiclesFull](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md) — a code-free metapackage that installs ValheimRAFT plus every optional add-on below.
- **Want to mix and match?** Keep ValheimRAFT and install only the add-ons you want.
- **Existing builds are preserved.** All `ValheimVehicles_*` prefab names and saved ZDO keys remain unchanged. Pieces from uninstalled add-ons remain safely preserved as placeholders showing which package to install, and restore automatically when that package is added. Keep a world backup before any major upgrade.
- **Beta channel:** Preview builds move to **ValheimVehicles-Beta** (monolith-only). `ValheimRAFTBETA` is deprecated after v7.

> [!NOTE]
> Equip the Vehicle Hammer in-game and open **Mod Info > Mod Messages** to see upgrade notices. Client seen state is saved in `BepInEx/config/zolantris-ValheimRAFT/ClientState.json`.

### Optional Add-On Modules

```mermaid
flowchart TD
  MU["ModUtils"]
  VC["VehicleCore"]
  VT["VehicleTools"]
  VR["ValheimRAFT\n(Lite Water)"]
  VL["VehicleLand"]
  CN["Cannons"]
  LG["Logistics"]
  RL["VehicleRails"]
  UW["VehicleUnderwater"]
  PS["PowerSystem\n(Standalone)"]

  MU --> VC
  MU --> PS
  VC --> VT
  VT --> VR
  VC -. add-on .-> VL
  VC -. add-on .-> CN
  VC -. add-on .-> LG
  VC -. add-on .-> RL
  VC -. add-on .-> UW
```

| Package | Features | Docs |
| --- | --- | --- |
| `zolantris-VehicleLand` | Land vehicles, treads, and wheels | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLand/README.md) |
| `zolantris-Cannons` | Fixed & handheld cannons, cannonballs, powder barrels, targeting | [README](https://github.com/zolantris/ValheimMods/blob/main/src/Cannons/README.md) |
| `zolantris-PowerSystem` | Standalone Eitr power network, generators, storage, conduits, pylons | [README](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md) |
| `zolantris-Logistics` | Supply, Demand, Buffer, and Collector logistics crates | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/README.md) |
| `zolantris-VehicleRails` | Automated rail networks, pylon routes, schedules, Rail Platforms | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/README.md) |
| `zolantris-VehicleUnderwater` | Submarines, ballast control, water masks, dry underwater zones | [README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleUnderwater/README.md) |

## Contents

- [Compatibility Matrix](#compatibility-matrix)
- [Features](#features)
- [Prefabs](#prefabs)
- [Deprecated Prefabs](#deprecated-prefabs)
- [Hull Mechanics](#hull-mechanics)
- [Custom Sail Textures](#custom-sail-textures)
- [Dependencies](#dependencies)
- [Tutorials](#tutorials)
- [Client, Server & SinglePlayer Support](#client-server-and-singleplayer-support)
- [Mod Support & Graphics](#mod-support-and-graphics)
- [FAQs](#faqs)
- [Community, Issues & Support](#community-issues-and-support)

## Compatibility Matrix

| ValheimRAFT Version | Valheim Version | Compatibility |
| --- | --- | --- |
| `7.0.0+` | Deep North `1.0.15` (modular suite) | Compatible |
| `5.0.0–6.x` | Deep North `1.0.15` (legacy monolith) | Legacy |
| `<5.0.0` (e.g. `4.2.2`) | Ashlands Update (early access) | Legacy |

## Features

- Build custom rafts and sailing ships on water using Valheim's building pieces and V4 wood/iron hull sets.
- Tiered sails (Raft, Karve, Viking, Drakkal) plus customizable 3-corner and 4-corner sails where each sail contributes to total ship speed.
- Basic and advanced single/twin rudders that turn with the steering wheel and relocate ship wake effects.
- Physical wood/chain ship anchors that stop and hold your vessel when reaching the seabed or land (synced across clients).
- Extendable boarding ramps (normal and wide) with automatic sea collision.
- Tiered structural masts (levels 1–3) for rigging custom sail layouts.
- Universal **Vehicle Edge Grab & Convex-Hull Climbing**: swim up to any vehicle edge, press `E` / `Use`, climb 360° around the hull perimeter, and mantle onto the deck ([Guide](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md)).
- **Unified Vehicle Docking:** Two-phase rotate-then-translate docking at Plains-tier Vehicle Stations (`90°`/`45°` level world alignment, kinematic zero-damage lock, HUD prompt & hotkey, and Vehicle-to-Vehicle / Rail towing) ([Guide](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)).
- Flight support and full VehicleCore physics, Vehicle Hammer, and Vehicle GUI integration.

## Prefabs

All water-vehicle pieces are found in the **Vehicle Hammer** build menu (provided by `VehicleCore`).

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
      <td><strong>V4 Hull Bows</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_center_wood.png" width="64" alt="V4 Hull Bow Center Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_left_wood.png" width="64" alt="V4 Hull Bow Curved Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_right_wood.png" width="64" alt="V4 Hull Bow Curved Right Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_left_wood.png" width="64" alt="V4 Hull Bow Triangle Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_right_wood.png" width="64" alt="V4 Hull Bow Triangle Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_center_iron.png" width="64" alt="V4 Hull Bow Center Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_left_iron.png" width="64" alt="V4 Hull Bow Curved Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_right_iron.png" width="64" alt="V4 Hull Bow Curved Right Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_left_iron.png" width="64" alt="V4 Hull Bow Triangle Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_right_iron.png" width="64" alt="V4 Hull Bow Triangle Right Iron"/>
      </td>
      <td>Wood and Iron hull bow pieces (Left, Center, Right; Curved and Triangle variants). Affects vehicle floatation based on your hull floatation config.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Aft</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_center_wood.png" width="64" alt="V4 Hull Aft Center Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_left_wood.png" width="64" alt="V4 Hull Aft Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_wood.png" width="64" alt="V4 Hull Aft Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_center_iron.png" width="64" alt="V4 Hull Aft Center Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_left_iron.png" width="64" alt="V4 Hull Aft Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_iron.png" width="64" alt="V4 Hull Aft Right Iron"/>
      </td>
      <td>Wood and Iron hull stern/aft pieces (Left, Center, Right variants) for sealing the rear of V4 ship hulls.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Sides &amp; Ribs</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_wood.png" width="64" alt="V4 Hull Side Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_iron.png" width="64" alt="V4 Hull Side Iron"/>
      </td>
      <td>Wood and Iron side ribs and angled hull sections for shaping custom vessels.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Floors &amp; Slabs (2x2 &amp; 4x4)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_2x2_wood.png" width="64" alt="V4 Hull Floor 2x2 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_4x4_wood.png" width="64" alt="V4 Hull Floor 4x4 Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_2x2_iron.png" width="64" alt="V4 Hull Floor 2x2 Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_4x4_iron.png" width="64" alt="V4 Hull Floor 4x4 Iron"/>
      </td>
      <td>Wood and Iron flat hull deck and bottom slabs used to form watertight ship floors.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Keels (2x4)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_left_wood.png" width="64" alt="V4 Hull Keel Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_right_wood.png" width="64" alt="V4 Hull Keel Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_left_iron.png" width="64" alt="V4 Hull Keel Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_right_iron.png" width="64" alt="V4 Hull Keel Right Iron"/>
      </td>
      <td>Left and Right Wood and Iron keel pieces (2x4) for building the lower centerline of V4 hulls.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Rib Expanders</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_left_wood.png" width="64" alt="V4 Hull Rib Expander Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_right_wood.png" width="64" alt="V4 Hull Rib Expander Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_left_iron.png" width="64" alt="V4 Hull Rib Expander Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_right_iron.png" width="64" alt="V4 Hull Rib Expander Right Iron"/>
      </td>
      <td>Left and Right Wood and Iron hull expanders that widen and seal smoothly with other V4 hull pieces.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Walls (2x1, 2x2, 4x4)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x1_wood.png" width="64" alt="V4 Hull Wall 2x1 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x2_wood.png" width="64" alt="V4 Hull Wall 2x2 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_4x4_wood.png" width="64" alt="V4 Hull Wall 4x4 Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x1_iron.png" width="64" alt="V4 Hull Wall 2x1 Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x2_iron.png" width="64" alt="V4 Hull Wall 2x2 Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_4x4_iron.png" width="64" alt="V4 Hull Wall 4x4 Iron"/>
      </td>
      <td>Wood and Iron hull walls in 2x1, 2x2, and 4x4 sizes, plus matching hull seals and railings below.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Seals</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_bow_left_wood.png" width="64" alt="V4 Hull Seal Bow Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_bow_right_wood.png" width="64" alt="V4 Hull Seal Bow Right Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_corner_left_wood.png" width="64" alt="V4 Hull Seal Corner Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_corner_right_wood.png" width="64" alt="V4 Hull Seal Corner Right Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_expander_left_wood.png" width="64" alt="V4 Hull Seal Expander Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_expander_right_wood.png" width="64" alt="V4 Hull Seal Expander Right Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_tri_bow_left_wood.png" width="64" alt="V4 Hull Seal Triangle Bow Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_tri_bow_right_wood.png" width="64" alt="V4 Hull Seal Triangle Bow Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_bow_left_iron.png" width="64" alt="V4 Hull Seal Bow Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_bow_right_iron.png" width="64" alt="V4 Hull Seal Bow Right Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_corner_left_iron.png" width="64" alt="V4 Hull Seal Corner Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_corner_right_iron.png" width="64" alt="V4 Hull Seal Corner Right Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_expander_left_iron.png" width="64" alt="V4 Hull Seal Expander Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_expander_right_iron.png" width="64" alt="V4 Hull Seal Expander Right Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_tri_bow_left_iron.png" width="64" alt="V4 Hull Seal Triangle Bow Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_seal_tri_bow_right_iron.png" width="64" alt="V4 Hull Seal Triangle Bow Right Iron"/>
      </td>
      <td>Wood and Iron hull seal pieces (Bow, Corner, Expander, and Triangle Bow; Left and Right variants) for closing gaps along V4 hulls.</td>
    </tr>
    <tr>
      <td><strong>V4 Hull Rails</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_straight_wood.png" width="64" alt="V4 Hull Rail Straight Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_connector_wood.png" width="64" alt="V4 Hull Rail Connector Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_25deg_wood.png" width="64" alt="V4 Hull Rail 25deg Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_45deg_wood.png" width="64" alt="V4 Hull Rail 45deg Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_corner_wood.png" width="64" alt="V4 Hull Rail Corner Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_prow_corner_left_wood.png" width="64" alt="V4 Hull Rail Prow Corner Left Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_prow_corner_right_wood.png" width="64" alt="V4 Hull Rail Prow Corner Right Wood"/>
        <br/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_straight_iron.png" width="64" alt="V4 Hull Rail Straight Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_connector_iron.png" width="64" alt="V4 Hull Rail Connector Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_25deg_iron.png" width="64" alt="V4 Hull Rail 25deg Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_45deg_iron.png" width="64" alt="V4 Hull Rail 45deg Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_corner_iron.png" width="64" alt="V4 Hull Rail Corner Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_prow_corner_left_iron.png" width="64" alt="V4 Hull Rail Prow Corner Left Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rail_prow_corner_right_iron.png" width="64" alt="V4 Hull Rail Prow Corner Right Iron"/>
      </td>
      <td>Wood and Iron hull railings (Straight, Connector, 25deg, 45deg, Corner, and Left/Right Prow Corner variants).</td>
    </tr>
    <tr>
      <td><strong>Window Porthole Walls &amp; Floors</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_2x2.png" width="64" alt="Window Porthole Wall 2x2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_4x4.png" width="64" alt="Window Porthole Wall 4x4"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_6x4.png" width="64" alt="Window Porthole Wall 6x4"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_8x4.png" width="64" alt="Window Porthole Wall 8x4"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_window_porthole_iron_4x4.png" width="64" alt="Window Porthole Floor 4x4"/>
      </td>
      <td>Reinforced Iron porthole walls (2x2, 4x4, 6x4, 8x4) and floors (4x4) for protected visibility. Half the health of solid hull pieces.</td>
    </tr>
    <tr>
      <td><strong>Rudder (Basic)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rudder_basic.png" width="64" alt="Basic Rudder"/></td>
      <td>Basic raft rudder (<code>Propulsion</code> tab, 10 Wood). Pivots with steering wheel input; the first rudder sets the ship wake position.</td>
    </tr>
    <tr>
      <td><strong>Rudder (Advanced Single)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_single_wood.png" width="64" alt="Advanced Single Rudder Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_single_iron.png" width="64" alt="Advanced Single Rudder Iron"/>
      </td>
      <td>Larger single rudder in Wood or Iron variants (<code>Propulsion</code> tab, 20 FineWood). Turns with steering wheel input.</td>
    </tr>
    <tr>
      <td><strong>Rudder (Advanced Twin)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_double_wood.png" width="64" alt="Advanced Twin Rudder Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_double_iron.png" width="64" alt="Advanced Twin Rudder Iron"/>
      </td>
      <td>Double-blade rudder in Wood or Iron variants (<code>Propulsion</code> tab, 20 FineWood). Turns with steering wheel input.</td>
    </tr>
    <tr>
      <td><strong>Raft Sail (Tier 1)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/raftmast.png" width="64" alt="Raft Sail"/></td>
      <td>Prefab ID: <code>MBRaftMast</code>. Tier 1 sail (<code>Propulsion</code> tab, 10 Wood, 6 DeerHide). Modest sailing power.</td>
    </tr>
    <tr>
      <td><strong>Karve Sail (Tier 2)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/karvemast.png" width="64" alt="Karve Sail"/></td>
      <td>Prefab ID: <code>MBKarveMast</code>. Tier 2 sail (<code>Propulsion</code> tab, 10 FineWood, 2 RoundLog, 6 TrollHide). Mid-level sailing power.</td>
    </tr>
    <tr>
      <td><strong>Viking Sail (Tier 3)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vikingmast.png" width="64" alt="Viking Sail"/></td>
      <td>Prefab ID: <code>MBVikingShipMast</code>. Tier 3 sail (<code>Propulsion</code> tab, 10 FineWood, 2 RoundLog, 6 WolfPelt). High sailing power.</td>
    </tr>
    <tr>
      <td><strong>Drakkal Sail (Tier 4)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vikingmast.png" width="64" alt="Drakkal Sail"/></td>
      <td>Prefab ID: <code>ValheimVehicles_DrakkalMast</code>. Tier 4 sail (<code>Propulsion</code> tab, 20 YggdrasilWood, 20 LinenThread). Highest vanilla-style sailing power.</td>
    </tr>
    <tr>
      <td><strong>Custom Sail (3 or 4 Corners)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/customsail.png" width="64" alt="Custom Sail 4-Corner"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/customsail_tri.png" width="64" alt="Custom Sail 3-Corner"/>
      </td>
      <td>Prefab ID: <code>MBSail</code> / <code>ValheimVehicles_SailCreator</code>. Place 3 or 4 corner points to generate a custom sail. Area contributes to total Tier 1 sailing force.</td>
    </tr>
    <tr>
      <td><strong>Tiered Masts (Levels 1–3)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mast_level_1.png" width="64" alt="Tiered Mast Level 1"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mast_level_2.png" width="64" alt="Tiered Mast Level 2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mast_level_3.png" width="64" alt="Tiered Mast Level 3"/>
      </td>
      <td>Structural masts with rotational yardarms (<code>Structure</code> tab, 20 RoundLog) for rigging custom sails.</td>
    </tr>
    <tr>
      <td><strong>Ship Anchor (Wood &amp; Chain)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/anchor_full_wood.png" width="64" alt="Ship Anchor Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/anchor.png" width="64" alt="Ship Anchor"/>
      </td>
      <td>Prefab ID: <code>ValheimVehicles_ShipAnchor_Wood</code> (<code>Propulsion</code> tab, 20 RoundLog, 3 Chain). Physically anchors the ship when lowered to terrain or seabed (synced in multiplayer). Required to stop immediately on water.</td>
    </tr>
    <tr>
      <td><strong>Boarding Ramp (Normal &amp; Wide)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/boarding_ramp.png" width="64" alt="Boarding Ramp"/></td>
      <td>Prefab ID: <code>MBBoardingRamp</code> / <code>MBBoardingRamp_Wide</code> (<code>Structure</code> tab, 10–20 Wood, 4–8 IronNails). Extendable plank bridge that rests on the ocean surface for easy boarding.</td>
    </tr>
  </tbody>
</table>

## Deprecated Prefabs

Legacy V2/V3 hull ribs, corners, prows, hull centers, hull walls, and wood hull slabs have been removed. Only the legacy Iron Hull Slab 2x2 and 4x4 variants remain in the `Deprecated` hammer category and will be removed in a future release.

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
      <td><strong>Hull Slab (Iron 2x2 &amp; 4x4)</strong></td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_slab_iron_2x2.png" width="64" alt="Legacy Iron Hull Slab 2x2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_slab_iron_4x4.png" width="64" alt="Legacy Iron Hull Slab 4x4"/>
      </td>
      <td>Deprecated legacy hull slabs kept temporarily for older saves. Use V4 Hull Floors instead.</td>
    </tr>
  </tbody>
</table>

## Hull Mechanics

Applies to **V2 WaterVehicles**. Each hull piece adjusts floatation according to the `HullFloatationColliderLocation` config option:

| Value | Description |
| --- | --- |
| `Average` | Average height of all vehicle pieces. |
| `AverageVehiclePieces` | Average height of hull pieces only (ignores masts and upper structures). |
| `Center` | Midpoint between the highest and lowest hull pieces regardless of piece count. |
| `Fixed` | Fixed at 0 (default). Most stable option — adding or removing pieces does not shift floatation. |
| `Custom` | Place a Custom Floatation Marker (from `VehicleCore`) on the deck surface to set the exact float height for that vessel. |

## Custom Sail Textures

Custom sail patterns and logos can be loaded from the mod's `Assets` folder inside `BepInEx/plugins/ValheimRAFT` or `BepInEx/plugins/zolantris-ValheimRAFT`. Drop your own PNG textures there to use them on custom sails.

<table>
  <thead>
    <tr>
      <th>Logo</th>
      <th>Preview</th>
      <th>Notes</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Pirate Logo</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/pirate_skull_uncompressed.png" width="64" alt="Pirate Logo"/></td>
      <td>Built-in pirate skull sail emblem (additional patterns such as the Stag emblem are bundled in the mod's Assets folder).</td>
    </tr>
  </tbody>
</table>

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)
- [zolantris-VehicleTools](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/README.md)

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Tutorials

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_AdvancedBuilding.md)
- [Vehicle GUI, Commands & Blueprint Snapshots](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md)
- [Video: Swivels Tutorial](https://youtu.be/wtnUCGz2zek)
- [Video: Vehicle Dock (Land to Water)](https://youtu.be/iJSqmvJZlzo)
- [Video: BuildMode Tutorial](https://youtu.be/0vp61J1JgWA)
- [Auto-generated Config Reference](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)

## Client, Server and SinglePlayer Support

- **SinglePlayer:** Full support. Very large ships (thousands of pieces) may affect FPS.
- **Dedicated Server & Client:** Install the exact same modular packages and versions on both server and clients. `ServerRaftUpdateZoneInterval` tunes zone-check frequency.
- **Client-only on vanilla server:** Basic raft persistence works across relogs and restarts, though removing the mod client-side will disrupt rendering until reinstalled.
- **Tip:** When loading a massive ship into view next to shoreline buildings, waves can briefly tilt the hull. Leave clearance near docks.

## Mod Support and Graphics

- **Graphics:** Supports both **Vulkan** and **Direct3D11**.
- **PlanBuild:** Includes local-position blueprint fixes (toggleable via `fixPlanBuildPositionIssues` in `VehicleCore` config).
- **Config UI:** Use [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/) to tweak runtime settings in-game.
- **Console Completion:** [Server DevCommands](https://thunderstore.io/c/valheim/p/JereKuusela/Server_devcommands/) adds convenient autocomplete for `vehicle` commands.

## FAQs

### Help! My Raft is a Box
1. Confirm `ValheimRAFT`, `VehicleCore`, `VehicleTools`, and `Jotunn` are installed via [r2modman](https://thunderstore.io/package/ebkr/r2modman/) rather than manually.
2. Upgrading from v1.x? Run `vehicle recover`.
3. Disable conflicting mods that override `Player.PlacePiece` (use `vehicle creative` while building) or `Player.GetControlledShip`.

### Help! My Raft Went Underground
1. Install [UnityExplorer](https://thunderstore.io/c/valheim/p/sinai-dev/UnityExplorer/).
2. Search the object list for `ValheimVehicles_WaterVehicleShip`.
3. Open its Inspector and increase only the local **Y** coordinate (e.g. `+20`). Do **not** alter X or Z or the ship may move to another region.

### Help! My Raft Is Sinking When I Build Hulls
Check the [Hull Mechanics](#hull-mechanics) setting `HullFloatationColliderLocation` in config (`Fixed` is the default and most stable), then add or remove a piece to trigger recalculation.

### My Bed Does Not Update After Moving
After sailing to a new location and stopping, rebuild your bed and set your spawn point again.

## Background

This project is a maintained fork of [Sarcen's ValheimRAFT](https://www.nexusmods.com/valheim/mods/1136), open-sourced with permission on 12/25/2023.

| Maintainer | Active Period | Status |
| --- | --- | --- |
| Zolantris | 12-2023 – present | **Active** |
| Sarcen | 04-2021 – 08-2023 | Inactive |

## Community, Issues & Support

- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report a Bug](https://github.com/zolantris/ValheimMods/issues/new?assignees=&labels=bug&projects=&template=raft-bug-report.yml) — please attach `Player.log` from `%USERPROFILE%\AppData\LocalLow\IronGate\Valheim\`
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
