# Vehicle GUI, Commands & Blueprint Snapshots

The unified tabbed **Vehicle UI Panel** (`VehicleUIPanel`) replaces the legacy v6 commands menu. Manage local vehicle settings, save/spawn blueprint snapshots, browse public packs, migrate PlanBuild blueprints, read embedded per-mod docs, validate installed v7 modules, and run `vehicle` commands from one place.

**Owning package:** `zolantris-VehicleCore`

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
      <td>Provides access to the Vehicle GUI, build categories, and Mod Info notifications.</td>
    </tr>
    <tr>
      <td><b>Mechanism Toggle Switch</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_switch.png" width="64" alt="Mechanism Toggle Switch"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_ToggleSwitch</code> (<code>Power</code> tab). Defaults to <code>None</code> until configured; can be bound to open the Vehicle Commands/Debug UI.</td>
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
      <td><b>1. Local Settings Tab</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_01_local_settings.png" width="320" alt="Vehicle UI Local Settings"/></td>
      <td>Open the panel (via configured Mechanism Switch, Vehicle Station shortcut, or <code>vehicle debug</code>). Use <b>Local Settings</b> to rename the vehicle (updates minimap pin <code>V:&lt;name&gt;</code>), adjust floatation height, toggle Ocean Sway, Creative Mode, and Build Mode.</td>
    </tr>
    <tr>
      <td><b>2. Snapshots &gt; Local</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_02_snapshots_local.png" width="320" alt="Snapshots Local Tab"/></td>
      <td>Open <b>Snapshots &gt; Local</b> to save the nearby vehicle as a blueprint file, search/sort saved designs, rename entries, or spawn a saved vehicle (admin-gated in multiplayer). Always spawn in an open area away from other vehicles.</td>
    </tr>
    <tr>
      <td><b>3. Snapshots &gt; Public</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_03_snapshots_public.png" width="320" alt="Snapshots Public Tab"/></td>
      <td>Switch to <b>Snapshots &gt; Public</b> to select remote pack sources and browse/download community vehicle blueprints.</td>
    </tr>
    <tr>
      <td><b>4. Snapshots &gt; Migrations</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_04_snapshots_migrations.png" width="320" alt="Snapshots Migrations Tab"/></td>
      <td>Use <b>Snapshots &gt; Migrations</b> to import and convert legacy PlanBuild (<code>.blueprint</code> / <code>.vbuild</code>) files into native v7 vehicle snapshots.</td>
    </tr>
    <tr>
      <td><b>5. Mod Info &gt; Docs</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_05_mod_info_docs.png" width="320" alt="Mod Info Docs Tab"/></td>
      <td>Open <b>Mod Info &gt; Docs</b> to view every loaded ValheimVehicles v7 module on the left and its embedded README rendered directly in-game on the right. Also check <b>Changelog</b>, <b>Announcements</b>, and <b>Upcoming Changes</b>.</td>
    </tr>
    <tr>
      <td><b>6. Mod Info &gt; Validation</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_06_mod_info_validation.png" width="320" alt="Mod Info Validation Tab"/></td>
      <td>Use <b>Mod Info &gt; Validation</b> to inspect installed package versions, verify suite compatibility, and toggle the module dependency diagram.</td>
    </tr>
    <tr>
      <td><b>7. Commands &amp; Debugger Tabs</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/vehicle_gui/gui_07_commands_and_debugger.png" width="320" alt="Commands and Debugger Tabs"/></td>
      <td>Run searchable <code>vehicle</code> console commands directly from the <b>Commands</b> tab, or inspect world vehicles, collider audits, and recovery actions from the <b>Debugger</b> tab.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Panel Tabs:** `Local Settings`, `Docking`, `Snapshots`, `Mod Info`, `Debugger`, `Commands`.
- **Closing:** Press `Esc` or the close button (after interacting or waiting the brief safety delay).
- **Resizing:** Drag the resize handle to adjust panel dimensions.
- **Common Console Commands:**
  - `vehicle help` — Print all available commands (everyone).
  - `vehicle debug` — Toggle the Vehicle UI Panel (admin).
  - `vehicle creative` — Stabilize and freeze vehicle for accurate building (everyone).
  - `vehicle toggleOceanSway` — Reduce tilt/sway for VR or motion comfort (everyone).
  - `vehicle recover` — Recover nearby vehicles and pieces (everyone).
  - `vehicle fixNearbyVehiclePositions` — Fix desynced nearby vehicle positions (everyone).
  - `vehicle fixAllVehiclePositions 30 1000` — Fix all world vehicles within height bounds (admin).
  - `vehicle report-info` — Print diagnostics for bug reports (everyone).

---

## Key Config Options

- `VehiclePanelBlocksGameInput`: Controls whether opening the Vehicle UI blocks gameplay input.
- Per-client seen state for **Mod Info > Announcements** is stored in `BepInEx/config/zolantris-ValheimRAFT/ClientState.json`.
- For survival blueprint construction with material costs and hologram previews, see [Vehicle Station: Fabrication & Scrapping](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md).

---

## Troubleshooting & Multiplayer Notes

- **Cannot spawn snapshots on a server:** Direct spawning in `Snapshots` is admin-gated. Use a **Vehicle Station** with `VehicleTools` installed for survival fabrication.
- **Missing module warning:** If a v6 save contains pieces from an uninstalled v7 add-on, `VehicleCore` preserves them as safe placeholders until that package is installed.
- **Legacy guides:** This guide replaces the old `Tutorial_VehicleCommandsInterface.md` and `Tutorial_VehicleStorage.md`.

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Vehicle Station: Fabrication & Scrapping](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md)
- [ValheimRAFT_AutoDoc.md](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/ValheimRAFT_AutoDoc.md)
