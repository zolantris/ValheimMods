# ValheimRAFT

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT/Thunderstore/icon.png" alt="ValheimRAFT Community Made Boat Hjalmere">


This mod aims to continue support for Water based features of the original
ValheimRAFT mod and incorporate more vehicle types, items, and mechanics within
the mod
and further extends its capabilities.

This mod has both a beta and a non-beta on Thunderstore. Please make sure you
are using non-beta if you want a stable experience. If you want to test
previews, swap to the beta variant.

## Upcoming Breaking Change: v7 Modular Split

**Heads up for the next major release (v7).** ValheimRAFT is being split into
smaller packages so players can install only what they want. Package names are
tentative and may change before release. Nothing changes until v7 ships; this is
a heads up so you can prepare.

- **ValheimRAFT (this package)** becomes the lite, raft/water-vehicle only
  experience. It keeps working as the base package you already have installed.
- **ValheimVehicles** will be the everything install (a package that pulls in
  all the features below). Install it directly if you want the full feature set
  you have today.
- **Optional add-on packages** can be mixed and matched on top of the base
  package: Cannons, Power System, Logistics, Rails, Land Vehicles, Vehicle
  Tools, and Underwater.
- **ValheimRAFTBETA** will be deprecated after v7 is published. Previews will
  move to **ValheimVehicles-Beta** (the everything install).

**What you should do when v7 releases**

- Want everything exactly as it is today? Install **ValheimVehicles**.
- Want a lighter install? Keep ValheimRAFT and add only the packages you want.
- Playing on a server? Make sure the server and all clients install the same
  packages and versions.

**Your builds are designed to be kept safe.** v7 is being built so that vehicles,
pieces, and their saved data (storage contents, settings, vehicle ownership) are
retained and not deleted by the server if you accidentally forget to install a
package that provides some pieces. Those pieces will show as placeholders
telling you which package to install, and they will restore as soon as you
install it. Keep a world backup before any major update anyway.

The existing `ValheimVehicles_*` prefab names and saved data keys are not being
renamed, so existing worlds will keep loading.

**Where to find this in-game:** equip the hammer and the Vehicle GUI opens once
on **Mod Info > Mod Messages** the first time you see a new message. This is
remembered on your computer (not per server) in
`BepInEx/config/zolantris-ValheimRAFT/ClientState.json`; delete that file to see
messages again. **Mod Info > Upcoming Changes** lists features and changes that
are coming, and **Mod Info > Changelog** shows release notes grouped by major
version with only the latest major expanded.

## Tutorials

- [Valheim RAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Vehicle Storage/Saving](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleStorage.md)
- [Vehicle Commands](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_VehicleCommandsInterface.md)
- [Cannons](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Cannons.md)
- [Power System Guide](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_PowerSystem.md)

## Video Tutorials

