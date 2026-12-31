# Swivel Mechanisms & Mechanism Toggle Switches

Build rotating turrets, sliding ramps, drawbridges, elevators, animated doors, and wind-tracking sails using **Swivels** and **Mechanism Toggle Switches**. Works on vehicles or directly in the world with optional **PowerSystem** Eitr integration.

**Owning packages:** `zolantris-SwivelMechanisms` & `zolantris-VehicleCore` *(optional: `zolantris-PowerSystem` for Eitr power consumption, `zolantris-VehicleRails` for station dock triggers)*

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
      <td><b>Swivel</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/swivel.png" width="64" alt="Swivel"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_Swivel</code> (<code>Power</code> tab, 10 BronzeNails, 1 Bronze). Rotates and/or translates attached pieces along configured axes.</td>
    </tr>
    <tr>
      <td><b>Mechanism Toggle Switch</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_switch.png" width="64" alt="Mechanism Toggle Switch"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Mechanism_ToggleSwitch</code> (<code>Power</code> tab). Defaults to <code>None</code> (Disabled) until configured; links to swivels within 50m or triggers Vehicle Docking / Commands UI.</td>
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
      <td><b>1. Place Swivel &amp; Attach Pieces</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/SwivelMechanisms/docs/assets/swivels/swivel_01_place_and_attach.png" width="320" alt="Place Swivel and Attach Pieces"/></td>
      <td>Place a <b>Swivel</b> on your vehicle or base, then build ramps, doors, cannons, platforms, or sails onto it so they move together as a child group.</td>
    </tr>
    <tr>
      <td><b>2. Configure Mechanism Switch</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/SwivelMechanisms/docs/assets/swivels/swivel_02_switch_config.png" width="320" alt="Mechanism Toggle Switch Config"/></td>
      <td>Place a <b>Mechanism Toggle Switch</b> within 50m. Press <b>Shift + E</b> (Alt-Use) to open connection settings, change mode from <code>None</code> to <b>Swivel</b>, and bind your target swivel.</td>
    </tr>
    <tr>
      <td><b>3. Set Motion Mode &amp; Arcs</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/SwivelMechanisms/docs/assets/swivels/swivel_03_swivel_ui_motion.png" width="320" alt="Swivel UI Motion Settings"/></td>
      <td>Open the <b>Swivel UI Panel</b> (hold-use on switch or interact with swivel). Choose <b>Rotate</b>, <b>Move</b>, <b>Rotate &amp; Move</b>, or <b>Wind Tracking</b>, set custom Start Pose, and dial target angles (supports full <code>180°–360°</code> arcs without shortest-path snapping) or linear offsets.</td>
    </tr>
    <tr>
      <td><b>4. Configure Loops &amp; Station Triggers</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/SwivelMechanisms/docs/assets/swivels/swivel_04_swivel_ui_loops.png" width="320" alt="Swivel UI Loop and Trigger Settings"/></td>
      <td>Choose Loop Mode (<b>Off</b>, <b>Infinite</b>, or <b>Max Loops</b>) with <b>Instant</b> or <b>Delayed</b> turnaround pauses. With <code>VehicleRails</code> installed, optionally trigger motion automatically when a train docks at a station.</td>
    </tr>
    <tr>
      <td><b>5. Activate in Action</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/SwivelMechanisms/docs/assets/swivels/swivel_05_in_action.png" width="320" alt="Activated Swivel in Motion"/></td>
      <td>Press <b>E</b> on the configured switch to toggle the swivel smoothly. If <code>PowerSystem</code> is installed, ensure the swivel sits inside a powered area; otherwise it runs on free power.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Mechanism Toggle Switch:**
  - `E`: Trigger bound action (defaults to `None` until configured).
  - `Shift + E` (Alt-Use): Open Connection Config (`None`, `Swivel`, `Vehicle Dock`, `CommandsHud`).
  - Hold-Use: Open the linked **Swivel Config UI**.
- **Video Walkthrough:** [Watch Video: Swivels Tutorial (YouTube)](https://youtu.be/wtnUCGz2zek)

---

## Key Config Options

- Recipe costs and enable/disable toggles for `ValheimVehicles_Mechanism_Swivel` are ServerSync'd through `PrefabRecipeConfig`.
- When `PowerSystem` is installed, power demand and network rules are controlled in `PowerSystem` config. Without `PowerSystem`, swivels operate with zero energy cost.

---

## Troubleshooting & Multiplayer Notes

- **Switch does nothing when pressing `E`:** New Mechanism Toggle Switches default to **Disabled (`None`)**. Hold **Shift + E** to select an action and bind a target swivel.
- **Swivel won't move when `PowerSystem` is installed:** Check that an `Eitr Power Storage` node with charge (or generator + pylon) reaches the swivel.
- **Legacy v6 saves:** Canonical `ValheimVehicles_Mechanism_Swivel` prefab names and ZDO keys are preserved seamlessly in v7.

---

## Further Reading

- [Eitr Power System](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Automated Rail Networks](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md)
