# Eitr Power System

Generate, store, distribute, and inspect Eitr energy networks across bases, ships, land vehicles, trains, and logistics crates. **PowerSystem** is **100% standalone** — when installed alone, pieces appear in the vanilla Hammer **Misc** tab; when installed with `VehicleCore`, they appear in the Vehicle Hammer **Power** tab and power connected suite modules automatically.

**Owning package:** `zolantris-PowerSystem` *(optional integrations: `VehicleCore`, `SwivelMechanisms`, `VehicleLand`, `VehicleRails`, `VehicleLogistics`, `VehicleTools`)*

---

## Power Flow Overview

```mermaid
flowchart LR
  GEN["Eitr Power Generator"]
  STR["Eitr Power Storage"]
  PYL["Power Pylon"]
  CHG["Eitr Charge Plate"]
  DRN["Eitr Drain Plate"]
  CON["Swivels / Vehicles / Rails / Logistics"]

  GEN --> STR
  STR --> PYL
  DRN --> STR
  PYL --> CHG
  PYL --> CON
```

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
      <td><b>Eitr Power Generator</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_source_eitr.png" width="64" alt="Eitr Power Generator"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Source_Eitr</code>. Converts Refined Eitr into network energy at a configurable rate.</td>
    </tr>
    <tr>
      <td><b>Eitr Power Storage</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_storage_eitr.png" width="64" alt="Eitr Power Storage"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Storage_Eitr</code>. Stores network energy; visually fills and is required for conduit plates and powered consumers.</td>
    </tr>
    <tr>
      <td><b>Power Pylon</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_pylon.png" width="64" alt="Power Pylon"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Pylon</code>. Extends network range with visible electrical arcs and opens live network info when interacted with.</td>
    </tr>
    <tr>
      <td><b>Eitr Charge Plate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_activator_plate.png" width="64" alt="Eitr Charge Plate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Conduit_Charge_Plate</code>. Charges a standing player with Eitr drawn from network storage (default 10 Eitr/s per 1 energy).</td>
    </tr>
    <tr>
      <td><b>Eitr Drain Plate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_activator_plate.png" width="64" alt="Eitr Drain Plate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Conduit_Drain_Plate</code>. Drains player Eitr regen to charge the connected power network.</td>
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
      <td><b>1. Build &amp; Fuel Generator</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_01_generator_fuel.png" width="320" alt="Eitr Power Generator Fueling"/></td>
      <td>Place an <b>Eitr Power Generator</b> and load it with Refined Eitr. Hover to verify active fuel and energy output rate.</td>
    </tr>
    <tr>
      <td><b>2. Add Power Storage</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_02_storage_charge.png" width="320" alt="Eitr Power Storage Charge"/></td>
      <td>Place one or more <b>Eitr Power Storage</b> units nearby (or linked by pylons). Storage nodes visually fill and buffer energy for peaks and offline generators.</td>
    </tr>
    <tr>
      <td><b>3. Extend with Power Pylons</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_03_pylon_arcs.png" width="320" alt="Power Pylons with Arcs"/></td>
      <td>Place <b>Power Pylons</b> between bases, harbors, or vehicles. Pylons auto-link within range with visible electrical arcs — interact with any pylon to view live network status.</td>
    </tr>
    <tr>
      <td><b>4. Use Charge &amp; Drain Conduit Plates</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_04_conduit_plates.png" width="320" alt="Eitr Charge and Drain Plates"/></td>
      <td>Stand on an <b>Eitr Charge Plate</b> to draw Eitr from storage, or stand on an <b>Eitr Drain Plate</b> while regenerating Eitr to bank energy into the grid.</td>
    </tr>
    <tr>
      <td><b>5. Power Settings UI</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_05_settings_ui.png" width="320" alt="Power Settings UI Settings Tab"/></td>
      <td>Open the unified <b>Power Settings UI</b> on any power piece. Under <b>Settings</b>, choose Sharing Mode (<code>VehicleInternalOnly</code> or <code>Shared</code>) and assign a Channel ID to isolate or share power networks.</td>
    </tr>
    <tr>
      <td><b>6. Power Debugger Tab</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/PowerSystem/docs/assets/power/power_06_debugger_ui.png" width="320" alt="Power Settings UI Debugger Tab"/></td>
      <td>Switch to the <b>Debugger</b> tab to monitor live cluster totals, connected node counts, and recent power demand history (auto-refreshes every second).</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Power Settings Panel (`PowerSettingsUIPanel`):**
  - **Settings Tab:** Configure `Sharing Mode` (`VehicleInternalOnly` / `Shared`) and `Channel`.
  - **Debugger Tab:** Inspect real-time cluster energy, capacity, connected nodes, and demand history.
  - Press `Esc` or `JoyButtonB` to close.
- **Standalone vs Suite Mode:**
  - Without `VehicleCore`: Pieces appear in the vanilla Hammer **Misc** tab.
  - With `VehicleCore`: Pieces appear in the Vehicle Hammer **Power** tab and feed connected modules (`SwivelMechanisms`, `VehicleLand`, `VehicleRails`, `VehicleLogistics`, and `VehicleRecallBeacon`).

---

## Key Config Options

- Use BepInEx Configuration Manager to tune pylon link range, Eitr conversion rates, simulation distance, visual arc rendering, and consumer power requirements.
- All recipe costs and enable toggles are ServerSync'd through `PrefabRecipeConfig` when `VehicleCore` is installed.

---

## Troubleshooting & Multiplayer Notes

- **Conduit plates not transferring:** Confirm at least one **Eitr Power Storage** unit is connected to the same network cluster and Sharing Mode / Channel match.
- **Vehicles or crates isolated from base power:** Check whether the piece is set to `VehicleInternalOnly` instead of `Shared` (or mismatched Channel ID).
- **No `PowerSystem` installed:** Dependent modules (`SwivelMechanisms`, `VehicleLand`, `VehicleRails`, `VehicleLogistics`) fall back cleanly to free-energy mode.

---

## Further Reading

- [Swivel Mechanisms & Mechanism Toggle Switches](https://github.com/zolantris/ValheimMods/blob/main/src/SwivelMechanisms/docs/tutorials/Tutorial_Swivels.md)
- [Automated Rail Networks](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md)
- [Automated Logistics Crates](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
- [Land Vehicles](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLand/docs/tutorials/Tutorial_LandVehicles.md)
- [Vehicle Recall Tool & Recall Beacon](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_VehicleRecall.md)
