# VehicleTools

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/Thunderstore/icon.png" width="128" alt="VehicleTools"/>

**VehicleTools** provides utility tools for the **ValheimVehicles v7** modular suite: the player safety harness, rope anchors, climbable rope ladders, extendable boarding ramps, vehicle dock attachpoints, blueprint fabrication, and automated vehicle scrapping.

Note that [ValheimRAFT](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md) automatically includes `VehicleTools` so classic ropes, ladders, boarding ramps, and dock anchors are always available on lite installs.

## Features

- **Player Safety Harness:** Fall-damage protection tether with auto-rewind, hang-glide bounce mode, hover line controls, and global pull-back hotkey.
- **Ropes, Ladders & Boarding Ramps:** Visual rope anchors, auto-extending climbable rope ladders that reach terrain or the seabed, and extendable boarding ramps (normal and wide) with configurable segment counts.
- **Vehicle Docking Visuals:** Optional decorative mooring ropes between docked `ValheimVehicles_DockAttachpoint` clamps (dock clamps and core docking logic now ship natively in `VehicleCore`; see the [Unified Vehicle Docking & Towing Guide](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)).
- **Vehicle Fabrication & Scrapping:** Hologram preview controls, concurrent batch fabrication with Eitr lightning VFX, timestamped vehicle snapshots in `SavedVehicles`, and scrap container filtering with automatic backups under `SavedVehicles/Scrap`.

## Prefabs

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
      <td><strong>Vehicle Harness</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/harness_mechanism.png" width="64" alt="Vehicle Harness"/></td>
      <td>Prefab ID: <code>ValheimVehicles_HarnessMechanism</code> (<code>Propulsion</code> tab, 10 Wood). Safety tether preventing fall damage with configurable max distance (1–300m standalone or 0–300m beyond hull radius) and hang-glide bounce mode.</td>
    </tr>
    <tr>
      <td><strong>Rope Anchor</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_anchor.png" width="64" alt="Rope Anchor"/></td>
      <td>Prefab ID: <code>MBRopeAnchor</code> (<code>Structure</code> tab, 1 Iron, 4 IronNails). Attaches decorative ropes to target prefabs (re-attach to the same target to disconnect). Decorative only — does not affect ship physics.</td>
    </tr>
    <tr>
      <td><strong>Rope Ladder</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_ladder.png" width="64" alt="Rope Ladder"/></td>
      <td>Prefab ID: <code>MBRopeLadder</code> (<code>Structure</code> tab, 10 Wood). Climbable ladder that automatically extends down to the ground or seafloor as terrain changes.</td>
    </tr>
    <tr>
      <td><strong>Boarding Ramp (Normal &amp; Wide)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/boarding_ramp.png" width="64" alt="Boarding Ramp"/></td>
      <td>Prefab ID: <code>MBBoardingRamp</code> / <code>MBBoardingRamp_Wide</code> (<code>Structure</code> tab, 10–20 Wood, 4–8 IronNails). Extendable plank bridge that rests on the ocean surface or shoreline for easy boarding. Press <code>Shift+E</code> (<code>AltPlace + Use</code>) to edit segment count (2–32).</td>
    </tr>
  </tbody>
</table>

## Harness Controls

- **Attach / Release:** Press `E` on the harness.
- **Configurator:** Press `Shift+E` on the harness to set max tether distance and toggle **Bounce at max distance (hang-glide mode)**.
- **Pull Back:** Look at the rope and press `E`, or press `LeftCtrl+Space` (`Crouch+Jump` on controller) from anywhere.
- **Ascend / Descend / Hover:** Hold `LeftShift+E` to ascend or `LeftControl+E` to descend; releasing holds your position in Hover Mode. Double-tap `LeftShift` or `LeftControl` to release hover.
- **Disconnect from Rope:** Look at the rope and press `Shift+E`.

## Fabrication & Scrapping

- Open the **Vehicle Station Builder** tab to save restorable timestamped vehicle snapshots (`SavedVehicles`), rotate/scale fabrication holograms, and trigger automated batch fabrication.
- Scrap unwanted vehicles with container filtering so recovered items route into designated chests. A backup snapshot is saved automatically under `SavedVehicles/Scrap` before dismantling.

## Configuration

Tune harness hotkeys, climb/return speeds, safe return offsets, torso overlay alignment, and fabrication settings in `FabricationConfig` and BepInEx config via [Official BepInEx Configuration Manager](https://thunderstore.io/c/valheim/p/Azumatt/Official_BepInEx_ConfigurationManager/).

## Dependencies

- `denikson-BepInExPack_Valheim`
- `ValheimModding-Jotunn`
- [zolantris-ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)
- [zolantris-VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)

**Optional integration:**

- [zolantris-Logistics](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/README.md) — routes fabrication inputs and scrap outputs through logistics containers when installed.

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Guides & Links

- [Vehicle Station: Fabrication & Scrapping](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md)
- [Vehicle Recall Tool & Recall Beacon](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_VehicleRecall.md)
- [Safety Harness, Ropes & Rope Ladders](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_HarnessAndRopes.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Video: Vehicle Dock (Land to Water)](https://youtu.be/iJSqmvJZlzo)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/CHANGELOG.md)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