- [Swivels Visual Tutorial](https://youtu.be/wtnUCGz2zek)
- [Vehicle Dock (LandVehicles to WaterVehicle)](https://youtu.be/iJSqmvJZlzo)
- [BuildMode Tutorial](https://youtu.be/0vp61J1JgWA)

## Mod Info

:warning: Warning. If you are reading this readme on the
[ValheimMods/ValheimRAFT](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT)
repo :warning:

- There likely will
  be features listed that do not yet exist within the game.
- Always read the readme
  from the latest official releases instead
    - [thunderstore page](https://thunderstore.io/c/valheim/p/zolantris/ValheimRAFT/)
      Quickest way is to look at the last readme post on thunderstore.
    - [Releases](https://github.com/zolantris/ValheimMods/releases)
      Alternatively look at the release source code. TBD this may be made
      easier.

------

[//]: # (## Build Status)

[//]: # ()

[//]: # ([![ValheimRAFT Build]&#40;https://github.com/zolantris/ValheimRaft/actions/workflows/build-release.yml/badge.svg&#41;]&#40;https://github.com/zolantris/ValheimRaft/actions/workflows/build-release.yml&#41;)

## Background

This repo is a [ValheimRaft](https://www.nexusmods.com/valheim/mods/1136) fork
that works
with latest Valheim.

The original mod
owner [Sarcen](https://www.nexusmods.com/valheim/users/3061574) stopped
maintaining the mod August 2023. They gave permission to maintain and open
source the mod on 12/25/2023.

## Contents

<!-- TOC -->

* [ValheimRAFT](#valheimraft)
    * [Upcoming Breaking Change: v7 Modular Split](#upcoming-breaking-change-v7-modular-split)
    * [Background](#background)
    * [Contents](#contents)
    * [Features](#features)
        * [Eitr Rail Network System](#eitr-rail-network-system)
        * [Storage & Logistics Transfer System](#storage--logistics-transfer-system)
        * [Underwater Building & Water Displacement](#underwater-building--water-displacement)
        * [Vehicle Fabrication & Scrapping](#vehicle-fabrication--scrapping)
    * [Community](#community)
    * [Prefabs](#prefabs)
        * [Installation Guide](#installation-guide)
            * [Current logos](#current-logos)
        * [Hull Mechanics](#hull-mechanics)
    * [Client/Server/SinglePlayer Support](#clientserversingleplayer-support)
    * [Config](#config)
    * [Issues](#issues)
    * [Mod Support](#mod-support)
    * [FAQs](#faqs)
        * [Help My Raft is A Box](#help-my-raft-is-a-box)
        * [Help My Raft Turns into a Box when I load the area](#help-my-raft-turns-into-a-box-when-i-load-the-area)
        * [Help My Raft went underground](#help-my-raft-went-underground)
        * [Help My Raft Is Sinking When I Build Hulls](#help-my-raft-is-sinking-when-i-build-hulls)
        * [My Bed does not update](#my-bed-does-not-update)
    * [Graphics](#graphics)
    * [Contributing](#contributing)
    * [Maintainers](#maintainers)
    * [Attribution](#attribution)
    * [Support Open Source](#support-open-source)
    * [Logging Metrics](#logging-metrics)
        * [What information will be collected](#what-information-will-be-collected)
    * [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
    * [Power System](#power-system)

<!-- TOC -->

## Compatibility Matrix

| ValheimRAFT Version | Valheim Version                | Compatibility |
|---------------------|--------------------------------|---------------|
| `5.0.0+`            | Deep North `1.0.15`            | ✅ Compatible |
| `<5.0.0` eg 4.2.2   | Ashlands Update (early access) | ✅ Compatible |

## Features

- Build a RAFT on the water using Valheim's building prefabs.
- Cannons (both on and off vehicle)
- Adds a climbable ladder
- Add piers that reach the ocean floor (stone and log)
- Adds anchors
- Adds custom sails (requires meshes to be working)
    - Players can add their own patterns to the meshes folder FYI, you can have
      more than the stack or pirate logo, just add what you want.
- Adds ropes (requires meshes to be working)
- Sails now will each contribute to the total shipShip.Speed. Custom Sails do an
  area
  calculation while Tier 1-3 sails are
  preset values.
- Vehicles can be made to Fly.
- Vehicles can go underwater [>=2.4.0] with realistic underwater rendering, water displacement zones, and underwater building [>=6.0.0]
- **Eitr Rail Network System [>=6.0.0]:** Build automated elevated rail lines between bases with `Rail Station` docks, `Rail Pylon Tower` waypoints with dual Eitr lightning streams, customizable `Rail Platform` cars, schedules, and an interactive rail map overlay.
- **Storage & Logistics Transfer System [>=6.0.0]:** Automate item transport between bases and vehicles using `Logistics Supply Crate`, `Logistics Demand Crate`, `Logistics Buffer Crate`, and `Logistics Collector Crate` (ground-item vacuum + supply) with animated `EitrTransferBeam` visuals, presets, and loop protection.
- **Vehicle Fabrication & Scrapping [>=6.0.0]:** Automated batch vehicle fabrication with hologram preview controls, animated lightning VFX, vehicle snapshot saving, and vehicle scrapping with container filtering and automatic scrap backups.
- **Vehicle Harness [>=6.0.0]:** Safety tether (`ValheimVehicles_HarnessMechanism`) that prevents fall damage, winds players back to the harness, supports configurable max tether distance and hang-glide bounce mode, and provides ascend/descend/hover line controls and a global pull-back hotkey.

### Cannon Controls

- Use the cannon
- Hold block. W to tilt forward. S to tilt backwards.
- Tap Block. To fire.
- A/D to swap groups. Each group has a number representing the size.
- Groups are based on the orientation of the vehicle or the placed vehicle
  control center (telescope direction).

### Eitr Rail Network System

Build automated Eitr-powered rail lines to move players and cargo between bases:

1. **Place Rail Stations:** Build a **Rail Station** at each destination (stations and pylons must be placed on terrain/land, not on vehicles). Link each station to an Eitr power network to charge docked rail cars.
2. **Connect with Rail Pylon Towers:** Place **Rail Pylon Tower** waypoints along the path between stations. Turrets automatically aim along the route and channel dual Eitr lightning streams between pylons (beam count and route-specific colors are customizable in config).
3. **Spawn & Customize a Rail Platform:** Open a **Rail Station** UI to spawn a **Rail Platform** chassis, then build on top of it like a normal vehicle (add chests, Logistics Buffer Crates, seats, etc.).
4. **Control & Automate:**
   - Place a **Rail Controller** on the Rail Platform for onboard **Stop / Continue**, destination selection, and optional local wood fuel.
   - Use the **Rail UI** to configure **Schedules**, **Docking Offsets**, **Summon / ETA**, view the **Rail Network Status Table**, and open the **Interactive Rail Map Overlay** to inspect lines and stations.

### Storage & Logistics Transfer System

Automate item sorting and cargo loading/unloading between bases, ships, and rail cars:

1. **Logistics Supply Crate (Export):** Place at your source base and configure which items to export. Automatically pushes configured items to nearby Demand crates and docked vehicle Buffer crates.
2. **Logistics Demand Crate (Import):** Place at your destination base and configure which items to request. Automatically pulls matching items from nearby Supply crates and docked vehicle Buffer crates.
3. **Logistics Buffer Crate (Transit):** Place on vehicles or Rail Platforms. Automatically loads from Supply crates when docked at an origin and unloads to Demand crates when arriving at a destination.
4. **Logistics Collector Crate (Ground Vacuum & Supply):** Automatically vacuums nearby ground items within its configured radius into its storage using animated Eitr transfer beams.
   - **Dual Filtering:** Includes a dedicated **Pull Filter** (`Allow All`, `Allow List`, or `Exclude List`) that can be populated directly from items in the crate, items in the player's inventory, or via the built-in item search picker.
   - **Acts as a Supply Crate:** By default (`Act as Supply Crate: ON`), automatically exports all pulled items to nearby Demand and Buffer crates (or only matching items when Supply `Item Rules` are configured).
5. **Logistics UI & Presets:** Interact (`Shift+E`) with any logistics crate to filter items via the item picker, save/reuse **Presets**, and manage transfer rules. Built-in loop detection prevents crates from endlessly cycling items back and forth.

### Underwater Building & Water Displacement

Create dry underwater rooms, submarines, and ocean-floor bases:

1. **Create a Water Zone:** Use the **Water Mask creator** (place 8 corner pieces to form a cube) to displace water inside a vehicle or underwater structure.
2. **Edit Water Zones:** Use the **Water Mask Edit Mode Toggle** to reveal water mask colliders and interact with them to open the **WaterZone Editor GUI** for resizing and tuning.
3. **Erase Water Meshes:** Use the **Water Mesh Eraser** to cleanly remove custom water displacement meshes overlapping or inside the eraser area.
4. **Underwater Visuals:** Underwater rendering includes depth-aware underwater shaders, shell distortion, and blur settings configurable in BepInEx config.

### Vehicle Fabrication & Scrapping

- **Fabrication:** Use the Vehicle Fabrication system to construct saved vehicle blueprints in-world with configurable **hologram preview rotation and scaling**, **build zone controls**, and automated concurrent batch building with animated Eitr lightning VFX.
- **Snapshot Saving:** Open the Rail Station Builder tab, select **Save Vehicle**, choose a vehicle in the station radius, and save a timestamped restorable snapshot to `SavedVehicles`.
- **Scrapping:** Dismantle unwanted vehicles automatically with configurable **scrap container filtering** so recovered materials are routed directly into designated chests. Before dismantling, a timestamped copy using the saved-vehicle format is created under `SavedVehicles/Scrap`.

## Community

Join us on discord to get the latest information, upcoming features, and
discontain other mods.

[Discord Link](https://discord.gg/jeUcpCvB3z)

## Items

<!-- ValheimRAFT Parts Table - HTML Version for GitHub -->
<table style="width:100%; border-collapse:collapse;">
  <thead>
    <tr>
      <th style="padding:8px; border-bottom:2px solid #444;">Name</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Icon</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td>Vehicle Hammer</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vehicle_hammer.png" width="50"/></td>
      <td>Valheim Raft's Main build tool. Has a custom menu with all prefabs located under these tabs</td>
    </tr>
    <tr>
      <td>Cannon (handheld)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_handheld.png" width="50"/></td>
      <td>A mobile cannon that can be loaded by the player. Uses the same aiming mechanics as an auto turret. Fully multiplayer compatible. Uses it's own projectile system similar to cannons.</td>
    </tr>
    <tr>
      <td>Cannonball (solid)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_bronze.png" width="50"/></td>
      <td>A cannonball that can hit hard and penetrate through prefabs based on the material. Can be equipped by handheld and fixed cannons.</td>
    </tr>
   <tr>
      <td>Cannonball (explosive)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_blackmetal.png" width="50"/></td>
      <td>A blackmetal cannonball that can hit and explode delivering a powerful area effect blast. Can be equipped by handheld and fixed cannons.</td>
    </tr>
</tbody>
</table>

## Prefabs

<!-- ValheimRAFT Parts Table - HTML Version for GitHub -->
<table style="width:100%; border-collapse:collapse;">
  <thead>
    <tr>
      <th style="padding:8px; border-bottom:2px solid #444;">Name</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Icon</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td>Vehicle Build Mode</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/construction.png" width="50"/></td>
      <td>Allows toggling the current vehicle's build mode to the next mode. It will show preview text on current and next mode. <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#vehicle-build-modes">More Info Here</a><a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#video-tutorials">Tutorial</a></td>
    </tr>
    <tr>
      <td>Boundary Chunk Addition (8x8) and (16x16)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/border_all.png" width="50"/></td>
      <td>Added based on request from many players that there were bugs with their ships and having problems with collisions vastly exceeding safe areas of the ship. 

This tool allows you to constrain the boundary of a vehicle within the box
placed.

1. Placing one box will constrain the vehicle to only that boxes area.
2. Placing two boxes will constrain the vehicle to the area within each box and
   in between those boxes
3. Placing many boxes will constrain the vehicle to the area within each box and
   in between all of those boxes.
4. Any hull pieces placed outside the boxes will not be considered part of the
   vehicle and can phase through the ground and will not collide with any
   structures.

**Viewing the boxes areas**

1. To view the boxes run the command `vehicle debug` then press Physics Debugger
2. To view the physics updates to the hull bounds. Run `vehicle debug`
   again and press Hull Debugger.

**Tips/Warnings**

:warning: Making a small area but large ship will break some raft logic if the
player is not within the onboard zones.

:brain: Try to add a box at front, back, and max height of ship and max lowest
point of ship. This will encapsulate whole ship.

</td>
    </tr>
    <tr>
      <td>Boundary Chunk Clear</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/border_clear.png" width="50"/></td>
      <td>Individually Clear the Boundary Chunk Additions boxes placed. Clearing is based on intersection and multiple boxes will be removed if the clear box hits both of them.</td>
    </tr>
    <tr>
      <td>Cannon (fixed)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_fixed.png" width="200"/></td>
      <td>Introduced in 3.6.x updates. The cannon can be added to a any vehicle or base and be fired from a single controller. On Vehicles this is the wheel. Anywhere else this is the Cannon Control Center which is a telescope.</td>
    </tr>
    <tr>
      <td>Cannon Control Center</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_control_center.png" width="200"/></td>
      <td>Introduced in 3.6.x updates. The cannon control center controls all logic for manual cannons. Hold [Block] to use the hotkeys. This applies for wheel controls too.There are 4 groups for forward, left, right, backwards. Block + S will tilt all cannons upwards in a group. Block + W will tilt all cannons downwards in a group. Block + W (cycles backwards in Groups) Block + D (Cycles forwards in groups). Pressing Block and not holding will immediately fire the selected group of cannons. These directions are determined by the Wheel/Control center position.</td>
    </tr>
    <tr>
      <td>Hull Bows (Left|Center|Right) (Curved|Triangle) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_center_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_left_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_right_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_left_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_right_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_center_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_left_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_curved_right_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_left_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_bow_tri_right_iron.png" width="100"/>
      </td>
      <td>V4 Hull Variants. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Hull Aft (Left/Center/Right) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_center_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_left_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_wood.png" width="100"/>
<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_center_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_left_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_aft_right_iron.png" width="100"/>
      </td>
      <td>V4 Hull Aft Variants. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Hull Sides (Wood|Iron) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_iron.png" width="100"/>
      </td>
      <td>V4 Hull Variants. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Hull Slabs (4x4) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_4x4_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_4x4_iron.png" width="100"/>
      </td>
      <td>V4 Hull Floors. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Hull Keels (2x4) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_left_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_right_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_left_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_keel_4x2_right_iron.png" width="100"/>
      </td>
      <td>V4 Hull Keels. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Hull Rib Expander (Wood|Iron) (Left|Right) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_left_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_right_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_left_iron.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_rib_expander_right_iron.png" width="100"/>
      </td>
      <td>V4 Hull Expanders allow expanding the vehicle hull and perfectly seal with other hull V4 pieces</td>
    </tr>
    <tr>
      <td>Hull Walls (2x1|2x2|4x4) (Wood|Iron) (v4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x1_wood.png" width="100" alt="Hull Wall 2x1 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x2_wood.png" width="100" alt="Hull Wall 2x2 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_4x4_wood.png" width="100" alt="Hull Wall 4x4 Wood"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x1_iron.png" width="100" alt="Hull Wall 2x1 Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_2x2_iron.png" width="100" alt="Hull Wall 2x2 Iron"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_4x4_iron.png" width="100" alt="Hull Wall 4x4 Iron"/>
      </td>
      <td>V4 Hull Walls (2x1, 2x2, and 4x4 in Wood and Iron). See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
    <tr>
      <td>Rudder Basic</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rudder_basic.png" width="100"/></td>
      <td>Basic Raft Rudder, turns with wheel. First rudder on ship will also move ship's wake effects to its location. Future updates may add functionality</td>
    </tr>
    <tr>
      <td>Rudder Advanced (Iron)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_single_iron.png" width="100"/></td>
      <td>Advanced Rudder, a larger rudder that turns with the ship. First rudder on ship will also move ship's wake effects to its location. No other functionality.</td>
    </tr>
    <tr>
      <td>Rudder Advanced (Wood)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_single_wood.png" width="100"/></td>
      <td>Advanced Rudder, a larger rudder that turns with the ship. First rudder on ship will also move ship's wake effects to its location. No other functionality.</td>
    </tr>
    <tr>
      <td>Rudder Advanced Twin (Wood)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_double_wood.png" width="100"/></td>
      <td>Advanced Rudder, a larger rudder that turns with the ship. First rudder on ship will also move ship's wake effects to its location. No other functionality.</td>
    </tr>
    <tr>
      <td>Rudder Advanced Twin (Iron)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rudder_advanced_double_iron.png" width="100"/></td>
      <td>Advanced Rudder, a larger rudder that turns with the ship. First rudder on ship will also move ship's wake effects to its location. No other functionality.</td>
    </tr>
    <tr>
      <td>Steering Wheel</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/steering_wheel.png" width="100"/></td>
      <td>Steer the vehicle. Steering will be fast on slow speed, medium on half speed, and slow on fast speed. Previously all steering was slow. The direction it faces will determine the direction the boat sails.</td>
    </tr>
    <tr>
      <td>Seat Belt</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/steering_wheel.png" width="100" alt="Seat Belt"/></td>
      <td>Place as <code>ValheimVehicles_SeatBelt</code>. Primary use enters or leaves forced-seat attachment. Shift+E attaches or releases the player tether.</td>
    </tr>
    <tr>
      <td>Raft Sail</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/raftmast.png" width="100"/></td>
      <td>Tier 1 Raft Sail. Offers modest sailing power.</td>
    </tr>
    <tr>
      <td>Karve Sail</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/karvemast.png" width="100"/></td>
      <td>Tier 2 Karve Sail offers mid-level sailing power.</td>
    </tr>
    <tr>
      <td>Viking Sail</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vikingmast.png" width="100"/></td>
      <td>Tier 3 Viking Sail offers high-level sailing power.</td>
    </tr>
    <tr>
      <td>Drakkal Sail</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/vikingmast.png" width="100"/></td>
      <td>Tier 4 Drakkal Sail offers high sailing sailing power and looks great.</td>
    </tr>
    <tr>
      <td>Custom Sail (3) or (4) corners</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/customsail.png" width="100"/></td>
      <td>Tier 1 Custom Sail, Offers a customizable sail of 3 points or 4 point sails. Each sail cubic foot is counted for sailing force. The sails are a balanced at tier1 sailing.</td>
    </tr>
    <tr>
      <td>Rope Anchor</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_anchor.png" width="100"/></td>
      <td>Connect an infinite number of ropes from this anchor point to the target prefab's center position. To disconnect grab a rope from the anchor point and re-attach to the already attached prefab. It should disconnect the rope. Ropes will not have any affect on physics. They <em>do not</em> anchor the ship.</td>
    </tr>
    <tr>
      <td>Rope Ladder</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_ladder.png" width="100"/></td>
      <td>Connect a rope ladder to a boat or any building to allow for climbing from the ground up to the building. Will automatically extend to seafloor or ground every couple seconds if the terrain changes.</td>
    </tr>
    <tr>
      <td>Boarding Ramp (normal, Wide)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/boarding_ramp.png" width="100"/></td>
      <td>Boarding ramp can extend out from 1 - 50+ units. Each unit adds an additional expanded plank. There are no resource costs to increasing the extension bridge size. Boarding ramps collide with the sea so they will effectively hover over the sea. Ramps require network connection in multiplayer to properly work if the player is not the owner.</td>
    </tr>
    <tr>
      <td>Dirt Floor (1x1, 2x2)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/dirtfloor_icon.png" width="100"/></td>
      <td>Allows for growing vanilla Valheim crops. <strong>Currently does not support mods that utilize heightmaps to determine placement</strong>. Each dirt section is not a heightmap.</td>
    </tr>
    <tr>
      <td>Ram Stake (Wood,Iron) (1x2 2x4)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier1_1x2.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier1_2x4.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier3_1x2.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_stake_tier3_2x4.png" width="100"/>
      </td>
      <td>Allows for ramming ships, destroying rocks, and hitting monsters/characters. Rams impact within an area. A ram stake is better for piercing damage but will not do any slash or hurt trees.</td>
    </tr>
    <tr>
      <td>Ram Blade (Iron-Only) (left, right, top, bottom)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_top.png" width="100" alt="Ram Blade Top"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_left.png" width="100" alt="Ram Blade Left"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_right.png" width="100" alt="Ram Blade Right"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/ram_blade_bottom.png" width="100" alt="Ram Blade Bottom"/>
      </td>
      <td>Has the largest area of effect hit, will crush rocks and by design is meant to be used as armor to bash and shred enemy ships. This ram is inspired (and part of) the nautilus project</td>
    </tr>
    <tr>
      <td>Watermask creator - hides water</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/water_opacity_bucket.png" width="100"/></td>
      <td>Hides water, can be used to see through water from inside and outside. Allows for placing custom cubic shapes and other ships. Ships are generated via a point system each point creates a Bounds and each additional point increases the bounds. Final output is a volume which then is applied to the shape (Cube) or other ones if picked. Cube is only stable one working right now. Place 8 points. To generate the custom water mask. Can be deleted when in edit mode. <code>vehicle colliderEditMode</code> to toggle the edit mode. Edit mode has blue boxes around all watermesh hiders</td>
    </tr>
    <tr>
      <td>Window Porthole Walls and floor (2x2, 4x4, 8x4) (4x4 floor) (v2.5.0+)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_4x4.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_wall_window_porthole_iron_8x4.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_floor_window_porthole_iron_4x4.png" width="100"/>
      </td>
      <td>Protects the user against external threats and allows clear visibility of outside. Has half the health of the Iron / Yggdrassil reinforced wood prefabs.</td>
    </tr>
    <tr>
      <td>Anchors (v2.5.0+)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/anchor_full_wood.png" width="100"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/anchor.png" width="100"/>
      </td>
      <td>Allows for physically anchoring the ship when the anchor touches the land. This will sync across clients. Users will need to get to the swamp and find materials to make it there. <strong>Without an anchor you will not be able to immediately stop the ship.</strong> <br/>_<br />This excludes flight. Flight can always immediately anchor the ship_.</td>
    </tr>
    <tr>
      <td>Swivels (v3.4.0+)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/swivel.png" width="48"/></td>
      <td>Allows for rotating or moving any prefab in the game using mechanism toggles as a trigger. The shared Swivel Controls panel uses Connection and Config tabs to link the toggle and edit the connected swivel.</td>
    </tr>
    <tr>
      <td>Mechanism Toggle (v3.4.0+)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_switch.png" width="48"/></td>
      <td>Allows for customizing the swivels and activating them at a distance. Alt-use opens the Connection tab of Swivel Controls, while holding use opens the Config tab. Requires power by default to activate a swivel.</td>
    </tr>
    <tr>
      <td>Eitr Power Generator (v3.4.0+)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_source_eitr.png" width="48"/></td>
      <td>A way to use eitr and generate energy. Refined Eitr converts at a configurable rate into power. This power can then be used to power swivels or charge players through the charge panels.</td>
    </tr>
    <tr>
      <td>Eitr Power Storage (v3.4.0+)</td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_storage_eitr.png" width="48"/></td>
      <td>Stores energy. Required for charge/drain panels to work. Additionally required for swivels to work.</td>
    </tr>
    <tr>
      <td>Drain/Charge Activator Plate (v3.4.0+)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_activator_plate.png" width="48"/>
      </td>
      <td>
        Charges the player with eitr. Converted from the system eitr at the inverse of the drain rate. Default is 10 eitr (regen) per second at a loss of 1 energy. The Drain panel allows the player to use their regen to charge a panel with a 10 eitr (regen) per second cost.
      </td>
    </tr>
    <tr>
      <td>Pylons (unavailable)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_pylon.png" width="48"/>
      </td>
      <td>
        Allow extending the grid much further. Have electrical arcs. Will be useful in determining which networks are connected via the visible discharge of the electricity. This is a beta feature until it's ready.
      </td>
    </tr>
    <tr>
      <td>Vehicle Dock</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/anchor_dock.png" width="48"/>
      </td>
      <td>
        Allows for docking of ships. A single land vehicle can be attached to the dock and then undocked. This allows players to drop a land vehicle near the shore and the redock it when returning. Docks can also work in the air and can allow an air vehicle to drop a land vehicle and then later grab it from the ground.
      </td>
    </tr>
    <tr>
      <td>Vehicle Harness (<code>ValheimVehicles_HarnessMechanism</code>)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/harness_mechanism.png" width="48" alt="Vehicle Harness"/>
      </td>
      <td>
        Safety tether found in the Vehicle Hammer <strong>Propulsion</strong> tab (10 Wood). Can be placed on vehicles or structures.<br/>
        <strong>Attach &amp; Fall Protection:</strong> Interact (<code>E</code>) to attach or release the harness. Suppresses fall damage while tethered and automatically winds you back to the harness if you exceed max distance.<br/>
        <strong>Configurator (<code>Shift+E</code>):</strong> Set max tether distance (1–300m standalone, or 0–300m additional distance beyond vehicle hull radius) and toggle <strong>Bounce at max distance (hang-glide mode)</strong>.<br/>
        <strong>Line &amp; Pull Controls:</strong> Look at the harness rope and press <code>E</code> to pull back or <code>Shift+E</code> to disconnect. Press <code>LeftCtrl+Space</code> (or <code>Crouch+Jump</code> on controller) anytime to pull back. Hold <code>LeftShift+E</code> to ascend or <code>LeftControl+E</code> to descend on the line (releasing holds position in Hover Mode); double-tap <code>LeftShift</code> or <code>LeftControl</code> to release hover. Hotkeys, climb/return speeds, safe return offset, and torso overlay alignment are configurable in BepInEx config.
      </td>
    </tr>

  </tbody>
</table>

## Deprecated Prefabs

Legacy V2/V3 hull ribs, corners, prows, hull centers, hull walls, and wood hull slabs have been removed. Only the Iron Hull Slab 2x2 and 4x4 variants remain in the `Deprecated` hammer category and will be removed eventually.

<table style="width:100%; border-collapse:collapse;">
  <thead>
    <tr>
      <th style="padding:8px; border-bottom:2px solid #444;">Name</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Icon</th>
      <th style="padding:8px; border-bottom:2px solid #444;">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td>Hull Slab (Iron) (2x2|4x4) (Deprecated)</td>
      <td>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_slab_iron_2x2.png" width="100" alt="Hull Slab Iron 2x2"/>
        <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/hull_slab_iron_4x4.png" width="100" alt="Hull Slab Iron 4x4"/>
      </td>
      <td>Legacy Raft Hull Slab Iron 2x2 and 4x4 variants. Found in the Deprecated hammer category. See more info on <a href="https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics-link">Hull Mechanics</a>.</td>
    </tr>
  </tbody>
</table>

### Logistics & Storage Network Prefabs

| Name | Prefab ID | Icon | Description |
|---|---|---|---|
| **Logistics Supply Crate** | `ValheimVehicles_LogisticsCrate_Supply` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-supply.png" width="50"/> | Exports configured items (respecting `MinReserve` and optional export cap) to nearby Demand and docked Buffer crates via Eitr transfer beams. |
| **Logistics Demand Crate** | `ValheimVehicles_LogisticsCrate_Demand` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-demand.png" width="50"/> | Requests configured target quantities of items from nearby Supply, Collector, and docked Buffer crates. |
| **Logistics Buffer Crate** | `ValheimVehicles_LogisticsCrate_Buffer` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-buffer.png" width="50"/> | Transit storage for vehicles and Rail Platforms. Loads from Supply/Collector crates at origins and unloads to Demand crates at destinations. |
| **Logistics Collector Crate** | `ValheimVehicles_LogisticsCrate_Collector` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-supply.png" width="50" alt="Logistics Collector Crate"/> | Vacuums nearby ground items into storage with animated Eitr transfer beams. Supports `Allow All` / `Allow List` / `Exclude List` pull filters (populated from crate, player inventory, or search) and acts as a Supply crate by default. |

### Eitr Rail Network Prefabs

| Name | Prefab ID | Icon | Description |
|---|---|---|---|
| **Rail Station** | `ValheimVehicles_RailStation` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rail_station.png" width="50" alt="Rail Station"/> | Land-placed station dock for spawning, charging, scheduling, and docking Rail Platforms. Connects to Eitr power networks. |
| **Rail Pylon Tower** | `ValheimVehicles_RailRelaySpire` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/pylon_tower.png" width="50" alt="Rail Pylon Tower"/> | Elevated waypoint tower that links stations and channels dual Eitr lightning guide beams along rail routes. |
| **Rail Controller** | `ValheimVehicles_RailController` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/rail_vehicle_controls.png" width="50" alt="Rail Controller"/> | Onboard vehicle control unit for Rail Platforms providing Stop/Continue, destination selection, and optional local wood fuel. |
| **Rail Platform** | `ValheimVehicles_RailVehicle` | <img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_rail.png" width="50" alt="Rail Platform"/> | Customizable rail car chassis spawned from a Rail Station; supports building chests, Logistics Buffer Crates, seats, and other pieces on top. |

## Experimental Prefabs

These prefabs are not fully ready or may be broken into smaller pieces. Please
follow the description when using these prefabs and please be mindful that they
are only available early so people can test them out and/or have fun with them.
They are not meant to be balanced.

| Name     | Icon                                                                                                                                                                                           | Description                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
|----------|------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Nautilus | <img style="object-fit: scale-down;" src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/nautilus.png" width="100"/> | Nautilus is inspired by Jules Verne's [20,000 Leagues Under The Sea](https://en.wikipedia.org/wiki/Twenty_Thousand_Leagues_Under_the_Seas). Built with original assets by RacerX and given free to Zolantris on discord. This Prefab has all the meshes from the boat included, but the hatch is pulled back to players can enter the boat. It's not meant for serious play, and the recipe needs to be more balanced + the ship needs to be fully rigged for propulsion (propellers do not move, nor do the fins) |

### Installation Guide

:warning: The Raft Mod must be installed correctly in order to resolve Custom
Sail materials. :warning:

- Folder must be placed within `<ValheimGameFolder>/BepInEx/plugins/`
- The folder must be named `ValheimRAFT` or `zolantris-ValheimRAFT` and contain
  a `Assets` folder

Noting that in future updates this may not be required, however loading custom
textures will always be supported. This allows players to drag and drop their
favorite logos or custom sail textures and see them in game.

#### Current logos

| Name        | Image                                                                                                                                                                                                  |
|-------------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Stag Logo   | <img style="object-fit: scale-down;" src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/stag.png" width="100"/>                      |
| Pirate Logo | <img style="object-fit: scale-down;" src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/pirate_skull_uncompressed.png" width="100"/> |

### Vehicle Build Modes

Valheim Vehicles >= 5.1.0 introduces different build modes to allow players to construct various vehicles and structures
within
the game. The build modes are defined in the `VehicleBuildMode` enum and include:

- **Expandable**: The vehicle can be expanded by adding more pieces or modules.
- **Fixed**: The vehicle cannot be expanded and has a fixed structure.
- **Disabled**: The vehicle cannot be modified or expanded.

### Build Mode Usage

#### Expandable Mode

In **Expandable** mode, players can add more pieces or modules to the vehicle to expand its functionality. For example,
players can add more sails to a ship or additional seats to a vehicle.

#### Fixed Mode

In **Fixed** mode, the vehicle cannot be expanded. The structure is fixed, and players cannot add or remove any pieces
or modules.

#### Disabled Mode

In **Disabled** mode, the vehicle cannot be modified or expanded. Players cannot interact with the vehicle to add or
remove pieces or modules.

### Hull Mechanics

These mechanics apply **only** to **V2 WaterVehicles**. The older V1 rafts will
never support this feature.

Every piece of hull added to a ship will adjust the ship's floatation.
Floatation is determined by the key `HullFloatationColliderLocation`.

| Value                | Floatation Calculation Description                                                                                                                                                                                                                                                                                                                                                                                                                                        |
|----------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Average              | Average is the total number of vehicle pieces height averaged together. <br/><br>Example: 4 pieces are used with 0 height and 1 piece at height 5. The average would be (sum of height)/(number of pieces) or 5/5=1 height. If a hull is 4 pieces high the mid point (top of second piece) would be the floatation point                                                                                                                                                  |
| AverageVehiclePieces | The average of hull pieces only on the vehicle. This makes it ignore things like masts making hull calcs a bit more legitimate.                                                                                                                                                                                                                                                                                                                                           |
| Center               | The center point between the max height hull piece on a raft and the lowest height hull piece placed on a raft. No quantity will be factored in to determine the center point.                                                                                                                                                                                                                                                                                            |
| Fixed                | Fixed a 0. This will never move making it the most stable way to build boats. This is the default config. Other values will mutate the floatation as more pieces are added or removed.                                                                                                                                                                                                                                                                                    |
| Custom               | Direct way to control each vehicle. This will only be allowed on local vehicles.<br><br> Place the FloatationPrefab on a surface of the boat. The surface's height will become the new float position. Placing another FloatationPrefab will unset and revert the vehicle back to the global default EG Fixed,Center,Average,AverageOfHull.<br><br> **This can launch the player beware of moving the custom float marker while on the vehicle without fall-protection**. |

[//]: # ([image_base_urls]&#40;https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons&#41;)

[//]: # ([image_base_urls_generated]&#40;https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons&#41;)

## Client/Server/SinglePlayer Support

Server support may or may not work. In **>=1.6.2** ships and loading were mainly
fixed by adding some threading
optimization. There is also a config called `ServerRaftUpdateZoneInterval` this
allows users to tweak the update
frequency of checks.

The following has been tested:

- SinglePlayer
    - boats will load
    - FPS issues with giant ships
- Client only with a server IE (connecting to server without mod),
    - creating a boat and logging on and off the server does not destroy the
      boat.
    - sailing and teleporting does not destroy the boat.
    - The client will still be able to create items and the server will keep
      those raft items. (unless you have mods
      that garbage collect unused ZDOs)
    - restarting/stopping/starting server keeps the boat.
    - Removing the ValheimRAFT mod from the client will make the server glitch
      out the boat items.
    - joining back (after adding the mod again) will render the items correctly.
    - Loading a ship into view will possibly
- Server & Client
    - Loading a 4500 build plan ship. Traveling around a couple sectors. The
      ship remained as built.
    - Moving away from the ship until it unloaded. Moving back immediately and
      attempting to land on the ship while it
      renders. It works and still loads. Looks a bit funny as it spawns.
        - **Warning** to anyone that builds property next to a large ship, when
          it renders it's possible a wave could
          briefly flip it and the top part of the ship rolls and hits property.

## Config

ValheimRAFT has **extensive** config. _If you do not like the current balance,
you are capable of editing this config and setting thing the way you like._

Please feel free to share the config if you feel it is more balanced than
default. Maintainers will need to test it before accepting it as
the default though.

Please download the
mod [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/)
to be able to **edit ValheimRAFT config while playing**. Most of the config can
be set
while playing.

Excludes

- prefabs
- patches
- zone related content or first render content

There is auto-documentation for this config at this link. Please go here to read
up on all the
config. [config auto-generated document](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)

## Commands

ValheimRAFT has many commands. Please read below to see what is possible. All
Commands start with `vehicle` and then have a argument.

I highly recommend
installing [Server DevCommands](https://thunderstore.io/c/valheim/p/JereKuusela/Server_devcommands/)
by Jere if you want to get code completion for these scripts. (I believe it's
this mod that does this. Also allows flight and other hacks on servers and
automating it if you want to debug a build.)

| name                        | type     | description                                                                                                                                                                                                                                                                                                                                                                                                                    |
|-----------------------------|----------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `help`                      | everyone | Shows command help text.                                                                                                                                                                                                                                                                                                                                                                                                       |
| `debug`                     | admin    | Opens the vehicle debug menu and related tools.                                                                                                                                                                                                                                                                                                                                                                                |
| `destroy`                   | admin    | Deletes the current nearby vehicle and destroys all of its pieces.                                                                                                                                                                                                                                                                                                                                                             |
| `recover`                   | everyone | Recovers nearby vehicles/pieces within recovery range.                                                                                                                                                                                                                                                                                                                                                                         |
| `report-info`               | everyone | Prints a diagnostic report for the current/nearby vehicle. Useful for bug reports.                                                                                                                                                                                                                                                                                                                                             |
| `move`                      | admin    | Moves the vehicle by relative `x y z` offset. Example: `vehicle move 0 0 -50`.                                                                                                                                                                                                                                                                                                                                                 |
| `moveUp`                    | admin    | Moves the vehicle vertically by the provided offset.                                                                                                                                                                                                                                                                                                                                                                           |
| `rotate`                    | admin    | Resets tilt or rotates using explicit Euler input.                                                                                                                                                                                                                                                                                                                                                                             |
| `toggleOceanSway`           | everyone | Toggles ocean sway behavior for the nearby vehicle.                                                                                                                                                                                                                                                                                                                                                                            |
| `creative`                  | everyone | Toggles vehicle creative mode and moves the raft into creative edit positioning.                                                                                                                                                                                                                                                                                                                                               |
| `colliderEditMode`          | everyone | Toggles water/collider edit mode for vehicle water mesh editing.                                                                                                                                                                                                                                                                                                                                                               |
| `resetLocalOwnership`       | everyone | Forces local ownership takeover for the nearby vehicle when applicable.                                                                                                                                                                                                                                                                                                                                                        |
| `clearBoundaryChunkData`    | everyone | Clears boundary chunk data on the nearest vehicle and forces a boundary rebuild path.                                                                                                                                                                                                                                                                                                                                          |
| `fixAllVehiclePositions`    | admin    | Fixes the position of vehicle and all prefabs that are part of the vehicle. Applies to the entire world. Use `fixNearbyVehiclePositions` if you are not an admin or want to fix a vehicle in your area.<br><br> Optional args: `minHeight maxHeight`. Warning this will potentially kill players if they are mid-flight or on a vehicle that this command runs on.                                                             |
| `fixNearbyVehiclePositions` | everyone | Fixes the position of vehicle and all prefabs that are part of the vehicle. Applies only to vehicles in a radius around the player.<br><br>Optional args: `radiusX radiusZ minHeight maxHeight` (radius defaults to max of `250 250`. Players can provide values that are lower eg `50 50`).<br/><br/> - This is less disruptive than `fixAllVehiclePositions` which runs everywhere including on potentially active vehicles. |

Debug-only commands are intentionally omitted from this production README
section.

## Issues

If you have a bug, please create an issue under the
repo's [issues section](https://github.com/zolantris/ValheimMods/issues).

- `Player.log` is required to properly debug many issues. Otherwise, you will
  not be providing enough information for maintainers to help. Please copy paste
  the log or
  /drag drop it into the github issue.
    - Player.log can be found under the User directory's AppData path for
      valheim (Same location as worldsaves). This path should work if copy
      pasting
      into Windows explorer  `%USERPROFILE%\AppData\LocalLow\IronGate\Valheim\`
    - Full path
      example `C:\Users\bob_smith\AppData\LocalLow\IronGate\Valheim\Player.log`
        - bob_smith - is the example username.
        - Use the `%USERPROFILE%` to skip having to add your username or drive
          path before
          it. [(more detailed)](https://learn.microsoft.com/en-us/windows/win32/shell/knownfolderid#requirements)
- Please respect the form. Adding the relevant information makes it easier to
  triage the problem.

Click [here](https://github.com/zolantris/ValheimRaft/issues/new?assignees=&labels=bug&projects=&template=raft-bug-report.yml)
to create an issue now.

## Mod Support

In 1.6.0+ this mod
supports [PlanBuild](https://www.nexusmods.com/valheim/mods/1125) a popular
blueprinting mod.

Support is added via a patch that makes PlanBuild use the Raft `localPosition`
instead of world position which each item
could be moving/swaying and updating as the PlanBuild iterated through the
items. This easily breaks the Plan save.

- Hopefully this logic can be incorporated within PlanBuild directly. There is a
  config toggle to turn this patch off to
  future-proof things.
- Alternative approaches for this could be doing a detection if the game object
  is attached to a parent object and
  calculating coordinates of the items **after** all object positions have been
  fetched.

Noting that Planbuild does not register well with harmony so searching for it is
not possible (from what I saw). There
is a path resolution and a config flag to enable coordinate fixes. Disable the
config value `fixPlanBuildPositionIssues`
and it should no longer cause errors for not having PlanBuild installed.

## FAQs

Please read these if you are experiencing trouble.

### Help My Vehicle

### Help My Raft is A Box

1. Did you install the ValheimRAFT mod correctly?
    - No? Install it correctly following this guide, otherwise the commands may
      not work or sails will not be generated.
2. Did you upgrade from v1.x.x to >=v2.0.0?
    - Run `vehicle recover` this command works in `>=2.0.2`
    - v2.0.0 had to make a plugin GUID change which
      likely
      broke the prefab registry of the v1 raft. This GUID change was in order to
      reset older mods from pointing to the updated ValheimRAFT and breaking
      features.
3. Are you manually installing?
    - A: Yes? Don't do it.
        - Install r2modman and have it manage your mods. This prevent a bunch of
          installation problems with raft and other mods especially as valheim
          updates.
        - https://thunderstore.io/package/ebkr/r2modman/
    - No: Good Job, debugging the problem should be as simple as unchecking your
      mods, automatically updating things, and editing your configs.
4. Did you install a mod that is crashing the bepinex plugins?
    - Try to remove mods that are older. Many mods are not meant to endure
      updates from valheim and need a fix to make their code stable again.
      Disable all older mods and only include ValheimRAFT, Jotunn, and BepInEx.
5. Did you install a mod that overrides ValheimRAFT code?
    - Mods that override `Player.PlacePiece` will cause problems with piece
      placement.
        - Example Gizmos overrides the rotations and angles of pieces so it is
          not compatible for a boat in motion. Use `vehicle creative`
          or `raftcreative` to make the ship stop moving and place pieces.
    - Mods that override `Player.GetControlledShip` will cause the boat to be
      unable to interact or update hud or be controlled.
    - __Mods that adjust or change `Ship` Values from Valheim will no longer
      affect the V2 WaterVehicle__. This means the Vehicle is much more
      resilient
      and more compatible with mods that add new ships but also means it has
      it's own logic so the ship will not benefit OR break from those mods.

### Help My Raft Turns into a Box when I load the area

1. Are you on a dedicated server?
    - No? Switch to a dedicated server. The raft mod may not be stable when
      hosting from a LAN IP. This likely was fixed in >=2.0.0. But will continue
      to be an issue if you are using a v1 raft.
    - No, But I'm on single player...
        - Submit a bug report. Single player should render correctly. If you
          only have ValheimRAFT + Jotunn and absolutely trust your mod list.

### Help My Raft went underground

- For now there is no command to save your raft.

1. Download [Unity Explorer][unity-explorer-link]

2. Under Object list search for `WaterVehicleShip` it should show up
   as `ValheimVehicles_WaterVehicleShip`

- `ValheimVehicles` is a prefix for
  anything related to V2 RAFT/Vehicles mod.
- If you see multiple ships, make sure you click the green box to Enable/disable
  them to confirm you are changing the correct ship.

3. Change the height of the vehicle by clicking on the Object and
   within `inspector` - another pannel, click on local position and change the Y
   coordinate to +20 height or more.
    - **Make sure you never change the x or z positions**
      otherwise the boat might be removed from rendering and be sent to the
      other
      side of the world.
    - Example `Position 1600.084 29.7749 1685.39`
      Set to `1600.084 50 1685.39`

### Help My Raft Is Sinking When I Build Hulls

1. Please read
   the [guide on Vehicle Hulls][hull-mechanics-link]?
   Each Hull affects the floatation
   of the vehicle.
2. Select the correct config and add or remove a piece to see the ship update
   based on the new config value.

### My Bed does not update

**This is a known issue do the following work-around.**

- Every time the raft is moved and then stopped. Rebuild your bed and then set
  your spawn again.

This may be resolved in future updates.

## Graphics

This project supports both **Vulkan** and **Direct3D11** as of >=1.6.11.
Previously it only supported Direct3D11.

## Contributing

1. Please fork the codebase and make a pull request via your fork branch.
2. Changes need to be feature based IE keep the changes minimal and single
   focused. Larger changes are welcome, but they
   have higher chance of breaking other things and are harder to maintain.
3. If you want to directly get involved. Reach out on discord.
4. Please read
   the [Contributing.md](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
   document for more information

## Maintainers

| Name      | Date              | Active     |
|-----------|-------------------|------------|
| Zolantris | 12-2023 - present | **Active** |
| Sarcen    | 04-2021 - 08-2023 | Inactive   |

## Attribution

See [Attribution document](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)

## Support Open Source

<a href='https://ko-fi.com/zolantris' target='_blank'><img height='35' style='border:0px;height:46px;' src='https://az743702.vo.msecnd.net/cdn/kofi3.png?v=0' border='0' alt='Buy Me a Coffee at ko-fi.com'></a>

## Videos and Promos

- [2.4.0 ValheimRAFT Water overhaul nautilus](https://www.youtube.com/watch?v=qlB_sWbFfEA)
- [2.4.0 ValheimRAFT Water overhaul demo](https://studio.youtube.com/video/yoPz0H5kZcc/edit)
- [Swivel Demo](https://youtu.be/VFTrOWlIyp4)

## Logging Metrics

**NOT APPLICABLE YET**.

These packages may contain logging. Logging can be opted out by any user by
unchecking `enableMetrics`. If you choose to opt-out, please be aware, this will
make it more difficult to troubleshoot issues.

- Logging does not do anything without a SentryUnityPlugin package that has not
  been made available to the community (yet). In future updates Sentry logging
  will be recommended to beta testing players so benchmarks can be collected
  related to Vehicle performance.

### What information will be collected

- Paths related to Valheim Game directory
- Paths related to ValheimRAFT / ValheimVehicles plugin directory such as
  symlinked directories from vortex mod installer or directories created by
  r2modman or thunderstore.
- Health related to the ValheimRAFT mod. It will track performance, slowdowns,
  and bottlenecks making it significantly easier to debug.

This logging has yet to be implemented.

[//]: # (Links and shared resources)

[unity-explorer-link]: https://thunderstore.io/c/valheim/p/sinai-dev/UnityExplorer/

[hull-mechanics-link]: https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md#hull-mechanics
